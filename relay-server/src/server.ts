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

if (require.main === module) {
  const PORT = Number(process.env.PORT) || 10000;
  const { server } = createRelayServer();
  server.listen(PORT, () => {
    console.log(`[relay-server] Listening on port ${PORT}`);
  });
}
