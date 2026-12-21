import type { TvState } from "./protocol";

export interface PairingData {
  tvId: string;
  phoneId: string;
  pairToken: string;
  tvName: string;
  relayUrl: string;
}

const PAIRING_STORAGE_KEY = "smarttv_remote_pairing_v1";
const PHONE_ID_STORAGE_KEY = "smarttv_remote_phone_id_v1";
const WAKE_MAC_STORAGE_KEY = "smarttv_remote_wake_mac_v1";
const DEVICE_NAME_STORAGE_KEY = "smarttv_remote_device_name_v1";
const LAST_TV_STATE_KEY = "smarttv_remote_last_state_v1";

/** Official locked relay server URL — cannot be overridden by end users. */
export const OFFICIAL_RELAY_URL =
  process.env.NEXT_PUBLIC_WS_URL || "wss://smarttv-t25i.onrender.com";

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
  return OFFICIAL_RELAY_URL;
}

export function getSavedRelayUrl(): string {
  // Always locked to the official server
  return OFFICIAL_RELAY_URL;
}

export function saveRelayUrl(_url: string): void {
  // Intentionally no-op: server URL is locked to OFFICIAL_RELAY_URL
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

function detectIphoneModel(): string {
  if (typeof window === "undefined" || typeof screen === "undefined") return "iPhone";
  const w = Math.min(screen.width, screen.height);
  const h = Math.max(screen.width, screen.height);
  const dpr = Math.round(window.devicePixelRatio || 2);

  if (w === 440 && h === 956) return "iPhone 16 Pro Max";
  if (w === 402 && h === 874) return "iPhone 16 Pro";
  if (w === 430 && h === 932) return "iPhone 14/15/16 Plus/Max";
  if (w === 393 && h === 852) return "iPhone 14/15/16";
  if (w === 428 && h === 926) return "iPhone 12/13/14 Pro Max";
  if (w === 390 && h === 844) return "iPhone 12/13/14";
  if (w === 375 && h === 812) return "iPhone X/XS/11 Pro/Mini";
  if (w === 414 && h === 896 && dpr === 3) return "iPhone XS/11 Pro Max";
  if (w === 414 && h === 896) return "iPhone XR/11";
  if (w === 375 && h === 667) return "iPhone SE/8";
  return "iPhone";
}

function normalizeAndroidModel(rawModel: string): string {
  const m = rawModel.replace(/Build\/.*$/i, "").trim();
  if (!m || m.toUpperCase() === "K") return "Android";
  if (/^SM-/i.test(m)) return `Samsung (${m})`;
  if (/^(Redmi|POCO|Mi\s|2[1-5]\d{5})/i.test(m)) return `Xiaomi ${m}`;
  if (/^moto/i.test(m)) return `Motorola ${m}`;
  return m.slice(0, 28);
}

let cachedHighEntropyModel: string | null = null;

/** Asynchronously warms up Chromium User-Agent Client Hints for exact Android/PC models. */
export function warmUpDeviceNameDetection(): void {
  if (typeof navigator === "undefined") return;
  const nav = navigator as Navigator & {
    userAgentData?: {
      getHighEntropyValues?: (hints: string[]) => Promise<{ model?: string; platform?: string }>;
    };
  };
  if (nav.userAgentData?.getHighEntropyValues) {
    nav.userAgentData
      .getHighEntropyValues(["model", "platform"])
      .then((vals) => {
        if (vals?.model && vals.model.trim().length > 1) {
          cachedHighEntropyModel = normalizeAndroidModel(vals.model.trim());
        }
      })
      .catch(() => {});
  }
}

export function detectDeviceName(): string {
  if (typeof navigator === "undefined") return "Celular";
  const ua = navigator.userAgent || "";

  if (/iPhone/i.test(ua)) {
    const model = detectIphoneModel();
    const iosMatch = ua.match(/OS\s+(\d+)_/i);
    return iosMatch ? `${model} (iOS ${iosMatch[1]})` : model;
  }

  if (/iPad/i.test(ua) || (/Macintosh/i.test(ua) && navigator.maxTouchPoints > 1)) {
    return "iPad";
  }

  if (/Android/i.test(ua)) {
    if (cachedHighEntropyModel) return cachedHighEntropyModel;
    const match = ua.match(/Android\s+[^;]+;\s*([^)]+)\)/i);
    if (match && match[1]) {
      const normalized = normalizeAndroidModel(match[1]);
      if (normalized !== "Android") return normalized;
    }
    return "Android";
  }

  const browser = /Edg\//i.test(ua)
    ? "Edge"
    : /Chrome\//i.test(ua)
      ? "Chrome"
      : /Firefox\//i.test(ua)
        ? "Firefox"
        : /Safari\//i.test(ua)
          ? "Safari"
          : "Web";

  if (/Windows/i.test(ua)) return `Windows PC (${browser})`;
  if (/Macintosh|Mac OS X/i.test(ua)) return `Mac (${browser})`;
  if (/Linux/i.test(ua)) return `Linux PC (${browser})`;

  return `Navegador (${browser})`;
}

export function getSavedCustomDeviceName(): string {
  if (typeof window === "undefined") return "";
  try {
    return (window.localStorage.getItem(DEVICE_NAME_STORAGE_KEY) || "").trim();
  } catch {
    return "";
  }
}

export function saveCustomDeviceName(name: string): void {
  if (typeof window === "undefined") return;
  try {
    const clean = name.trim().slice(0, 32);
    if (!clean) {
      window.localStorage.removeItem(DEVICE_NAME_STORAGE_KEY);
    } else {
      window.localStorage.setItem(DEVICE_NAME_STORAGE_KEY, clean);
    }
  } catch {
    // Ignore storage access errors
  }
}

export function getDeviceName(): string {
  const custom = getSavedCustomDeviceName();
  if (custom) return custom;
  return detectDeviceName();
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
      relayUrl: OFFICIAL_RELAY_URL,
    };
  } catch {
    return null;
  }
}

export function savePairingData(data: PairingData): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(
      PAIRING_STORAGE_KEY,
      JSON.stringify({ ...data, relayUrl: OFFICIAL_RELAY_URL })
    );
  } catch {
    // Ignore storage access errors
  }
}

export function clearPairingData(): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.removeItem(PAIRING_STORAGE_KEY);
    window.localStorage.removeItem(LAST_TV_STATE_KEY);
  } catch {
    // Ignore storage access errors
  }
}

export function saveLastTvState(state: Partial<TvState>): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(LAST_TV_STATE_KEY, JSON.stringify(state));
  } catch {
    // Ignore
  }
}

export function loadLastTvState(): Partial<TvState> | null {
  if (typeof window === "undefined") return null;
  try {
    const raw = window.localStorage.getItem(LAST_TV_STATE_KEY);
    if (!raw) return null;
    return JSON.parse(raw) as Partial<TvState>;
  } catch {
    return null;
  }
}
