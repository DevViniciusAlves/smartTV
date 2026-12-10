import dgram from "dgram";

export interface WolConfig {
  host: string;
  port: number;
  fixedMac?: string;
}

/**
 * Wake-on-LAN configuration from environment:
 * - WOL_HOST: destination host/broadcast address (default 255.255.255.255)
 * - WOL_PORT: destination UDP port (default 9)
 * - WOL_MAC:  optional fixed MAC override for the target PC
 */
export function getWolConfig(): WolConfig {
  const host = process.env.WOL_HOST?.trim() || "255.255.255.255";
  const portRaw = Number(process.env.WOL_PORT);
  const port =
    Number.isInteger(portRaw) && portRaw > 0 && portRaw <= 65535 ? portRaw : 9;
  const fixedMac = process.env.WOL_MAC?.trim() || undefined;
  return { host, port, fixedMac };
}

export function normalizeMac(mac: string): string | null {
  const hex = mac.replace(/[^0-9a-fA-F]/g, "").toUpperCase();
  if (hex.length !== 12) return null;
  return (hex.match(/.{2}/g) || []).join(":");
}

export function buildMagicPacket(mac: string): Buffer {
  const normalized = normalizeMac(mac);
  if (!normalized) {
    throw new Error(`Invalid MAC address: ${mac}`);
  }
  const macBytes = normalized
    .split(":")
    .map((byte) => parseInt(byte, 16));
  const packet = Buffer.alloc(6 + 16 * 6);
  packet.fill(0xff, 0, 6);
  for (let i = 0; i < 16; i++) {
    packet.set(macBytes, 6 + i * 6);
  }
  return packet;
}

export function sendMagicPacket(
  mac: string,
  config: WolConfig = getWolConfig()
): Promise<{ host: string; port: number }> {
  return new Promise((resolve, reject) => {
    let packet: Buffer;
    try {
      packet = buildMagicPacket(mac);
    } catch (err) {
      reject(err);
      return;
    }

    const socket = dgram.createSocket("udp4");
    let settled = false;
    const finish = (err?: Error | null) => {
      if (settled) return;
      settled = true;
      try {
        socket.close();
      } catch {
        // Socket may already be closed
      }
      if (err) {
        reject(err);
      } else {
        resolve({ host: config.host, port: config.port });
      }
    };

    socket.once("error", (err) => finish(err));
    try {
      socket.setBroadcast(true);
    } catch {
      // Broadcast may be unavailable; unicast targets still work
    }
    socket.send(packet, config.port, config.host, (err) => finish(err));
  });
}
