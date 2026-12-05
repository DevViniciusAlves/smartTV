"use client";

import React, { useRef, useCallback, useEffect } from "react";
import { ChevronUp, ChevronDown, ChevronLeft, ChevronRight } from "lucide-react";
import { RemoteAction } from "@/lib/protocol";

interface DPadProps {
  onAction: (action: RemoteAction) => void;
  disabled?: boolean;
}

const REPEAT_DELAY_MS = 350;
const REPEAT_INTERVAL_MS = 110;

function vibrate(ms = 12): void {
  if (typeof navigator !== "undefined" && typeof navigator.vibrate === "function") {
    try {
      navigator.vibrate(ms);
    } catch {
      // Ignore vibration errors
    }
  }
}

export function DPad({ onAction, disabled = false }: DPadProps) {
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

  const startRepeat = useCallback(
    (action: RemoteAction, repeatable: boolean) =>
      (e: React.PointerEvent<HTMLButtonElement>) => {
        if (disabled) return;
        e.preventDefault();
        stopRepeat();
        vibrate(action === "OK" ? 18 : 12);
        onAction(action);

        if (repeatable) {
          delayRef.current = setTimeout(() => {
            intervalRef.current = setInterval(() => {
              vibrate(8);
              onAction(action);
            }, REPEAT_INTERVAL_MS);
          }, REPEAT_DELAY_MS);
        }
      },
    [disabled, onAction, stopRepeat]
  );

  return (
    <div className="flex items-center justify-center py-1 select-none">
      <div className="relative h-56 w-56 rounded-full bg-gradient-to-b from-[#23232b] to-[#15151a] p-2 shadow-[0_14px_34px_rgba(0,0,0,0.75),inset_0_1px_1px_rgba(255,255,255,0.1)] border border-remote-border">
        {/* UP */}
        <button
          type="button"
          aria-label="Cima"
          disabled={disabled}
          onPointerDown={startRepeat("UP", true)}
          onPointerUp={stopRepeat}
          onPointerLeave={stopRepeat}
          onPointerCancel={stopRepeat}
          className="absolute top-2 left-1/2 -translate-x-1/2 flex h-16 w-24 items-start justify-center pt-2.5 rounded-t-full text-zinc-300 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronUp className="h-7 w-7" strokeWidth={2.5} />
        </button>

        {/* DOWN */}
        <button
          type="button"
          aria-label="Baixo"
          disabled={disabled}
          onPointerDown={startRepeat("DOWN", true)}
          onPointerUp={stopRepeat}
          onPointerLeave={stopRepeat}
          onPointerCancel={stopRepeat}
          className="absolute bottom-2 left-1/2 -translate-x-1/2 flex h-16 w-24 items-end justify-center pb-2.5 rounded-b-full text-zinc-300 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronDown className="h-7 w-7" strokeWidth={2.5} />
        </button>

        {/* LEFT */}
        <button
          type="button"
          aria-label="Esquerda"
          disabled={disabled}
          onPointerDown={startRepeat("LEFT", true)}
          onPointerUp={stopRepeat}
          onPointerLeave={stopRepeat}
          onPointerCancel={stopRepeat}
          className="absolute left-2 top-1/2 -translate-y-1/2 flex h-24 w-16 items-center justify-start pl-2.5 rounded-l-full text-zinc-300 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronLeft className="h-7 w-7" strokeWidth={2.5} />
        </button>

        {/* RIGHT */}
        <button
          type="button"
          aria-label="Direita"
          disabled={disabled}
          onPointerDown={startRepeat("RIGHT", true)}
          onPointerUp={stopRepeat}
          onPointerLeave={stopRepeat}
          onPointerCancel={stopRepeat}
          className="absolute right-2 top-1/2 -translate-y-1/2 flex h-24 w-16 items-center justify-end pr-2.5 rounded-r-full text-zinc-300 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronRight className="h-7 w-7" strokeWidth={2.5} />
        </button>

        {/* CENTER OK */}
        <button
          type="button"
          aria-label="OK"
          disabled={disabled}
          onPointerDown={startRepeat("OK", false)}
          className="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 flex h-20 w-20 items-center justify-center rounded-full bg-gradient-to-b from-[#2f2f39] to-[#1d1d24] border border-zinc-600/50 text-base font-bold tracking-wider text-white shadow-[0_6px_16px_rgba(0,0,0,0.6),inset_0_1px_1px_rgba(255,255,255,0.18)] active:scale-95 active:shadow-tactile-pressed disabled:opacity-40 transition"
        >
          OK
        </button>
      </div>
    </div>
  );
}
