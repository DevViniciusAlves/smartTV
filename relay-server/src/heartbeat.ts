import { WebSocket, WebSocketServer } from "ws";

export interface AliveWebSocket extends WebSocket {
  isAlive?: boolean;
}

export const HEARTBEAT_INTERVAL_MS = 25_000;

export function setupHeartbeat(
  wss: WebSocketServer,
  intervalMs: number = HEARTBEAT_INTERVAL_MS
): NodeJS.Timeout {
  wss.on("connection", (ws: AliveWebSocket) => {
    ws.isAlive = true;
    ws.on("pong", () => {
      ws.isAlive = true;
    });
  });

  const interval = setInterval(() => {
    wss.clients.forEach((client) => {
      const ws = client as AliveWebSocket;
      if (ws.isAlive === false) {
        ws.terminate();
        return;
      }
      ws.isAlive = false;
      ws.ping();
    });
  }, intervalMs);

  interval.unref();

  wss.on("close", () => {
    clearInterval(interval);
  });

  return interval;
}
