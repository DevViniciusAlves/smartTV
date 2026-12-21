import http from "http";
import express from "express";
import cors from "cors";
import { WebSocketServer } from "ws";
import { RoomManager } from "./roomManager";
import { setupHeartbeat } from "./heartbeat";

export interface RelayServerInstance {
  app: express.Express;
  server: http.Server;
  wss: WebSocketServer;
  roomManager: RoomManager;
  close: () => Promise<void>;
}

export function createRelayServer(heartbeatIntervalMs?: number): RelayServerInstance {
  const app = express();
  app.use(cors());
  app.use(express.json());

  const roomManager = new RoomManager();

  app.get("/health", (_req, res) => {
    res.json({
      status: "ok",
      uptime: process.uptime(),
      rooms: roomManager.getRoomCount(),
      timestamp: new Date().toISOString(),
    });
  });

  const server = http.createServer(app);
  const wss = new WebSocketServer({ server });

  setupHeartbeat(wss, heartbeatIntervalMs);

  wss.on("connection", (ws) => {
    ws.on("message", (data) => {
      roomManager.handleMessage(ws, data.toString());
    });

    ws.on("close", () => {
      roomManager.handleDisconnect(ws);
    });

    ws.on("error", () => {
      roomManager.handleDisconnect(ws);
    });
  });

  const close = async (): Promise<void> => {
    roomManager.dispose();
    for (const client of wss.clients) {
      client.terminate();
    }
    await new Promise<void>((resolve) => wss.close(() => resolve()));
    await new Promise<void>((resolve) => server.close(() => resolve()));
  };

  return { app, server, wss, roomManager, close };
}

/**
 * Self-ping keepalive: free-tier hosts (Render) spin the service down after
 * ~15 min without inbound traffic, and the first connection then pays a slow
 * cold start. Pinging our own /health every 8 minutes counts as inbound
 * traffic and keeps the instance warm, so phones/TVs reconnect instantly.
 * RENDER_EXTERNAL_URL is injected automatically by Render; SELF_PING_URL
 * can be set manually on other hosts.
 */
function startSelfKeepAlive(): NodeJS.Timeout | null {
  const baseUrl = process.env.RENDER_EXTERNAL_URL || process.env.SELF_PING_URL;
  if (!baseUrl) return null;

  const healthUrl = `${baseUrl.replace(/\/+$/, "")}/health`;
  const timer = setInterval(() => {
    void fetch(healthUrl).catch(() => {
      // Next ping retries; a failed ping must never crash the relay.
    });
  }, 8 * 60 * 1000);
  timer.unref();
  console.log(`[relay-server] Self-keepalive pinging ${healthUrl} every 8 min`);
  return timer;
}

if (require.main === module) {
  const PORT = Number(process.env.PORT) || 10000;
  const { server } = createRelayServer();
  startSelfKeepAlive();
  server.listen(PORT, () => {
    console.log(`[relay-server] Listening on port ${PORT}`);
  });
}
