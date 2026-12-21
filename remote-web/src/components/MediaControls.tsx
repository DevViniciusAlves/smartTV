"use client";

import React from "react";
import {
  Play,
  Volume2,
  Volume1,
  VolumeX,
  Maximize2,
  Minimize2,
  SkipForward,
  FastForward,
  ListVideo,
} from "lucide-react";
import { RemoteAction } from "@/lib/protocol";

interface MediaControlsProps {
  onAction: (action: RemoteAction) => void;
  muted: boolean;
  playerActive?: boolean;
  disabled?: boolean;
  /** Abre o modal de episódios do celular (envia OPEN_EPISODES na TV e exibe o modal). */
  onOpenEpisodes?: () => void;
}

function vibrate(ms = 12): void {
  if (typeof navigator !== "undefined" && typeof navigator.vibrate === "function") {
    try {
      navigator.vibrate(ms);
    } catch {
      // Ignore
    }
  }
}

export function MediaControls({
  onAction,
  muted,
  playerActive = false,
  disabled = false,
  onOpenEpisodes,
}: MediaControlsProps) {
  const handleTap = (action: RemoteAction) => () => {
    if (disabled) return;
    vibrate(12);
    onAction(action);
  };

  const episodesDisabled = disabled || !playerActive;

  return (
    <div className="space-y-1.5 select-none">
      {/* Row 1: Main Volume & Play/Pause */}
      <div className="grid grid-cols-3 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("VOL_DOWN")}
          className="flex h-14 items-center justify-center gap-1.5 rounded-xl bg-rose-950/60 border border-rose-500/40 text-base font-bold text-rose-300 shadow-tactile hover:bg-rose-950/80 active:scale-95 disabled:opacity-40 transition"
        >
          <Volume1 className="h-5 w-5" />
          <span>Vol −</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("PLAY_PAUSE")}
          className="flex h-14 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-white/15 text-base font-semibold text-white shadow-tactile active:scale-95 disabled:opacity-40 transition"
        >
          <Play className="h-5 w-5 fill-current" />
          <span>Play</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("VOL_UP")}
          className="flex h-14 items-center justify-center gap-1.5 rounded-xl bg-emerald-950/60 border border-emerald-500/40 text-base font-bold text-emerald-300 shadow-tactile hover:bg-emerald-950/80 active:scale-95 disabled:opacity-40 transition"
        >
          <Volume2 className="h-5 w-5" />
          <span>Vol +</span>
        </button>
      </div>

      {/* Row 3: Player Actions — all 3 aligned in a single row */}
      <div className="grid grid-cols-3 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("NEXT_EPISODE")}
          className="flex h-9 items-center justify-center gap-1 rounded-xl bg-sky-950/50 border border-sky-500/35 px-1.5 text-[11px] font-medium text-sky-300 shadow-tactile active:scale-95 disabled:opacity-35 transition"
        >
          <SkipForward className="h-3.5 w-3.5 shrink-0" />
          <span className="truncate">Próx. Ep.</span>
        </button>
        <button
          type="button"
          disabled={episodesDisabled}
          title={
            playerActive
              ? "Abrir lista de episódios"
              : "Disponível quando um vídeo estiver reproduzindo"
          }
          onClick={() => {
            if (episodesDisabled) return;
            vibrate(14);
            onOpenEpisodes?.();
          }}
          className={`flex h-9 items-center justify-center gap-1 rounded-xl border px-1.5 text-[11px] font-medium shadow-tactile active:scale-95 transition ${
            playerActive && !disabled
              ? "bg-sky-500/20 border-sky-400/60 text-sky-200"
              : "bg-remote-surface/60 border-remote-border text-zinc-500 opacity-45 cursor-not-allowed"
          }`}
        >
          <ListVideo className="h-3.5 w-3.5 shrink-0" />
          <span className="truncate">Episódios</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("SKIP_INTRO")}
          className="flex h-9 items-center justify-center gap-1 rounded-xl bg-sky-950/50 border border-sky-500/35 px-1.5 text-[11px] font-medium text-sky-300 shadow-tactile active:scale-95 disabled:opacity-35 transition"
        >
          <FastForward className="h-3.5 w-3.5 shrink-0" />
          <span className="truncate">Pular Intro</span>
        </button>
      </div>

      {/* Row 3: Compact secondary utilities (Tela Cheia | Minimizar | Mudo) */}
      <div className="grid grid-cols-3 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("TOGGLE_FULLSCREEN")}
          className="flex h-8 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border px-1.5 text-[11px] font-medium text-zinc-300 active:scale-95 disabled:opacity-40 transition"
        >
          <Maximize2 className="h-3.5 w-3.5 shrink-0 text-zinc-400" />
          <span className="truncate">Tela Cheia</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("MINIMIZE_WINDOW")}
          className="flex h-8 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border px-1.5 text-[11px] font-medium text-zinc-300 active:scale-95 disabled:opacity-40 transition"
        >
          <Minimize2 className="h-3.5 w-3.5 shrink-0 text-zinc-400" />
          <span className="truncate">Minimizar</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("MUTE")}
          className={`flex h-8 items-center justify-center gap-1.5 rounded-xl border px-1.5 text-[11px] font-medium active:scale-95 disabled:opacity-40 transition ${
            muted
              ? "bg-rose-500/20 border-rose-500/40 text-rose-200"
              : "bg-remote-surface border-remote-border text-zinc-300"
          }`}
        >
          <VolumeX className="h-3.5 w-3.5 shrink-0" />
          <span className="truncate">{muted ? "Sem Som" : "Mudo"}</span>
        </button>
      </div>
    </div>
  );
}
