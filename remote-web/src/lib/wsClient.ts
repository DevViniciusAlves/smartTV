import {
  ConnectionStatus,
  PhoneToRelayMessage,
  RelayToPhoneMessage,
  RemoteAction,
  TvState,
} from "./protocol";
import { getDeviceName, PairingData } from "./storage";

export interface WsClientCallbacks {
  onStatusChange: (status: ConnectionStatus) => void;
  onPairApproved: (data: {
    tvId: string;
    pairToken: string;
    tvName: string;
    state?: Partial<TvState>;
  }) => void;
  onPairRejected: (reason: string) => void;
  onAuthFailed: (reason: string) => void;
  onTvState: (state: Partial<TvState>) => void;
  onTvFeedback: (kind: string, message: string) => void;
  onError: (message: string) => void;
}

const BACKOFF_MS = [100, 300, 800, 1500];
const WAKING_THRESHOLD_MS = 3500;

export class RemoteWsClient {
  private ws: WebSocket | null = null;
  private status: ConnectionStatus = "DISCONNECTED";
  private callbacks: WsClientCallbacks;

  private relayUrl = "";
  private pairing: PairingData | null = null;
  private pendingJoin: { code: string; phoneId: string } | null = null;

  private reconnectAttempt = 0;
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;
  private wakingTimer: ReturnType<typeof setTimeout> | null = null;
  private manuallyClosed = false;
  private lastHiddenAt: number | null = null;
  private lastMessageAt = Date.now();
  private pendingCommands: Array<{ action: RemoteAction; payload?: Record<string, unknown> }> = [];

  constructor(callbacks: WsClientCallbacks) {
    this.callbacks = callbacks;

    if (typeof window !== "undefined") {
      const handleInstantResume = () => {
        if (typeof document !== "undefined" && document.visibilityState === "hidden") {
          this.lastHiddenAt = Date.now();
          return;
        }
        if (this.manuallyClosed || !this.pairing) return;

        const hiddenForMs = this.lastHiddenAt ? Date.now() - this.lastHiddenAt : 0;
        this.lastHiddenAt = null;

        // iOS suspends PWAs with the socket half-dead: readyState can still
        // report OPEN after resume while the TCP connection is gone, so the
        // closed check alone never reconnects. Force a fresh socket when the
        // page was hidden for a while or no frame arrived recently.
        const socketStale =
          this.ws?.readyState === WebSocket.OPEN &&
          Date.now() - this.lastMessageAt > 35000;

        if (
          !this.ws ||
          this.ws.readyState !== WebSocket.OPEN ||
          hiddenForMs > 25000 ||
          socketStale
        ) {
          if (this.reconnectTimer) {
            clearTimeout(this.reconnectTimer);
            this.reconnectTimer = null;
          }
          this.reconnectAttempt = 0;
          this.openSocket(true);
        }
      };

      document.addEventListener("visibilitychange", handleInstantResume);
      window.addEventListener("focus", handleInstantResume);
      window.addEventListener("pageshow", handleInstantResume);
      window.addEventListener("online", handleInstantResume);
    }
  }

  public getStatus(): ConnectionStatus {
    return this.status;
  }

  private setStatus(next: ConnectionStatus): void {
    if (this.status !== next) {
      this.status = next;
      this.callbacks.onStatusChange(next);
    }
  }

  public connectWithPairing(pairing: PairingData): void {
    this.manuallyClosed = false;
    this.pairing = pairing;
    this.pendingJoin = null;
    this.relayUrl = pairing.relayUrl;
    this.reconnectAttempt = 0;
    this.openSocket(false);
  }

  public pairWithCode(relayUrl: string, code: string, phoneId: string): void {
    this.manuallyClosed = false;
    this.pairing = null;
    this.pendingJoin = { code, phoneId };
    this.relayUrl = relayUrl;
    this.reconnectAttempt = 0;
    this.openSocket(false);
  }

  public sendCommand(
    action: RemoteAction,
    payload?: Record<string, unknown>
  ): boolean {
    if (!this.pairing) return false;
    if (!this.ws || this.ws.readyState !== WebSocket.OPEN) {
      // Queue command during brief reconnect so user taps at 0ms still execute
      if (this.pendingCommands.length < 5) {
        this.pendingCommands.push({ action, payload });
      }
      return true;
    }
    const msg: PhoneToRelayMessage = {
      type: "REMOTE_CMD",
      tvId: this.pairing.tvId,
      phoneId: this.pairing.phoneId,
      pairToken: this.pairing.pairToken,
      action,
      ...(payload !== undefined ? { payload } : {}),
    };
    return this.sendRaw(msg);
  }

  public wakePc(mac?: string): boolean {
    if (!this.pairing || !this.ws || this.ws.readyState !== WebSocket.OPEN) {
      return false;
    }
    const msg: PhoneToRelayMessage = {
      type: "WAKE_PC",
      tvId: this.pairing.tvId,
      phoneId: this.pairing.phoneId,
      pairToken: this.pairing.pairToken,
      ...(mac ? { mac } : {}),
    };
    return this.sendRaw(msg);
  }

  public unpair(): void {
    if (this.pairing && this.ws && this.ws.readyState === WebSocket.OPEN) {
      this.sendRaw({
        type: "UNPAIR",
        tvId: this.pairing.tvId,
        phoneId: this.pairing.phoneId,
      });
    }
    this.pairing = null;
    this.pendingJoin = null;
    this.disconnect();
  }

  public disconnect(): void {
    this.manuallyClosed = true;
    this.clearTimers();
    if (this.ws) {
      this.ws.onopen = null;
      this.ws.onmessage = null;
      this.ws.onerror = null;
      this.ws.onclose = null;
      try {
        this.ws.close();
      } catch {
        // Ignore close errors
      }
      this.ws = null;
    }
    this.setStatus("DISCONNECTED");
  }

  private clearTimers(): void {
    if (this.reconnectTimer) {
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
    if (this.wakingTimer) {
      clearTimeout(this.wakingTimer);
      this.wakingTimer = null;
    }
  }

  private openSocket(isReconnect: boolean): void {
    this.clearTimers();

    if (this.ws) {
      this.ws.onopen = null;
      this.ws.onmessage = null;
      this.ws.onerror = null;
      this.ws.onclose = null;
      try {
        this.ws.close();
      } catch {
        // Ignore
      }
      this.ws = null;
    }

    this.setStatus(isReconnect ? "RECONNECTING" : "CONNECTING");

    this.wakingTimer = setTimeout(() => {
      if (this.status === "CONNECTING" || this.status === "RECONNECTING") {
        this.setStatus("WAKING_SERVER");
      }
    }, WAKING_THRESHOLD_MS);

    let socket: WebSocket;
    try {
      socket = new WebSocket(this.relayUrl);
    } catch {
      this.clearTimers();
      this.setStatus("DISCONNECTED");
      this.callbacks.onError("Endereço do servidor WebSocket inválido.");
      return;
    }

    this.ws = socket;

    socket.onopen = () => {
      if (this.wakingTimer) {
        clearTimeout(this.wakingTimer);
        this.wakingTimer = null;
      }
      this.reconnectAttempt = 0;
      this.lastMessageAt = Date.now();

      const deviceName = getDeviceName();

      if (this.pendingJoin) {
        this.sendRaw({
          type: "JOIN_WITH_CODE",
          code: this.pendingJoin.code,
          phoneId: this.pendingJoin.phoneId,
          deviceName,
        });
      } else if (this.pairing) {
        this.sendRaw({
          type: "AUTH_RECONNECT",
          tvId: this.pairing.tvId,
          phoneId: this.pairing.phoneId,
          pairToken: this.pairing.pairToken,
          deviceName,
        });
      }
    };

    socket.onmessage = (event) => {
      this.lastMessageAt = Date.now();
      try {
        const msg = JSON.parse(String(event.data)) as RelayToPhoneMessage;
        this.handleMessage(msg);
      } catch {
        // Ignore malformed frames
      }
    };

    socket.onerror = () => {
      // onclose will handle reconnect
    };

    socket.onclose = () => {
      if (this.wakingTimer) {
        clearTimeout(this.wakingTimer);
        this.wakingTimer = null;
      }
      this.ws = null;

      if (this.manuallyClosed) {
        this.setStatus("DISCONNECTED");
        return;
      }

      if (this.pairing) {
        this.scheduleReconnect();
      } else {
        this.setStatus("DISCONNECTED");
      }
    };
  }

  private scheduleReconnect(): void {
    const delay =
      BACKOFF_MS[Math.min(this.reconnectAttempt, BACKOFF_MS.length - 1)];
    this.reconnectAttempt += 1;
    this.setStatus("RECONNECTING");

    this.reconnectTimer = setTimeout(() => {
      if (!this.manuallyClosed && this.pairing) {
        this.openSocket(true);
      }
    }, delay);
  }

  private sendRaw(msg: PhoneToRelayMessage): boolean {
    if (!this.ws || this.ws.readyState !== WebSocket.OPEN) return false;
    try {
      this.ws.send(JSON.stringify(msg));
      return true;
    } catch {
      return false;
    }
  }

  private handleMessage(msg: RelayToPhoneMessage): void {
    switch (msg.type) {
      case "PAIR_APPROVED": {
        const phoneId = this.pendingJoin?.phoneId || this.pairing?.phoneId || "";
        this.pendingJoin = null;
        this.pairing = {
          tvId: msg.tvId,
          phoneId,
          pairToken: msg.pairToken,
          tvName: msg.tvName || "SmartTV",
          relayUrl: this.relayUrl,
        };
        this.setStatus("CONNECTED");
        this.callbacks.onPairApproved({
          tvId: msg.tvId,
          pairToken: msg.pairToken,
          tvName: msg.tvName || "SmartTV",
          state: msg.state,
        });
        break;
      }
      case "PAIR_REJECTED": {
        this.pendingJoin = null;
        this.setStatus("DISCONNECTED");
        this.callbacks.onPairRejected(
          msg.reason || "Pareamento recusado pela TV."
        );
        this.disconnect();
        break;
      }
      case "CONNECTED": {
        this.setStatus("CONNECTED");
        if (msg.state) {
          this.callbacks.onTvState(msg.state);
        } else if (msg.tvName) {
          this.callbacks.onTvState({ tvName: msg.tvName });
        }
        if (this.pendingCommands.length > 0) {
          const queued = this.pendingCommands.splice(0);
          for (const cmd of queued) {
            this.sendCommand(cmd.action, cmd.payload);
          }
        }
        break;
      }
      case "AUTH_FAILED": {
        this.pairing = null;
        this.setStatus("DISCONNECTED");
        this.callbacks.onAuthFailed(
          msg.reason || "Sessão expirada. Pareie novamente com a TV."
        );
        this.disconnect();
        break;
      }
      case "TV_STATE": {
        this.setStatus("CONNECTED");
        this.callbacks.onTvState(msg.state);
        break;
      }
      case "TV_FEEDBACK": {
        this.callbacks.onTvFeedback(msg.kind, msg.message);
        break;
      }
      case "TV_OFFLINE": {
        this.setStatus("TV_OFFLINE");
        break;
      }
      case "ERROR": {
        this.callbacks.onError(msg.message || "Erro na comunicação com a TV.");
        break;
      }
    }
  }
}
