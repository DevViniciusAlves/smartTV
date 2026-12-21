"use client";

import React, { useRef, useState, useCallback, useEffect } from "react";
import {
  ArrowLeft,
  Home,
  Menu,
  Play,
  Volume2,
  Volume1,
  VolumeX,
  Power,
  Maximize2,
  Minimize2,
  SkipForward,
  FastForward,
  X,
} from "lucide-react";
import { RemoteAction } from "@/lib/protocol";

interface MediaControlsProps {
  onAction: (action: RemoteAction) => void;
  muted: boolean;
  disabled?: boolean;
}

const REPEAT_DELAY_MS = 350;
const REPEAT_INTERVAL_MS = 110;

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
  disabled = false,
}: MediaControlsProps) {
  const [confirmExit, setConfirmExit] = useState(false);
  const delayRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const intervalRef = useRef<ReturnType<typeof setInterval> | null>(null);

  const stopRepeat = useCallback(() => {
    if (delayRef.current) {
      clearTimeout(delayRef.current);
      delayRef.current = null;
    }
    if (intervalRef.current) {
      clearInterval(intervalRef.current);
      intervalRef.current = null;
    }
  }, []);

  useEffect(() => {
    return () => stopRepeat();
  }, [stopRepeat]);

  const handleTap = (action: RemoteAction) => () => {
    if (disabled) return;
    vibrate(12);
    onAction(action);
  };

  const handleHold = (action: RemoteAction) => (
    e: React.PointerEvent<HTMLButtonElement>
  ) => {
    if (disabled) return;
    e.preventDefault();
    stopRepeat();
    vibrate(12);
    onAction(action);

    delayRef.current = setTimeout(() => {
      intervalRef.current = setInterval(() => {
        vibrate(8);
        onAction(action);
      }, REPEAT_INTERVAL_MS);
    }, REPEAT_DELAY_MS);
  };

  return (
    <div className="space-y-1.5 select-none">
      {/* Row 1: Voltar, Início, Menu */}
      <div className="grid grid-cols-3 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("BACK")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <ArrowLeft className="h-3.5 w-3.5" />
          <span>Voltar</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("HOME")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Home className="h-3.5 w-3.5" />
          <span>Início</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("MENU")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Menu className="h-3.5 w-3.5" />
          <span>Menu</span>
        </button>
      </div>

      {/* Row 2: Vol - (Vermelho), Play/Pause, Vol + (Verde) */}
      <div className="grid grid-cols-3 gap-1.5 items-center">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("VOL_DOWN")}
          className="flex h-14 items-center justify-center gap-1.5 rounded-xl bg-rose-950/70 border border-rose-500/50 text-base font-bold text-rose-300 shadow-tactile hover:bg-rose-900/75 active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Volume1 className="h-5 w-5" />
          <span>Vol −</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("PLAY_PAUSE")}
          className="flex h-14 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border text-sm font-semibold text-zinc-200 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Play className="h-4 w-4 fill-current" />
          <span>Play</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("VOL_UP")}
          className="flex h-14 items-center justify-center gap-1.5 rounded-xl bg-emerald-950/70 border border-emerald-500/50 text-base font-bold text-emerald-300 shadow-tactile hover:bg-emerald-900/75 active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Volume2 className="h-5 w-5" />
          <span>Vol +</span>
        </button>
      </div>

      {/* Row 2.5: Próximo Episódio & Pular Abertura */}
      <div className="grid grid-cols-2 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("NEXT_EPISODE")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-sky-950/60 border border-sky-500/40 text-xs font-medium text-sky-300 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <SkipForward className="h-4 w-4" />
          <span>Próx. Episódio</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("OPEN_EPISODES")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-sky-950/60 border border-sky-500/40 text-xs font-medium text-sky-300 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <X className="h-4 w-4" />
          <span>Episódios</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("SKIP_INTRO")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-sky-950/60 border border-sky-500/40 text-xs font-medium text-sky-300 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <FastForward className="h-4 w-4" />
          <span>Pular Abertura</span>
        </button>
      </div>

      {/* Row 3: Tela Cheia & Minimizar */}
      <div className="grid grid-cols-2 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("TOGGLE_FULLSCREEN")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Maximize2 className="h-3.5 w-3.5" />
          <span>Tela Cheia</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("MINIMIZE_WINDOW")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          <Minimize2 className="h-3.5 w-3.5" />
          <span>Minimizar</span>
        </button>
      </div>

      {/* Row 4: Mute & Power/Sair */}
      <div className="grid grid-cols-2 gap-1.5">
        <button
          type="button"
          disabled={disabled}
          onClick={handleTap("MUTE")}
          className={`flex h-9 items-center justify-center gap-1.5 rounded-xl border text-xs font-medium shadow-tactile active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition ${
            muted
              ? "bg-rose-500/20 border-rose-500/40 text-rose-200"
              : "bg-remote-elevated border-remote-border text-zinc-200"
          }`}
        >
          <VolumeX className="h-3.5 w-3.5" />
          <span>{muted ? "Sem Som" : "Mudo"}</span>
        </button>
        <button
          type="button"
          disabled={disabled}
          onClick={() => {
            vibrate(15);
            setConfirmExit(true);
          }}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-rose-950/40 border border-rose-500/30 text-xs font-medium text-rose-300 shadow-tactile hover:bg-rose-950/60 active:scale-95 disabled:opacity-40 transition"
        >
          <Power className="h-3.5 w-3.5" />
          <span>Sair / Power</span>
        </button>
      </div>

      {/* Confirmation modal for EXIT_APP */}
      {confirmExit && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setConfirmExit(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <h3 className="text-base font-semibold text-white">
              Fechar SmartTV no PC?
            </h3>
            <p className="mt-1.5 text-xs text-zinc-400">
              Isso encerrará o aplicativo da TV e devolverá o controle normal ao
              computador.
            </p>
            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={() => setConfirmExit(false)}
                className="rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 active:scale-95 transition"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  vibrate(20);
                  onAction("EXIT_APP");
                  setConfirmExit(false);
                }}
                className="rounded-xl bg-rose-600 py-2.5 text-xs font-semibold text-white hover:bg-rose-500 active:scale-95 transition"
              >
                Fechar TV
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
