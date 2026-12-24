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

  const dirBtnClass =
    "flex h-16 w-24 min-[390px]:h-[4.25rem] min-[390px]:w-28 items-center justify-center rounded-2xl bg-gradient-to-b from-[#232632] to-[#171922] border border-white/10 text-zinc-100 shadow-[0_6px_16px_rgba(0,0,0,0.55),inset_0_1px_0_rgba(255,255,255,0.12)] hover:border-white/20 active:scale-95 active:bg-blue-500/20 active:border-blue-400/50 disabled:opacity-40 transition";

  return (
    <div className="flex flex-1 min-h-0 items-center justify-center select-none">
      {/* Colunas sized to content (not equal thirds) so the OK column is only
          as wide as the OK button — that frees up room to push the arrow
          buttons further apart (bigger gaps = fewer missed taps) without
          overflowing narrow phones. */}
      <div className="grid grid-cols-[repeat(3,auto)] place-items-center gap-x-3 gap-y-4 min-[360px]:gap-x-5 min-[360px]:gap-y-5 min-[390px]:gap-y-6 min-[430px]:gap-x-7 min-[430px]:gap-y-7">
        {/* Top-left spacer */}
        <div />

        {/* UP */}
        <button
          type="button"
          aria-label="Cima"
          disabled={disabled}
          onClick={trigger("UP")}
          className={dirBtnClass}
        >
          <ChevronUp className="h-8 w-8" strokeWidth={2.75} />
        </button>

        {/* Top-right spacer */}
        <div />

        {/* LEFT */}
        <button
          type="button"
          aria-label="Esquerda"
          disabled={disabled}
          onClick={trigger("LEFT")}
          className={dirBtnClass}
        >
          <ChevronLeft className="h-8 w-8" strokeWidth={2.75} />
        </button>

        {/* CENTER OK */}
        <button
          type="button"
          aria-label="OK"
          disabled={disabled}
          onClick={trigger("OK", 16)}
          className="flex h-14 w-20 min-[390px]:h-16 min-[390px]:w-24 items-center justify-center rounded-2xl bg-gradient-to-b from-blue-500 to-blue-600 border border-blue-400/50 text-base font-extrabold tracking-wider text-white shadow-[0_8px_20px_rgba(37,99,235,0.45),inset_0_1px_0_rgba(255,255,255,0.3)] hover:from-blue-400 hover:to-blue-500 active:scale-95 disabled:opacity-40 transition"
        >
          OK
        </button>

        {/* RIGHT */}
        <button
          type="button"
          aria-label="Direita"
          disabled={disabled}
          onClick={trigger("RIGHT")}
          className={dirBtnClass}
        >
          <ChevronRight className="h-8 w-8" strokeWidth={2.75} />
        </button>

        {/* Bottom-left spacer */}
        <div />

        {/* DOWN */}
        <button
          type="button"
          aria-label="Baixo"
          disabled={disabled}
          onClick={trigger("DOWN")}
          className={dirBtnClass}
        >
          <ChevronDown className="h-8 w-8" strokeWidth={2.75} />
        </button>

        {/* Bottom-right spacer */}
        <div />
      </div>
    </div>
  );
}
