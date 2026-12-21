using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SmartTV.Core.Models;
using SmartTV.Core.Storage;

namespace SmartTV.Services;

/// <summary>
/// Asynchronous WebSocket client connecting the Desktop TV app to the SmartTV Relay Server.
/// Handles exponential backoff reconnection, heartbeat, pairing, HMAC phone verification,
/// remote command dispatching, and state synchronization.
/// </summary>
public sealed class RemoteRelayClient : IAsyncDisposable, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan WakingThreshold = TimeSpan.FromSeconds(4);

    private readonly LocalStorageService _storage;
    private readonly Func<TvStateSnapshot> _stateProvider;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private ClientWebSocket? _socket;
    private CancellationTokenSource? _loopCts;
    private Task? _connectionLoopTask;
    private ConnectionStatus _status = ConnectionStatus.Disconnected;

    public ConnectionStatus Status => _status;

    /// <summary>
    /// Optional custom handler to approve/reject incoming PAIR_REQUEST messages.
    /// If null, incoming pairing requests are approved automatically.
    /// </summary>
    public Func<string, string, bool>? PairApprovalHandler { get; set; }

    public event Action<ConnectionStatus>? StatusChanged;
    public event Action<string, int>? PairCodeReceived;
    public event EventHandler<RemoteCommandEventArgs>? CommandReceived;
    public event Action<IReadOnlyList<PairedDevice>>? PairedDevicesChanged;
    public event Action<string, string>? FeedbackRaised;

    public RemoteRelayClient(LocalStorageService storage, Func<TvStateSnapshot> stateProvider)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _stateProvider = stateProvider ?? throw new ArgumentNullException(nameof(stateProvider));
    }

    public Task StartAsync()
    {
        if (_connectionLoopTask is not null && !_connectionLoopTask.IsCompleted)
            return Task.CompletedTask;

        _loopCts = new CancellationTokenSource();
        _connectionLoopTask = Task.Run(() => RunConnectionLoopAsync(_loopCts.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_loopCts is null)
            return;

        try
        {
            await SendJsonAsync(new
            {
                type = "TV_OFFLINE",
                tvId = _storage.TvId
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort offline notification
        }

        _loopCts.Cancel();

        if (_socket is { State: WebSocketState.Open or WebSocketState.CloseReceived })
        {
            try
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "TV shutting down", closeCts.Token)
                    .ConfigureAwait(false);
            }
            catch
            {
                // Ignore close errors
            }
        }

        if (_connectionLoopTask is not null)
        {
            try
            {
                await _connectionLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown
            }
        }

        _loopCts.Dispose();
        _loopCts = null;
        _connectionLoopTask = null;
        SetStatus(ConnectionStatus.Disconnected);
    }

    public Task RequestPairCodeAsync(CancellationToken ct = default)
    {
        return SendJsonAsync(new
        {
            type = "REQUEST_PAIR_CODE",
            tvId = _storage.TvId
        }, ct);
    }

    public Task SendStateAsync(TvStateSnapshot? state = null, CancellationToken ct = default)
    {
        var snapshot = state ?? _stateProvider();
        return SendJsonAsync(new
        {
            type = "TV_STATE",
            tvId = _storage.TvId,
            state = snapshot
        }, ct);
    }

    /// <summary>
    /// Sends a partial TV_STATE patch (camelCased server-side) that phones merge
    /// into their existing state — used for on-demand lists like audio outputs.
    /// </summary>
    public Task SendStatePatchAsync(object patch, CancellationToken ct = default)
    {
        return SendJsonAsync(new
        {
            type = "TV_STATE",
            tvId = _storage.TvId,
            state = patch
        }, ct);
    }

    public Task SendFeedbackAsync(string kind, string message, CancellationToken ct = default)
    {
        return SendJsonAsync(new
        {
            type = "TV_FEEDBACK",
            tvId = _storage.TvId,
            kind,
            message
        }, ct);
    }

    public Task RevokePhoneAsync(string phoneId, CancellationToken ct = default)
    {
        return SendJsonAsync(new
        {
            type = "REVOKE_PHONE",
            tvId = _storage.TvId,
            phoneId
        }, ct);
    }

    private async Task RunConnectionLoopAsync(CancellationToken ct)
    {
        var attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            var relayUrl = _storage.Settings.RelayUrl;
            if (string.IsNullOrWhiteSpace(relayUrl) || !Uri.TryCreate(relayUrl, UriKind.Absolute, out var uri))
            {
                SetStatus(ConnectionStatus.Disconnected);
                FeedbackRaised?.Invoke("error", "URL do servidor relay inválida.");
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                continue;
            }

            if (attempt == 0)
            {
                SetStatus(ConnectionStatus.Connecting);
            }

            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = HeartbeatInterval;
            _socket = ws;

            try
            {
                using var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                // 30s: a sleeping relay (Render free tier) may hold the
                // handshake while it spins up; aborting too early just
                // restarts the wait on the next attempt.
                connectTimeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

                await ws.ConnectAsync(uri, connectTimeoutCts.Token).ConfigureAwait(false);

                attempt = 0;

                // Register this TV with the relay
                await SendJsonAsync(new
                {
                    type = "REGISTER_TV",
                    tvId = _storage.TvId,
                    tvName = string.IsNullOrWhiteSpace(_storage.Settings.TvName)
                        ? Environment.MachineName
                        : _storage.Settings.TvName
                }, ct).ConfigureAwait(false);

                await ReceiveLoopAsync(ws, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Connection failed or dropped; fall through to exponential backoff.
            }
            finally
            {
                if (ReferenceEquals(_socket, ws))
                    _socket = null;
            }

            if (ct.IsCancellationRequested)
                break;

            attempt++;
            SetStatus(ConnectionStatus.Disconnected);
            // Cap at 6s (was 30s): the phone feels every second of this as
            // "connecting...", and the TV coming back fast is what lets a
            // parked phone flip TV_OFFLINE -> CONNECTED almost instantly.
            var delaySeconds = Math.Min(6, (int)Math.Pow(2, Math.Min(attempt, 3)));
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        SetStatus(ConnectionStatus.Disconnected);
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;

            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                    return;

                ms.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text)
                continue;

            var json = Encoding.UTF8.GetString(ms.ToArray());
            await HandleIncomingMessageAsync(json, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleIncomingMessageAsync(string json, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
                return;

            var type = typeProp.GetString();

            switch (type)
            {
                case "REGISTERED":
                    SetStatus(ConnectionStatus.Connected);
                    await SendStateAsync(null, ct).ConfigureAwait(false);
                    break;

                case "PAIR_CODE":
                {
                    var code = GetString(root, "code");
                    var expires = root.TryGetProperty("expiresInSeconds", out var expProp) && expProp.TryGetInt32(out var s)
                        ? s
                        : 180;
                    if (!string.IsNullOrWhiteSpace(code))
                        PairCodeReceived?.Invoke(code, expires);
                    break;
                }

                case "PAIR_REQUEST":
                {
                    var phoneId = GetString(root, "phoneId");
                    var deviceName = GetString(root, "deviceName") ?? "Celular";
                    if (string.IsNullOrWhiteSpace(phoneId))
                        return;

                    if (!_storage.CanAddPairedDevice(phoneId))
                    {
                        await SendJsonAsync(new
                        {
                            type = "PAIR_REJECTED",
                            tvId = _storage.TvId,
                            phoneId,
                            reason = $"Limite máximo de {LocalStorageService.MaxPairedDevices} aparelhos atingido. Remova um aparelho na TV para conectar outro."
                        }, ct).ConfigureAwait(false);
                        FeedbackRaised?.Invoke("warning", $"Limite de {LocalStorageService.MaxPairedDevices} controles atingido. Remova um aparelho em Conexão.");
                        return;
                    }

                    var approved = PairApprovalHandler?.Invoke(phoneId, deviceName) ?? true;
                    if (approved)
                    {
                        _storage.AddOrUpdatePairedDevice(phoneId, deviceName);
                        var pairToken = _storage.ComputePairToken(phoneId);

                        await SendJsonAsync(new
                        {
                            type = "PAIR_APPROVED",
                            tvId = _storage.TvId,
                            phoneId,
                            pairToken,
                            tvName = _storage.Settings.TvName,
                            state = _stateProvider()
                        }, ct).ConfigureAwait(false);

                        PairedDevicesChanged?.Invoke(_storage.GetPairedDevices());
                        FeedbackRaised?.Invoke("success", $"Dispositivo pareado: {deviceName}");
                    }
                    else
                    {
                        await SendJsonAsync(new
                        {
                            type = "PAIR_REJECTED",
                            tvId = _storage.TvId,
                            phoneId,
                            reason = "Pareamento recusado na TV."
                        }, ct).ConfigureAwait(false);
                    }
                    break;
                }

                case "VERIFY_PHONE":
                {
                    var phoneId = GetString(root, "phoneId");
                    var pairToken = GetString(root, "pairToken");
                    var deviceName = GetString(root, "deviceName");

                    if (!string.IsNullOrWhiteSpace(phoneId) && _storage.VerifyPairToken(phoneId, pairToken))
                    {
                        _storage.AddOrUpdatePairedDevice(phoneId, deviceName);

                        await SendJsonAsync(new
                        {
                            type = "AUTH_OK",
                            tvId = _storage.TvId,
                            phoneId,
                            state = _stateProvider()
                        }, ct).ConfigureAwait(false);

                        PairedDevicesChanged?.Invoke(_storage.GetPairedDevices());
                    }
                    else
                    {
                        await SendJsonAsync(new
                        {
                            type = "AUTH_FAILED",
                            tvId = _storage.TvId,
                            phoneId = phoneId ?? string.Empty,
                            reason = "Token de pareamento inválido ou dispositivo removido."
                        }, ct).ConfigureAwait(false);
                    }
                    break;
                }

                case "REMOTE_CMD":
                {
                    var phoneId = GetString(root, "phoneId");
                    var pairToken = GetString(root, "pairToken");
                    var action = GetString(root, "action");

                    if (string.IsNullOrWhiteSpace(phoneId) || string.IsNullOrWhiteSpace(action))
                        return;

                    if (!_storage.VerifyPairToken(phoneId, pairToken))
                    {
                        await SendJsonAsync(new
                        {
                            type = "AUTH_FAILED",
                            tvId = _storage.TvId,
                            phoneId,
                            reason = "Dispositivo não autorizado."
                        }, ct).ConfigureAwait(false);
                        return;
                    }

                    JsonElement? payload = root.TryGetProperty("payload", out var payloadProp)
                        ? payloadProp.Clone()
                        : null;

                    CommandReceived?.Invoke(this, new RemoteCommandEventArgs(phoneId, action, payload));
                    break;
                }

                case "PHONE_DISCONNECTED":
                {
                    // Routine on iOS: the PWA is suspended whenever the phone
                    // app is closed/backgrounded. The TV stays registered and
                    // the phone reattaches via AUTH_RECONNECT on return, so
                    // this must not toast on the TV screen mid-stream.
                    break;
                }

                case "ERROR":
                {
                    var message = GetString(root, "message") ?? "Erro no servidor relay.";
                    FeedbackRaised?.Invoke("error", message);
                    break;
                }
            }
        }
        catch
        {
            // Ignore malformed JSON frames
        }
    }

    private async Task SendJsonAsync(object payload, CancellationToken ct)
    {
        var ws = _socket;
        if (ws is null || ws.State != WebSocketState.Open)
            return;

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);

        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void SetStatus(ConnectionStatus newStatus)
    {
        if (_status == newStatus)
            return;

        _status = newStatus;
        StatusChanged?.Invoke(newStatus);
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _sendLock.Dispose();
    }

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
        _sendLock.Dispose();
    }
}
