"use client";

import React from "react";
import { ChevronUp, ChevronDown, ChevronLeft, ChevronRight } from "lucide-react";
import { RemoteAction } from "@/lib/protocol";

interface DPadProps {
  onAction: (action: RemoteAction) => void;
  disabled?: boolean;
}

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
  const trigger = (action: RemoteAction, ms = 12) => () => {
    if (disabled) return;
    vibrate(ms);
    onAction(action);
  };

  return (
    <div className="flex flex-1 min-h-0 items-center justify-center select-none">
      <div className="relative h-44 w-44 min-[390px]:h-48 min-[390px]:w-48 rounded-full bg-gradient-to-b from-[#252631] via-[#1a1b23] to-[#121319] p-1.5 shadow-[0_14px_34px_rgba(0,0,0,0.75),inset_0_1px_1px_rgba(255,255,255,0.12)] border border-white/10">
        {/* Subtle inner ring */}
        <div className="pointer-events-none absolute inset-3 rounded-full border border-white/[0.04]" />

        {/* UP */}
        <button
          type="button"
          aria-label="Cima"
          disabled={disabled}
          onClick={trigger("UP")}
          className="absolute top-1 left-1/2 -translate-x-1/2 flex h-14 w-20 items-start justify-center pt-2 rounded-t-full text-zinc-200 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronUp className="h-6 w-6" strokeWidth={2.75} />
        </button>

        {/* DOWN */}
        <button
          type="button"
          aria-label="Baixo"
          disabled={disabled}
          onClick={trigger("DOWN")}
          className="absolute bottom-1 left-1/2 -translate-x-1/2 flex h-14 w-20 items-end justify-center pb-2 rounded-b-full text-zinc-200 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronDown className="h-6 w-6" strokeWidth={2.75} />
        </button>

        {/* LEFT */}
        <button
          type="button"
          aria-label="Esquerda"
          disabled={disabled}
          onClick={trigger("LEFT")}
          className="absolute left-1 top-1/2 -translate-y-1/2 flex h-20 w-14 items-center justify-start pl-2 rounded-l-full text-zinc-200 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronLeft className="h-6 w-6" strokeWidth={2.75} />
        </button>

        {/* RIGHT */}
        <button
          type="button"
          aria-label="Direita"
          disabled={disabled}
          onClick={trigger("RIGHT")}
          className="absolute right-1 top-1/2 -translate-y-1/2 flex h-20 w-14 items-center justify-end pr-2 rounded-r-full text-zinc-200 hover:text-white active:bg-white/10 active:scale-95 disabled:opacity-40 transition"
        >
          <ChevronRight className="h-6 w-6" strokeWidth={2.75} />
        </button>

        {/* CENTER OK */}
        <button
          type="button"
          aria-label="OK"
          disabled={disabled}
          onClick={trigger("OK", 16)}
          className="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 flex h-[4.5rem] w-[4.5rem] min-[390px]:h-[4.85rem] min-[390px]:w-[4.85rem] items-center justify-center rounded-full bg-gradient-to-b from-[#333544] to-[#1e202a] border border-white/15 text-sm font-bold tracking-wider text-white shadow-[0_6px_16px_rgba(0,0,0,0.65),inset_0_1px_1px_rgba(255,255,255,0.2)] active:scale-95 disabled:opacity-40 transition"
        >
          OK
        </button>
      </div>
    </div>
  );
}
