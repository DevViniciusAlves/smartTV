"use client";

import React from "react";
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

export function StreamShortcuts({
  activeStream,
  onOpenStream,
  disabled = false,
}: StreamShortcutsProps) {
  return (
    <section aria-label="Atalhos de Streaming" className="select-none">
      <div className="mb-2 flex items-center justify-between px-1">
        <span className="text-[11px] font-semibold uppercase tracking-wider text-zinc-500">
          Streamings
        </span>
        {activeStream && (
          <span className="text-[11px] font-medium text-emerald-400">
            Ativo:{" "}
            {STREAMS.find((s) => s.id === activeStream)?.name || activeStream}
          </span>
        )}
      </div>

      <div className="grid grid-cols-2 gap-2">
        {STREAMS.map((stream, index) => {
          const isActive = activeStream === stream.id;
          const isFullWidth = index === 0; // YouTube (Modo TV) destaque no topo

          return (
            <button
              key={stream.id}
              type="button"
              disabled={disabled}
              onPointerDown={(e) => {
                if (disabled) return;
                e.preventDefault();
                vibrate(14);
                onOpenStream(stream);
              }}
              style={{
                borderColor: isActive ? stream.accentColor : undefined,
                boxShadow: isActive
                  ? `0 0 18px ${stream.accentColor}40, inset 0 1px 0 rgba(255,255,255,0.12)`
                  : undefined,
              }}
              className={`group relative flex items-center justify-between overflow-hidden rounded-2xl border px-3.5 py-2.5 text-left transition active:scale-[0.97] disabled:opacity-40 ${
                isFullWidth ? "col-span-2" : ""
              } ${
                isActive
                  ? "bg-remote-elevated text-white"
                  : "bg-remote-surface border-remote-border text-zinc-200 hover:border-zinc-700 shadow-tactile"
              }`}
            >
              <div className="flex items-center gap-2.5 min-w-0">
                <span
                  className="h-3 w-3 shrink-0 rounded-full shadow-sm"
                  style={{ backgroundColor: stream.accentColor }}
                />
                <div className="min-w-0">
                  <div className="truncate text-sm font-semibold leading-tight">
                    {stream.name}
                  </div>
                  <div className="truncate text-[10px] text-zinc-400">
                    {stream.subtitle}
                  </div>
                </div>
              </div>

              {isActive && (
                <span
                  className="ml-2 shrink-0 rounded-full px-2 py-0.5 text-[9px] font-bold uppercase tracking-wider text-white"
                  style={{ backgroundColor: stream.accentColor }}
                >
                  Ativo
                </span>
              )}
            </button>
          );
        })}
      </div>
    </section>
  );
}
