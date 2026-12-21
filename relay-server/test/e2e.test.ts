import { describe, it, before, after } from "node:test";
import assert from "node:assert/strict";
import { AddressInfo } from "node:net";
import dgram from "dgram";
import WebSocket from "ws";
import { createRelayServer, RelayServerInstance } from "../src/server";

interface JsonMessage {
  type: string;
  [key: string]: unknown;
}

class TestWsClient {
  public ws: WebSocket;
  private queue: JsonMessage[] = [];
  private waiters: Array<(msg: JsonMessage) => void> = [];

  constructor(url: string) {
    this.ws = new WebSocket(url);
    this.ws.on("message", (data) => {
      const parsed = JSON.parse(data.toString()) as JsonMessage;
      const waiter = this.waiters.shift();
      if (waiter) {
        waiter(parsed);
      } else {
        this.queue.push(parsed);
      }
    });
  }

  public async waitOpen(): Promise<void> {
    if (this.ws.readyState === WebSocket.OPEN) return;
    await new Promise<void>((resolve, reject) => {
      this.ws.once("open", () => resolve());
      this.ws.once("error", (err) => reject(err));
    });
  }

  public send(msg: JsonMessage): void {
    this.ws.send(JSON.stringify(msg));
  }

  public async nextMessage(timeoutMs = 3000): Promise<JsonMessage> {
    const queued = this.queue.shift();
    if (queued) return queued;

    return await new Promise<JsonMessage>((resolve, reject) => {
      const timer = setTimeout(() => {
        const idx = this.waiters.indexOf(onMsg);
        if (idx >= 0) this.waiters.splice(idx, 1);
        reject(new Error(`Timed out waiting for WebSocket message after ${timeoutMs}ms`));
      }, timeoutMs);

      const onMsg = (msg: JsonMessage) => {
        clearTimeout(timer);
        resolve(msg);
      };
      this.waiters.push(onMsg);
    });
  }

  public async close(): Promise<void> {
    if (this.ws.readyState === WebSocket.CLOSED) return;
    await new Promise<void>((resolve) => {
      this.ws.once("close", () => resolve());
      this.ws.close();
    });
  }
}

describe("SmartTV Relay Server E2E", () => {
  let relay: RelayServerInstance;
  let baseUrl: string;
  let wsUrl: string;

  before(async () => {
    relay = createRelayServer(60_000);
    await new Promise<void>((resolve) => {
      relay.server.listen(0, "127.0.0.1", () => resolve());
    });
    const addr = relay.server.address() as AddressInfo;
    baseUrl = `http://127.0.0.1:${addr.port}`;
    wsUrl = `ws://127.0.0.1:${addr.port}`;
  });

  after(async () => {
    await relay.close();
  });

  it("GET /health returns status ok and room count", async () => {
    const res = await fetch(`${baseUrl}/health`);
    assert.equal(res.status, 200);
    const body = (await res.json()) as Record<string, unknown>;
    assert.equal(body.status, "ok");
    assert.equal(typeof body.uptime, "number");
    assert.equal(typeof body.rooms, "number");
    assert.equal(typeof body.timestamp, "string");
  });

  it("full flow: pair with 6-digit code, REMOTE_CMD, TV_STATE, disconnect, AUTH_RECONNECT, TV_OFFLINE", async () => {
    const tvId = "tv-living-room-01";
    const tvName = "Sala SmartTV";
    const phoneId = "phone-pixel-01";
    const deviceName = "Pixel 9";
    const pairToken = "perm-token-abc123";
    const initialState = {
      volume: 45,
      muted: false,
      activeStream: "youtube",
      currentView: "player",
      inputLocked: false,
      tvName,
      appVersion: "1.0.0",
    };

    // 1. Connect TV and register
    const tv = new TestWsClient(wsUrl);
    await tv.waitOpen();
    tv.send({ type: "REGISTER_TV", tvId, tvName });
    const regResp = await tv.nextMessage();
    assert.deepEqual(regResp, { type: "REGISTERED", tvId });

    // 2. Request 6-digit pair code
    tv.send({ type: "REQUEST_PAIR_CODE", tvId });
    const codeResp = await tv.nextMessage();
    assert.equal(codeResp.type, "PAIR_CODE");
    assert.equal(codeResp.expiresInSeconds, 300);
    assert.match(String(codeResp.code), /^\d{6}$/);
    const pairCode = String(codeResp.code);

    // 3. Connect phone and test invalid code first
    const phone = new TestWsClient(wsUrl);
    await phone.waitOpen();
    phone.send({
      type: "JOIN_WITH_CODE",
      code: "000000",
      phoneId,
      deviceName,
    });
    const invalidResp = await phone.nextMessage();
    assert.equal(invalidResp.type, "ERROR");

    // 4. Phone joins with valid 6-digit code
    phone.send({
      type: "JOIN_WITH_CODE",
      code: pairCode,
      phoneId,
      deviceName,
    });
    const pairReq = await tv.nextMessage();
    assert.deepEqual(pairReq, {
      type: "PAIR_REQUEST",
      phoneId,
      deviceName,
    });

    // 5. TV approves pairing
    tv.send({
      type: "PAIR_APPROVED",
      tvId,
      phoneId,
      pairToken,
      tvName,
      state: initialState,
    });
    const pairApproved = await phone.nextMessage();
    assert.deepEqual(pairApproved, {
      type: "PAIR_APPROVED",
      tvId,
      pairToken,
      tvName,
      state: initialState,
    });

    // 6. Phone sends REMOTE_CMD -> TV receives it
    phone.send({
      type: "REMOTE_CMD",
      tvId,
      phoneId,
      pairToken,
      action: "OPEN_STREAM",
      payload: { streamId: "netflix" },
    });
    const remoteCmd = await tv.nextMessage();
    assert.deepEqual(remoteCmd, {
      type: "REMOTE_CMD",
      phoneId,
      pairToken,
      action: "OPEN_STREAM",
      payload: { streamId: "netflix" },
    });

    // 7. TV sends TV_STATE and TV_FEEDBACK -> Phone receives them
    const updatedState = { ...initialState, activeStream: "netflix", volume: 60 };
    tv.send({ type: "TV_STATE", tvId, state: updatedState });
    const stateMsg = await phone.nextMessage();
    assert.deepEqual(stateMsg, { type: "TV_STATE", state: updatedState });

    tv.send({
      type: "TV_FEEDBACK",
      tvId,
      kind: "info",
      message: "Abrindo Netflix",
    });
    const feedbackMsg = await phone.nextMessage();
    assert.deepEqual(feedbackMsg, {
      type: "TV_FEEDBACK",
      kind: "info",
      message: "Abrindo Netflix",
    });

    // 8. Phone disconnects -> TV receives PHONE_DISCONNECTED
    await phone.close();
    const phoneDisc = await tv.nextMessage();
    assert.deepEqual(phoneDisc, { type: "PHONE_DISCONNECTED", phoneId });

    // 9. Phone reconnects permanently with AUTH_RECONNECT
    const phone2 = new TestWsClient(wsUrl);
    await phone2.waitOpen();
    phone2.send({
      type: "AUTH_RECONNECT",
      tvId,
      phoneId,
      pairToken,
      deviceName,
    });
    const verifyMsg = await tv.nextMessage();
    assert.deepEqual(verifyMsg, {
      type: "VERIFY_PHONE",
      phoneId,
      pairToken,
      deviceName,
    });

    tv.send({
      type: "AUTH_OK",
      tvId,
      phoneId,
      state: updatedState,
    });
    const connectedMsg = await phone2.nextMessage();
    assert.deepEqual(connectedMsg, {
      type: "CONNECTED",
      tvId,
      tvName,
      state: updatedState,
    });

    // 10. TV disconnects -> Phone receives TV_OFFLINE
    await tv.close();
    const tvOfflineMsg = await phone2.nextMessage();
    assert.equal(tvOfflineMsg.type, "TV_OFFLINE");

    // 11. Sending REMOTE_CMD while TV is offline -> Phone receives TV_OFFLINE
    phone2.send({
      type: "REMOTE_CMD",
      tvId,
      phoneId,
      pairToken,
      action: "VOL_UP",
    });
    const offlineCmdResp = await phone2.nextMessage();
    assert.equal(offlineCmdResp.type, "TV_OFFLINE");

    await phone2.close();
  });

  it("WAKE_PC sends a magic packet to the configured destination", async () => {
    const listener = dgram.createSocket("udp4");
    const port = await new Promise<number>((resolve) => {
      listener.bind(0, "127.0.0.1", () =>
        resolve((listener.address() as AddressInfo).port)
      );
    });

    process.env.WOL_HOST = "127.0.0.1";
    process.env.WOL_PORT = String(port);

    const received = new Promise<Buffer>((resolve) => {
      listener.once("message", (msg) => resolve(msg));
    });

    const phone = new TestWsClient(wsUrl);
    await phone.waitOpen();
    phone.send({
      type: "WAKE_PC",
      tvId: "tv-wake-01",
      phoneId: "phone-wake-01",
      pairToken: "perm-token-wake",
      mac: "a4:bb:6d:11:22:33",
    });

    const feedback = await phone.nextMessage();
    assert.equal(feedback.type, "TV_FEEDBACK");
    assert.equal(feedback.kind, "wake");
    assert.match(
      String(feedback.message),
      /Pacote mágico enviado para A4:BB:6D:11:22:33 \(127\.0\.0\.1:\d+\)/
    );

    const packet = await received;
    assert.equal(packet.length, 102); // 6 x FF + 16 x 6-byte MAC
    assert.ok(packet.subarray(0, 6).every((byte) => byte === 0xff));
    const macBytes = [0xa4, 0xbb, 0x6d, 0x11, 0x22, 0x33];
    for (let i = 0; i < 16; i++) {
      assert.deepEqual(
        Array.from(packet.subarray(6 + i * 6, 12 + i * 6)),
        macBytes
      );
    }

    await phone.close();
    await new Promise<void>((resolve) => listener.close(() => resolve()));
    delete process.env.WOL_HOST;
    delete process.env.WOL_PORT;
  });

  it("WAKE_PC without a known MAC returns guidance instead of sending", async () => {
    const phone = new TestWsClient(wsUrl);
    await phone.waitOpen();
    phone.send({
      type: "WAKE_PC",
      tvId: "tv-unknown-mac-01",
      phoneId: "phone-wake-02",
      pairToken: "perm-token-wake-2",
    });

    const feedback = await phone.nextMessage();
    assert.equal(feedback.type, "TV_FEEDBACK");
    assert.equal(feedback.kind, "wake");
    assert.match(String(feedback.message), /MAC do PC desconhecido/);

    await phone.close();
  });

  it("PING gets PONG and a phone parked while the TV is offline auto-connects on REGISTER_TV", async () => {
    const tvId = "tv-park-01";
    const tvName = "Parked TV";
    const phoneId = "phone-park-01";
    const pairToken = "perm-token-park";
    const state = { volume: 33, muted: false, tvName };

    const phone = new TestWsClient(wsUrl);
    await phone.waitOpen();

    phone.send({ type: "PING" });
    const pong = await phone.nextMessage();
    assert.deepEqual(pong, { type: "PONG" });

    // TV is not registered yet: phone is parked with TV_OFFLINE, not dropped.
    phone.send({
      type: "AUTH_RECONNECT",
      tvId,
      phoneId,
      pairToken,
      deviceName: "Parked Phone",
    });
    const offline = await phone.nextMessage();
    assert.equal(offline.type, "TV_OFFLINE");

    // TV comes online: relay must re-verify the parked phone automatically.
    const tv = new TestWsClient(wsUrl);
    await tv.waitOpen();
    tv.send({ type: "REGISTER_TV", tvId, tvName });
    const registered = await tv.nextMessage();
    assert.deepEqual(registered, { type: "REGISTERED", tvId });

    const verify = await tv.nextMessage();
    assert.deepEqual(verify, {
      type: "VERIFY_PHONE",
      phoneId,
      pairToken,
      deviceName: "Parked Phone",
    });

    tv.send({ type: "AUTH_OK", tvId, phoneId, state });
    const connected = await phone.nextMessage();
    assert.deepEqual(connected, {
      type: "CONNECTED",
      tvId,
      tvName,
      state,
    });

    // Commands flow immediately after the automatic reconnection.
    phone.send({
      type: "REMOTE_CMD",
      tvId,
      phoneId,
      pairToken,
      action: "VOL_UP",
    });
    const cmd = await tv.nextMessage();
    assert.equal(cmd.type, "REMOTE_CMD");
    assert.equal(cmd.action, "VOL_UP");

    await phone.close();
    await tv.close();
  });
});
