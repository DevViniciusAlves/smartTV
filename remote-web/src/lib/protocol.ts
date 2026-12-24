export interface StreamApp {
  id: "youtube" | "netflix" | "prime" | "disney" | "max" | "kick";
  name: string;
  subtitle: string;
  url: string;
  useTvUserAgent: boolean;
  accentColor: string;
}

export const STREAMS: readonly StreamApp[] = [
  {
    id: "youtube",
    name: "YouTube",
    subtitle: "Modo TV",
    url: "https://www.youtube.com/tv",
    useTvUserAgent: true,
    accentColor: "#FF0000",
  },
  {
    id: "netflix",
    name: "Netflix",
    subtitle: "Séries e Filmes",
    url: "https://www.netflix.com/browse",
    useTvUserAgent: false,
    accentColor: "#E50914",
  },
  {
    id: "prime",
    name: "Prime Video",
    subtitle: "Amazon Originals",
    url: "https://www.primevideo.com",
    useTvUserAgent: false,
    accentColor: "#00A8E1",
  },
  {
    id: "disney",
    name: "Disney+",
    subtitle: "Disney, Pixar, Marvel",
    url: "https://www.disneyplus.com",
    useTvUserAgent: false,
    accentColor: "#113CCF",
  },
  {
    id: "max",
    name: "Max",
    subtitle: "HBO e Filmes",
    url: "https://play.max.com",
    useTvUserAgent: false,
    accentColor: "#002BE7",
  },
  {
    id: "kick",
    name: "Kick",
    subtitle: "Ao vivo",
    url: "https://kick.com",
    useTvUserAgent: false,
    accentColor: "#53FC18",
  },
] as const;

export type RemoteAction =
  | "UP"
  | "DOWN"
  | "LEFT"
  | "RIGHT"
  | "OK"
  | "BACK"
  | "HOME"
  | "MENU"
  | "PLAY_PAUSE"
  | "REWIND"
  | "FORWARD"
  | "VOL_UP"
  | "VOL_DOWN"
  | "MUTE"
  | "SET_VOLUME"
  | "SET_BRIGHTNESS"
  | "SET_MONITOR"
  | "OPEN_STREAM"
  | "TEXT_INPUT"
  | "KEY_BACKSPACE"
  | "KEY_ENTER"
  | "MOUSE_MOVE"
  | "MOUSE_CLICK"
  | "TOGGLE_INPUT_LOCK"
  | "TOGGLE_FULLSCREEN"
  | "MINIMIZE_WINDOW"
  | "SHUTDOWN_PC"
  | "CANCEL_SHUTDOWN"
  | "CHECK_UPDATES"
  | "LIST_AUDIO_OUTPUTS"
  | "SET_AUDIO_OUTPUT"
  | "SHOW_WINDOW"
  | "SKIP_INTRO"
  | "NEXT_EPISODE"
  | "PREV_EPISODE"
  | "OPEN_EPISODES"
  | "EXIT_APP"
  | "TOUCHPAD_ACTIVE";

/** A single Windows audio render endpoint, as reported by the desktop. */
export interface AudioOutput {
  id: string;
  name: string;
  isDefault: boolean;
}

/** One active display on the PC, for the brightness monitor picker. */
export interface MonitorInfo {
  index: number;
  name: string;
  isPrimary: boolean;
  /** That monitor's own brightness level (0–100). */
  brightness: number;
}

export interface TvState {
  volume: number;
  /** Selected monitor's brightness 0–100 as applied by the desktop. */
  brightness?: number;
  /** Active displays with per-monitor levels (brightness modal picker). */
  monitors?: MonitorInfo[];
  /** Index of the monitor the brightness slider edits. */
  selectedMonitorIndex?: number;
  muted: boolean;
  activeStream: string | null;
  currentView: string;
  inputLocked: boolean;
  tvName: string;
  appVersion: string;
  /** MAC address of the PC's network adapter (used for Wake-on-LAN). */
  macAddress?: string;
  /** Populated on demand via LIST_AUDIO_OUTPUTS. */
  audioOutputs?: AudioOutput[];
  /** Shutdown timer in minutes configured on the TV (1-60, default 15). */
  shutdownTimerMinutes?: number;
  /** True when a streaming player video is active (best-effort). */
  playerActive?: boolean;
}

export const DEFAULT_TV_STATE: TvState = {
  volume: 50,
  brightness: 100,
  selectedMonitorIndex: 0,
  muted: false,
  activeStream: null,
  currentView: "home",
  inputLocked: false,
  tvName: "SmartTV",
  appVersion: "1.0.0",
  shutdownTimerMinutes: 15,
};

export type ConnectionStatus =
  | "CONNECTED"
  | "CONNECTING"
  | "RECONNECTING"
  | "WAKING_SERVER"
  | "DISCONNECTED"
  | "TV_OFFLINE";

export type PhoneToRelayMessage =
  | {
      type: "JOIN_WITH_CODE";
      code: string;
      phoneId: string;
      deviceName: string;
    }
  | {
      type: "AUTH_RECONNECT";
      tvId: string;
      phoneId: string;
      pairToken: string;
      deviceName: string;
    }
  | {
      type: "REMOTE_CMD";
      tvId: string;
      phoneId: string;
      pairToken: string;
      action: RemoteAction;
      payload?: Record<string, unknown>;
    }
  | {
      type: "WAKE_PC";
      tvId: string;
      phoneId: string;
      pairToken: string;
      mac?: string;
    }
  | {
      type: "UNPAIR";
      tvId: string;
      phoneId: string;
    }
  | {
      /** App-level liveness probe; the relay answers with PONG. */
      type: "PING";
    };

export type RelayToPhoneMessage =
  | {
      type: "PAIR_APPROVED";
      tvId: string;
      pairToken: string;
      tvName: string;
      state?: Partial<TvState>;
    }
  | {
      type: "PAIR_REJECTED";
      reason?: string;
    }
  | {
      type: "CONNECTED";
      tvId: string;
      tvName?: string;
      state?: Partial<TvState>;
    }
  | {
      type: "AUTH_FAILED";
      reason?: string;
    }
  | {
      type: "TV_STATE";
      state: Partial<TvState>;
    }
  | {
      type: "TV_FEEDBACK";
      kind: string;
      message: string;
    }
  | {
      type: "TV_OFFLINE";
      reason?: string;
    }
  | {
      type: "ERROR";
      message: string;
    }
  | {
      /** Answer to the phone's PING probe. */
      type: "PONG";
    };
