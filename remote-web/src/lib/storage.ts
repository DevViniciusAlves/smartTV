export interface PairingData {
  tvId: string;
  phoneId: string;
  pairToken: string;
  tvName: string;
  relayUrl: string;
}

const PAIRING_STORAGE_KEY = "smarttv_remote_pairing_v1";
const PHONE_ID_STORAGE_KEY = "smarttv_remote_phone_id_v1";
const RELAY_URL_STORAGE_KEY = "smarttv_remote_relay_url_v1";
const WAKE_MAC_STORAGE_KEY = "smarttv_remote_wake_mac_v1";

/** Persist the TV's MAC address so Wake-on-LAN works while the TV is offline. */
export function saveWakeMac(mac: string): void {
  if (typeof window === "undefined" || !mac) return;
  try {
    window.localStorage.setItem(WAKE_MAC_STORAGE_KEY, mac);
  } catch {
    // Ignore storage access errors
  }
}

export function getWakeMac(): string | null {
  if (typeof window === "undefined") return null;
  try {
    return window.localStorage.getItem(WAKE_MAC_STORAGE_KEY) || null;
  } catch {
    return null;
  }
}

export function getDefaultRelayUrl(): string {
  return process.env.NEXT_PUBLIC_WS_URL || "ws://localhost:10000";
}

export function getSavedRelayUrl(): string {
  if (typeof window === "undefined") return getDefaultRelayUrl();
  try {
    const saved = window.localStorage.getItem(RELAY_URL_STORAGE_KEY);
    if (saved && saved.trim().length > 0) return saved.trim();
  } catch {
    // Ignore storage access errors
  }
  return getDefaultRelayUrl();
}

export function saveRelayUrl(url: string): void {
  if (typeof window === "undefined") return;
  try {
    const trimmed = url.trim();
    if (!trimmed) {
      window.localStorage.removeItem(RELAY_URL_STORAGE_KEY);
    } else {
      window.localStorage.setItem(RELAY_URL_STORAGE_KEY, trimmed);
    }
  } catch {
    // Ignore storage access errors
  }
}

export function getOrCreatePhoneId(): string {
  if (typeof window === "undefined") return "phone-ssr";
  try {
    const existing = window.localStorage.getItem(PHONE_ID_STORAGE_KEY);
    if (existing) return existing;
    const generated =
      typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
        ? `phone-${crypto.randomUUID().slice(0, 12)}`
        : `phone-${Math.random().toString(36).slice(2, 10)}${Date.now().toString(36).slice(-4)}`;
    window.localStorage.setItem(PHONE_ID_STORAGE_KEY, generated);
    return generated;
  } catch {
    return `phone-${Math.random().toString(36).slice(2, 10)}`;
  }
}

export function getDeviceName(): string {
  if (typeof navigator === "undefined") return "Celular";
  const ua = navigator.userAgent || "";
  if (/iPhone/i.test(ua)) return "iPhone";
  if (/iPad/i.test(ua)) return "iPad";
  if (/Android/i.test(ua)) {
    const match = ua.match(/Android\s+[^;]+;\s*([^)]+)\)/i);
    if (match && match[1]) {
      const model = match[1].replace(/Build\/.*$/i, "").trim();
      if (model.length > 0 && model.length <= 28) return model;
    }
    return "Android";
  }
  return "Navegador Mobile";
}

export function loadPairingData(): PairingData | null {
  if (typeof window === "undefined") return null;
  try {
    const raw = window.localStorage.getItem(PAIRING_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<PairingData>;
    if (!parsed.tvId || !parsed.phoneId || !parsed.pairToken) return null;
    return {
      tvId: parsed.tvId,
      phoneId: parsed.phoneId,
      pairToken: parsed.pairToken,
      tvName: parsed.tvName || "SmartTV",
      relayUrl: parsed.relayUrl || getSavedRelayUrl(),
    };
  } catch {
    return null;
  }
}

export function savePairingData(data: PairingData): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(PAIRING_STORAGE_KEY, JSON.stringify(data));
    if (data.relayUrl) {
      window.localStorage.setItem(RELAY_URL_STORAGE_KEY, data.relayUrl);
    }
  } catch {
    // Ignore storage access errors
  }
}

export function clearPairingData(): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.removeItem(PAIRING_STORAGE_KEY);
  } catch {
    // Ignore storage access errors
  }
}
