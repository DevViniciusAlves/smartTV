"use client";

import React, { useState } from "react";
import { STREAMS, StreamApp } from "@/lib/protocol";

interface StreamShortcutsProps {
  activeStream: string | null;
  onOpenStream: (stream: StreamApp) => void;
  disabled?: boolean;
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

function StreamBrandLogo({ id }: { id: StreamApp["id"] }) {
  switch (id) {
    case "youtube":
      return (
        <div className="flex flex-col items-center justify-center">
          <svg viewBox="0 0 28 20" className="h-3.5 w-5">
            <rect width="28" height="20" rx="5" fill="#FF0000" />
            <polygon points="11,6 19,10 11,14" fill="#FFFFFF" />
          </svg>
          <span className="mt-0.5 text-[8px] font-bold tracking-tight text-zinc-900">
            YouTube
          </span>
        </div>
      );
    case "netflix":
      return (
        <span className="text-[10px] font-black tracking-tighter text-[#E50914]">
          NETFLIX
        </span>
      );
    case "prime":
      return (
        <div className="flex flex-col items-center justify-center leading-none">
          <span className="text-[9px] font-extrabold text-white">prime</span>
          <svg viewBox="0 0 40 10" className="mt-0.5 h-1.5 w-7">
            <path
              d="M 4 2 Q 20 10 36 2"
              fill="none"
              stroke="#FFFFFF"
              strokeWidth="2.5"
              strokeLinecap="round"
            />
          </svg>
        </div>
      );
    case "disney":
      return (
        <div className="flex flex-col items-center justify-center leading-none">
          <svg viewBox="0 0 44 10" className="h-1.5 w-8">
            <path
              d="M 4 8 Q 22 -2 40 6"
              fill="none"
              stroke="#7DD3FC"
              strokeWidth="2"
              strokeLinecap="round"
            />
          </svg>
          <span className="text-[10px] font-bold text-white">Disney+</span>
        </div>
      );
    case "kick":
      return (
        <svg viewBox="0 0 24 24" className="h-4 w-4" fill="#000000" aria-label="Kick">
          <path d="M1.333 0h8v5.333H12V2.667h2.667V0h8v8H20v2.667h-2.667v2.666H20V16h2.667v8h-8v-2.667H12v-2.666H9.333V24h-8Z" />
        </svg>
      );
    case "max":
    default:
      return (
        <span className="text-[13px] font-black tracking-tight text-white">
          max
        </span>
      );
  }
}

function getTileBg(id: StreamApp["id"]): string {
  switch (id) {
    case "youtube":
    case "netflix":
      return "bg-white";
    case "prime":
      return "bg-[#00A8E1]";
    case "disney":
      return "bg-gradient-to-br from-[#0A1D56] to-[#113CCF]";
    case "kick":
      return "bg-[#53FC18]";
    case "max":
    default:
      return "bg-gradient-to-br from-[#00114D] to-[#002BE7]";
  }
}

export function StreamShortcuts({
  activeStream,
  onOpenStream,
  disabled = false,
}: StreamShortcutsProps) {
  const [pendingStream, setPendingStream] = useState<StreamApp | null>(null);

  return (
    <section
      aria-label="Atalhos de Streaming"
      className="select-none rounded-2xl bg-remote-surface/80 border border-remote-border p-2"
    >
      <div className="mb-1.5 flex items-center justify-between px-0.5">
        <span className="text-[10px] font-semibold uppercase tracking-wider text-zinc-500">
          Streamings
        </span>
        {activeStream && (
          <span className="text-[10px] font-semibold text-emerald-400">
            Ativo:{" "}
            {STREAMS.find((s) => s.id === activeStream)?.name || activeStream}
          </span>
        )}
      </div>

      <div className="grid grid-cols-6 gap-1.5">
        {STREAMS.map((stream) => {
          const isActive = activeStream === stream.id;

          return (
            <button
              key={stream.id}
              type="button"
              disabled={disabled}
              aria-label={stream.name}
              onClick={() => {
                if (disabled) return;
                vibrate(14);
                setPendingStream(stream);
              }}
              style={{
                boxShadow: isActive
                  ? `0 0 0 2px #FFFFFF, 0 0 12px ${stream.accentColor}90`
                  : undefined,
              }}
              className={`relative flex h-11 items-center justify-center overflow-hidden rounded-xl border border-white/15 px-0.5 transition active:scale-95 disabled:opacity-40 ${getTileBg(
                stream.id
              )}`}
            >
              <StreamBrandLogo id={stream.id} />
            </button>
          );
        })}
      </div>

      {pendingStream && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setPendingStream(null)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <h3 className="text-base font-semibold text-white">
              {activeStream
                ? `Trocar para ${pendingStream.name}?`
                : `Abrir ${pendingStream.name}?`}
            </h3>
            <p className="mt-1.5 text-xs leading-relaxed text-zinc-400">
              Tem certeza que deseja{" "}
              {activeStream ? "sair do streaming atual e abrir" : "abrir"}{" "}
              <strong className="text-zinc-200">{pendingStream.name}</strong> na
              TV?
            </p>
            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={() => setPendingStream(null)}
                className="rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 active:scale-95 transition"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  vibrate(18);
                  onOpenStream(pendingStream);
                  setPendingStream(null);
                }}
                style={{ backgroundColor: pendingStream.accentColor }}
                className="rounded-xl py-2.5 text-xs font-semibold text-white active:scale-95 transition"
              >
                Confirmar
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
