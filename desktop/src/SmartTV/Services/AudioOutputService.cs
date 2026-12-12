using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace SmartTV.Services;

/// <summary>
/// One audio render endpoint exposed to the phone remote.
/// Serialized with camelCase (RemoteRelayClient.JsonOptions): id, name, isDefault.
/// </summary>
public sealed class AudioOutputInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}

/// <summary>
/// Enumerates active Windows audio render endpoints and switches the default
/// output device, mirroring the Windows "Saída de som" picker.
/// </summary>
public sealed class AudioOutputService
{
    private MMDeviceEnumerator? _enumerator;

    public IReadOnlyList<AudioOutputInfo> ListOutputs()
    {
        var results = new List<AudioOutputInfo>();
        try
        {
            _enumerator ??= new MMDeviceEnumerator();
            var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

            string defaultId;
            try
            {
                defaultId = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID;
            }
            catch
            {
                defaultId = string.Empty;
            }

            foreach (MMDevice device in devices)
            {
                results.Add(new AudioOutputInfo
                {
                    Id = device.ID,
                    Name = string.IsNullOrWhiteSpace(device.FriendlyName) ? device.ID : device.FriendlyName,
                    IsDefault = string.Equals(device.ID, defaultId, StringComparison.OrdinalIgnoreCase)
                });
            }
        }
        catch
        {
            // Enumeration failure yields an empty list; phone shows "Buscando..."
        }

        return results;
    }

    public AudioOutputInfo? GetDefaultOutput()
    {
        foreach (var output in ListOutputs())
        {
            if (output.IsDefault)
            {
                return output;
            }
        }

        return null;
    }

    /// <summary>
    /// Sets the default output for console, multimedia and communications roles
    /// (what the Windows picker does). Returns false when COM refuses.
    /// </summary>
    public bool SetDefaultOutput(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        object? client = null;
        try
        {
            client = new PolicyConfigClient();
            var policy = (IPolicyConfig)client;
            var hrConsole = policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
            var hrMultimedia = policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            var hrCommunications = policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            return hrConsole == 0 && hrMultimedia == 0 && hrCommunications == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (client != null && Marshal.IsComObject(client))
            {
                Marshal.ReleaseComObject(client);
            }
        }
    }

    private enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2
    }

    // Undocumented-but-stable COM interfaces used by the Windows sound tray.
    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private sealed class PolicyConfigClient
    {
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // Vtable order is load-bearing: SetDefaultEndpoint is the 11th entry
        // after IUnknown. Do not reorder the placeholders.
        [PreserveSig] int GetMixFormat(string deviceId, IntPtr format);
        [PreserveSig] int GetDeviceFormat(string deviceId, bool isDefault, IntPtr format);
        [PreserveSig] int ResetDeviceFormat(string deviceId);
        [PreserveSig] int SetDeviceFormat(string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string deviceId, bool isDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string deviceId, IntPtr period);
        [PreserveSig] int GetShareMode(string deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode(string deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string deviceId, bool isFxStore, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue(string deviceId, bool isFxStore, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
        [PreserveSig] int SetEndpointVisibility(string deviceId, bool visible);
    }
}
