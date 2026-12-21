import { WebSocket } from "ws";
import { getWolConfig, normalizeMac, sendMagicPacket } from "./wol";

const PAIR_CODE_TTL_MS = 5 * 60 * 1000; // 5 minutes
const PAIR_CODE_TTL_SECONDS = 300;

interface Room {
  tvId: string;
  tvName: string;
  tvSocket: WebSocket | null;
  phones: Map<string, WebSocket>; // authenticated phoneId -> ws
  approvedTokens: Map<string, string>; // phoneId -> last verified pairToken (for instant reconnect)
  lastState: Record<string, unknown> | null;
}

interface PairCodeEntry {
  tvId: string;
  expiresAt: number;
  timer: NodeJS.Timeout;
}

interface PendingPhone {
  ws: WebSocket;
  tvId: string;
  phoneId: string;
  deviceName: string;
  pairToken?: string;
}

interface SocketMeta {
  role: "tv" | "phone";
  tvId?: string;
  phoneId?: string;
}

export class RoomManager {
  private rooms = new Map<string, Room>();
  private pairCodes = new Map<string, PairCodeEntry>();
  private pendingPhones = new Map<string, PendingPhone>(); // key: `${tvId}:${phoneId}`
  private socketMeta = new WeakMap<WebSocket, SocketMeta>();
  private lastKnownMac = new Map<string, string>(); // tvId -> MAC address

  public getRoomCount(): number {
    return this.rooms.size;
  }

  public dispose(): void {
    for (const entry of this.pairCodes.values()) {
      clearTimeout(entry.timer);
    }
    this.pairCodes.clear();
    this.pendingPhones.clear();
    this.rooms.clear();
  }

  public handleMessage(ws: WebSocket, rawData: string): void {
    let msg: Record<string, unknown>;
    try {
      msg = JSON.parse(rawData);
    } catch {
      this.send(ws, { type: "ERROR", message: "Invalid JSON payload" });
      return;
    }

    if (!msg || typeof msg.type !== "string") {
      this.send(ws, { type: "ERROR", message: "Missing message type" });
      return;
    }

    switch (msg.type) {
      // App-level liveness probe (browser WebSocket cannot send protocol pings)
      case "PING":
        this.send(ws, { type: "PONG" });
        break;

      // TV -> Relay
      case "REGISTER_TV":
        this.handleRegisterTv(ws, msg);
        break;
      case "REQUEST_PAIR_CODE":
        this.handleRequestPairCode(ws, msg);
        break;
      case "PAIR_APPROVED":
        this.handlePairApproved(msg);
        break;
      case "PAIR_REJECTED":
        this.handlePairRejected(msg);
        break;
      case "AUTH_OK":
        this.handleAuthOk(msg);
        break;
      case "AUTH_FAILED":
        this.handleAuthFailed(msg);
        break;
      case "TV_STATE":
        this.handleTvState(msg);
        break;
      case "TV_FEEDBACK":
        this.handleTvFeedback(msg);
        break;
      case "TV_OFFLINE":
        this.handleTvOfflineMsg(msg);
        break;
      case "REVOKE_PHONE":
        this.handleRevokePhone(msg);
        break;

      // Phone -> Relay
      case "JOIN_WITH_CODE":
        this.handleJoinWithCode(ws, msg);
        break;
      case "AUTH_RECONNECT":
        this.handleAuthReconnect(ws, msg);
        break;
      case "REMOTE_CMD":
        this.handleRemoteCmd(ws, msg);
        break;
      case "WAKE_PC":
        this.handleWakePc(ws, msg);
        break;
      case "UNPAIR":
        this.handleUnpair(ws, msg);
        break;

      default:
        this.send(ws, {
          type: "ERROR",
          message: `Unknown message type: ${msg.type}`,
        });
    }
  }

  public handleDisconnect(ws: WebSocket): void {
    const meta = this.socketMeta.get(ws);
    if (!meta) return;

    if (meta.role === "tv" && meta.tvId) {
      const room = this.rooms.get(meta.tvId);
      if (room && room.tvSocket === ws) {
        room.tvSocket = null;
        // Notify all authenticated phones in the room
        for (const phoneWs of room.phones.values()) {
          this.send(phoneWs, {
            type: "TV_OFFLINE",
            reason: "TV disconnected",
          });
        }
        // Notify any pending phones waiting on this TV, but keep them parked:
        // when the TV re-registers we re-verify them automatically instead of
        // leaving the phone stuck on TV_OFFLINE until it is reopened.
        for (const pending of this.pendingPhones.values()) {
          if (pending.tvId === meta.tvId) {
            this.send(pending.ws, {
              type: "TV_OFFLINE",
              reason: "TV disconnected",
            });
          }
        }
        if (room.phones.size === 0 && !this.hasPendingPhone(meta.tvId)) {
          this.rooms.delete(meta.tvId);
        }
      }
    } else if (meta.role === "phone" && meta.phoneId) {
      const tvId = meta.tvId;
      if (tvId) {
        const pendingKey = `${tvId}:${meta.phoneId}`;
        const pending = this.pendingPhones.get(pendingKey);
        if (pending && pending.ws === ws) {
          this.pendingPhones.delete(pendingKey);
        }

        const room = this.rooms.get(tvId);
        if (room) {
          const existingPhoneWs = room.phones.get(meta.phoneId);
          if (existingPhoneWs === ws) {
            room.phones.delete(meta.phoneId);
            if (room.tvSocket) {
              this.send(room.tvSocket, {
                type: "PHONE_DISCONNECTED",
                phoneId: meta.phoneId,
              });
            }
          }
          if (!room.tvSocket && room.phones.size === 0 && !this.hasPendingPhone(tvId)) {
            this.rooms.delete(tvId);
          }
        }
      }
    }
  }

  // ---- TV -> Relay handlers ----

  private handleRegisterTv(ws: WebSocket, msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    const tvName =
      typeof msg.tvName === "string" && msg.tvName.trim()
        ? msg.tvName.trim()
        : "SmartTV";

    if (!tvId) {
      this.send(ws, { type: "ERROR", message: "REGISTER_TV requires tvId" });
      return;
    }

    let room = this.rooms.get(tvId);
    if (room) {
      if (room.tvSocket && room.tvSocket !== ws) {
        const oldSocket = room.tvSocket;
        // Detach meta before closing so old socket's close event doesn't mark TV offline
        this.socketMeta.delete(oldSocket);
        if (oldSocket.readyState === WebSocket.OPEN) {
          oldSocket.close(1000, "Replaced by new TV connection");
        }
      }
      room.tvSocket = ws;
      room.tvName = tvName;
    } else {
      room = {
        tvId,
        tvName,
        tvSocket: ws,
        phones: new Map(),
        approvedTokens: new Map(),
        lastState: null,
      };
      this.rooms.set(tvId, room);
    }

    this.socketMeta.set(ws, { role: "tv", tvId });
    this.send(ws, { type: "REGISTERED", tvId });

    // Wake any phones that parked here while the TV was offline: ask the TV
    // to verify them again so they flip to CONNECTED without reopening the PWA.
    for (const pending of this.pendingPhones.values()) {
      if (pending.tvId !== tvId) continue;
      this.send(ws, {
        type: "VERIFY_PHONE",
        phoneId: pending.phoneId,
        pairToken: pending.pairToken ?? "",
        deviceName: pending.deviceName,
      });
    }
  }

  private handleRequestPairCode(
    ws: WebSocket,
    msg: Record<string, unknown>
  ): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    if (!tvId) {
      this.send(ws, {
        type: "ERROR",
        message: "REQUEST_PAIR_CODE requires tvId",
      });
      return;
    }

    const room = this.rooms.get(tvId);
    if (!room || !room.tvSocket) {
      this.send(ws, { type: "ERROR", message: "TV is not registered" });
      return;
    }

    // Remove any existing pair code for this tvId
    for (const [existingCode, entry] of this.pairCodes.entries()) {
      if (entry.tvId === tvId) {
        clearTimeout(entry.timer);
        this.pairCodes.delete(existingCode);
      }
    }

    const code = this.generateUniquePairCode();
    const timer = setTimeout(() => {
      this.pairCodes.delete(code);
    }, PAIR_CODE_TTL_MS);
    timer.unref();

    this.pairCodes.set(code, {
      tvId,
      expiresAt: Date.now() + PAIR_CODE_TTL_MS,
      timer,
    });

    this.send(ws, {
      type: "PAIR_CODE",
      code,
      expiresInSeconds: PAIR_CODE_TTL_SECONDS,
    });
  }

  private handlePairApproved(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId : "";
    const pairToken = typeof msg.pairToken === "string" ? msg.pairToken : "";
    const state = msg.state;

    if (!tvId || !phoneId) return;

    const room = this.rooms.get(tvId);
    const pendingKey = `${tvId}:${phoneId}`;
    const pending = this.pendingPhones.get(pendingKey);
    if (!room || !pending) return;

    this.pendingPhones.delete(pendingKey);
    room.phones.set(phoneId, pending.ws);
    if (pairToken) {
      room.approvedTokens.set(phoneId, pairToken);
    }
    if (state && typeof state === "object") {
      room.lastState = { ...(room.lastState || {}), ...(state as Record<string, unknown>) };
    }
    this.socketMeta.set(pending.ws, { role: "phone", tvId, phoneId });

    const tvName =
      typeof msg.tvName === "string" && msg.tvName ? msg.tvName : room.tvName;

    this.send(pending.ws, {
      type: "PAIR_APPROVED",
      tvId,
      pairToken,
      tvName,
      state,
    });
  }

  private handlePairRejected(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId : "";
    const reason =
      typeof msg.reason === "string" ? msg.reason : "Pairing rejected by TV";

    if (!tvId || !phoneId) return;

    const pendingKey = `${tvId}:${phoneId}`;
    const pending = this.pendingPhones.get(pendingKey);
    if (!pending) return;

    this.pendingPhones.delete(pendingKey);
    this.send(pending.ws, {
      type: "PAIR_REJECTED",
      reason,
    });
  }

  private handleAuthOk(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId : "";
    const state = msg.state;

    if (!tvId || !phoneId) return;

    const room = this.rooms.get(tvId);
    if (!room) return;

    if (state && typeof state === "object") {
      room.lastState = { ...(room.lastState || {}), ...(state as Record<string, unknown>) };
    }

    const pendingKey = `${tvId}:${phoneId}`;
    const pending = this.pendingPhones.get(pendingKey);
    if (!pending) {
      // Already fast-connected via cached token; state was already sent in CONNECTED
      return;
    }

    this.pendingPhones.delete(pendingKey);
    room.phones.set(phoneId, pending.ws);
    this.socketMeta.set(pending.ws, { role: "phone", tvId, phoneId });

    this.send(pending.ws, {
      type: "CONNECTED",
      tvId,
      tvName: room.tvName,
      state,
    });
  }

  private handleAuthFailed(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId : "";
    const reason =
      typeof msg.reason === "string" ? msg.reason : "Authentication failed";

    if (!tvId || !phoneId) return;

    const room = this.rooms.get(tvId);
    if (room) {
      room.approvedTokens.delete(phoneId);
      const activeWs = room.phones.get(phoneId);
      if (activeWs) {
        room.phones.delete(phoneId);
        this.send(activeWs, { type: "AUTH_FAILED", reason });
      }
    }

    const pendingKey = `${tvId}:${phoneId}`;
    const pending = this.pendingPhones.get(pendingKey);
    if (!pending) return;

    this.pendingPhones.delete(pendingKey);
    this.send(pending.ws, {
      type: "AUTH_FAILED",
      reason,
    });
  }

  private handleRevokePhone(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId.trim() : "";
    if (!tvId || !phoneId) return;

    const room = this.rooms.get(tvId);
    if (!room) return;

    room.approvedTokens.delete(phoneId);

    const activeWs = room.phones.get(phoneId);
    if (activeWs) {
      room.phones.delete(phoneId);
      this.send(activeWs, {
        type: "AUTH_FAILED",
        reason: "Este aparelho foi removido da TV.",
      });
    }

    const pendingKey = `${tvId}:${phoneId}`;
    const pending = this.pendingPhones.get(pendingKey);
    if (pending) {
      this.pendingPhones.delete(pendingKey);
      this.send(pending.ws, {
        type: "AUTH_FAILED",
        reason: "Este aparelho foi removido da TV.",
      });
    }
  }

  private handleTvState(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    if (!tvId) return;

    // Remember the TV's MAC address so WAKE_PC works after it goes offline
    const state = msg.state as Record<string, unknown> | undefined;
    const rawMac =
      state && typeof state.macAddress === "string" ? state.macAddress : "";
    const mac = normalizeMac(rawMac);
    if (mac) {
      this.lastKnownMac.set(tvId, mac);
    }

    const room = this.rooms.get(tvId);
    if (!room) return;

    if (state && typeof state === "object") {
      room.lastState = { ...(room.lastState || {}), ...state };
    }

    this.broadcastToPhones(room, {
      type: "TV_STATE",
      state: msg.state,
    });
  }

  private handleTvFeedback(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    if (!tvId) return;

    const room = this.rooms.get(tvId);
    if (!room) return;

    this.broadcastToPhones(room, {
      type: "TV_FEEDBACK",
      kind: msg.kind,
      message: msg.message,
    });
  }

  private handleTvOfflineMsg(msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId : "";
    if (!tvId) return;

    const room = this.rooms.get(tvId);
    if (!room) return;

    this.broadcastToPhones(room, {
      type: "TV_OFFLINE",
      reason: "TV is going offline",
    });
  }

  // ---- Phone -> Relay handlers ----

  private handleJoinWithCode(
    ws: WebSocket,
    msg: Record<string, unknown>
  ): void {
    const code = typeof msg.code === "string" ? msg.code.trim() : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId.trim() : "";
    const deviceName =
      typeof msg.deviceName === "string" && msg.deviceName.trim()
        ? msg.deviceName.trim()
        : "Remote Phone";

    if (!code || !phoneId) {
      this.send(ws, {
        type: "ERROR",
        message: "JOIN_WITH_CODE requires code and phoneId",
      });
      return;
    }

    const entry = this.pairCodes.get(code);
    if (!entry || Date.now() > entry.expiresAt) {
      if (entry) {
        clearTimeout(entry.timer);
        this.pairCodes.delete(code);
      }
      this.send(ws, {
        type: "ERROR",
        message: "Invalid or expired pair code",
      });
      return;
    }

    const room = this.rooms.get(entry.tvId);
    if (!room || !room.tvSocket || room.tvSocket.readyState !== WebSocket.OPEN) {
      this.send(ws, {
        type: "ERROR",
        message: "TV is offline",
      });
      return;
    }

    const pendingKey = `${entry.tvId}:${phoneId}`;
    this.pendingPhones.set(pendingKey, {
      ws,
      tvId: entry.tvId,
      phoneId,
      deviceName,
    });
    this.socketMeta.set(ws, { role: "phone", tvId: entry.tvId, phoneId });

    this.send(room.tvSocket, {
      type: "PAIR_REQUEST",
      phoneId,
      deviceName,
    });
  }

  private handleAuthReconnect(
    ws: WebSocket,
    msg: Record<string, unknown>
  ): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId.trim() : "";
    const pairToken =
      typeof msg.pairToken === "string" ? msg.pairToken.trim() : "";
    const deviceName =
      typeof msg.deviceName === "string" && msg.deviceName.trim()
        ? msg.deviceName.trim()
        : "Remote Phone";

    if (!tvId || !phoneId || !pairToken) {
      this.send(ws, {
        type: "ERROR",
        message: "AUTH_RECONNECT requires tvId, phoneId, and pairToken",
      });
      return;
    }

    const room = this.rooms.get(tvId);
    if (!room || !room.tvSocket || room.tvSocket.readyState !== WebSocket.OPEN) {
      // Park the phone instead of dropping it: handleRegisterTv re-verifies
      // parked phones as soon as the TV comes back online.
      this.pendingPhones.set(`${tvId}:${phoneId}`, {
        ws,
        tvId,
        phoneId,
        deviceName,
        pairToken,
      });
      this.socketMeta.set(ws, { role: "phone", tvId, phoneId });
      this.send(ws, {
        type: "TV_OFFLINE",
        reason: "TV is offline",
      });
      return;
    }

    const cachedToken = room.approvedTokens.get(phoneId);
    if (cachedToken && cachedToken === pairToken) {
      room.phones.set(phoneId, ws);
      this.socketMeta.set(ws, { role: "phone", tvId, phoneId });
      this.send(ws, {
        type: "CONNECTED",
        tvId,
        tvName: room.tvName,
        state: room.lastState || undefined,
      });

      this.send(room.tvSocket, {
        type: "VERIFY_PHONE",
        phoneId,
        pairToken,
        deviceName,
      });
      return;
    }

    const pendingKey = `${tvId}:${phoneId}`;
    this.pendingPhones.set(pendingKey, {
      ws,
      tvId,
      phoneId,
      deviceName,
      pairToken,
    });
    room.approvedTokens.set(phoneId, pairToken);
    this.socketMeta.set(ws, { role: "phone", tvId, phoneId });

    this.send(room.tvSocket, {
      type: "VERIFY_PHONE",
      phoneId,
      pairToken,
      deviceName,
    });
  }

  private handleRemoteCmd(ws: WebSocket, msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId.trim() : "";
    const pairToken =
      typeof msg.pairToken === "string" ? msg.pairToken : "";
    const action = typeof msg.action === "string" ? msg.action : "";

    if (!tvId || !phoneId || !action) {
      this.send(ws, {
        type: "ERROR",
        message: "REMOTE_CMD requires tvId, phoneId, and action",
      });
      return;
    }

    const room = this.rooms.get(tvId);
    if (!room || !room.tvSocket || room.tvSocket.readyState !== WebSocket.OPEN) {
      this.send(ws, {
        type: "TV_OFFLINE",
        reason: "TV is offline",
      });
      return;
    }

    const forwardMsg: Record<string, unknown> = {
      type: "REMOTE_CMD",
      phoneId,
      pairToken,
      action,
    };
    if (msg.payload !== undefined) {
      forwardMsg.payload = msg.payload;
    }

    this.send(room.tvSocket, forwardMsg);
  }

  private handleWakePc(ws: WebSocket, msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId.trim() : "";
    const pairToken =
      typeof msg.pairToken === "string" ? msg.pairToken.trim() : "";

    if (!tvId || !phoneId || !pairToken) {
      this.send(ws, {
        type: "TV_FEEDBACK",
        kind: "wake",
        message: "Pedido de wake inválido (tvId/phoneId/pairToken).",
      });
      return;
    }

    const config = getWolConfig();
    const envMac = config.fixedMac ? normalizeMac(config.fixedMac) : null;
    const phoneMac =
      typeof msg.mac === "string" ? normalizeMac(msg.mac) : null;
    const rememberedMac = this.lastKnownMac.get(tvId) || null;
    const mac = envMac || phoneMac || rememberedMac;

    if (!mac) {
      this.send(ws, {
        type: "TV_FEEDBACK",
        kind: "wake",
        message:
          "MAC do PC desconhecido. Ligue a SmartTV uma vez (ou configure WOL_MAC no relay) para registrar o MAC.",
      });
      return;
    }

    if (phoneMac) {
      this.lastKnownMac.set(tvId, phoneMac);
    }

    sendMagicPacket(mac, config)
      .then(({ host, port }) => {
        this.send(ws, {
          type: "TV_FEEDBACK",
          kind: "wake",
          message: `Pacote mágico enviado para ${mac} (${host}:${port}). Aguardando o PC ligar...`,
        });
      })
      .catch((err: unknown) => {
        const detail = err instanceof Error ? err.message : String(err);
        this.send(ws, {
          type: "TV_FEEDBACK",
          kind: "wake",
          message: `Falha ao enviar pacote mágico: ${detail}`,
        });
      });
  }

  private handleUnpair(ws: WebSocket, msg: Record<string, unknown>): void {
    const tvId = typeof msg.tvId === "string" ? msg.tvId.trim() : "";
    const phoneId = typeof msg.phoneId === "string" ? msg.phoneId.trim() : "";
    if (!tvId || !phoneId) return;

    const room = this.rooms.get(tvId);
    if (!room) return;

    if (room.phones.get(phoneId) === ws) {
      room.phones.delete(phoneId);
    }
    room.approvedTokens.delete(phoneId);
    this.pendingPhones.delete(`${tvId}:${phoneId}`);

    if (room.tvSocket && room.tvSocket.readyState === WebSocket.OPEN) {
      this.send(room.tvSocket, {
        type: "PHONE_DISCONNECTED",
        phoneId,
      });
    }
  }

  private hasPendingPhone(tvId: string): boolean {
    for (const pending of this.pendingPhones.values()) {
      if (pending.tvId === tvId) return true;
    }
    return false;
  }

  // ---- Helpers ----

  private generateUniquePairCode(): string {
    for (let i = 0; i < 100; i++) {
      const code = String(Math.floor(100000 + Math.random() * 900000));
      if (!this.pairCodes.has(code)) {
        return code;
      }
    }
    // Fallback if somehow saturated
    return String(Math.floor(100000 + Math.random() * 900000));
  }

  private broadcastToPhones(
    room: Room,
    payload: Record<string, unknown>
  ): void {
    for (const phoneWs of room.phones.values()) {
      this.send(phoneWs, payload);
    }
  }

  private send(ws: WebSocket, payload: Record<string, unknown>): void {
    if (ws.readyState === WebSocket.OPEN) {
      ws.send(JSON.stringify(payload));
    }
  }
}
