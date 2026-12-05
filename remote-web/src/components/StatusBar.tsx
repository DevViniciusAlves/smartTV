"use client";

import React from "react";
import {
  Volume2,
  VolumeX,
  Unlink,
  Settings,
  Tv,
  Lock,
} from "lucide-react";
import { ConnectionStatus } from "@/lib/protocol";

interface StatusBarProps {
  status: ConnectionStatus;
  tvName: string;
  volume: number;
  muted: boolean;
  inputLocked: boolean;
  onUnpair: () => void;
  onOpenSettings: () => void;
}

function getStatusMeta(status: ConnectionStatus): {
  label: string;
  dotClass: string;
  badgeClass: string;
} {
  switch (status) {
    case "CONNECTED":
      return {
        label: "CONECTADO",
        dotClass: "bg-emerald-400 shadow-[0_0_8px_rgba(52,211,153,0.85)]",
        badgeClass:
          "bg-emerald-500/15 text-emerald-300 border-emerald-500/30",
      };
    case "CONNECTING":
      return {
        label: "CONECTANDO",
        dotClass: "bg-amber-400 animate-pulse",
        badgeClass: "bg-amber-500/15 text-amber-300 border-amber-500/30",
      };
    case "RECONNECTING":
      return {
        label: "CONECTANDO",
        dotClass: "bg-amber-400 animate-pulse",
        badgeClass: "bg-amber-500/15 text-amber-300 border-amber-500/30",
      };
    case "WAKING_SERVER":
      return {
        label: "ACORDANDO",
        dotClass: "bg-amber-400 animate-pulse",
        badgeClass: "bg-amber-500/15 text-amber-300 border-amber-500/30",
      };
    case "TV_OFFLINE":
      return {
        label: "TV OFFLINE",
        dotClass: "bg-rose-500",
        badgeClass: "bg-rose-500/15 text-rose-300 border-rose-500/30",
      };
    case "DISCONNECTED":
    default:
      return {
        label: "NÃO CONECTADO",
        dotClass: "bg-rose-500",
        badgeClass: "bg-rose-500/15 text-rose-300 border-rose-500/30",
      };
  }
}

export function StatusBar({
  status,
  tvName,
  volume,
  muted,
  inputLocked,
  onUnpair,
  onOpenSettings,
}: StatusBarProps) {
  const meta = getStatusMeta(status);

  return (
    <header className="w-full rounded-2xl bg-remote-surface border border-remote-border px-3.5 py-2.5 shadow-tactile">
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2.5 min-w-0">
          <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-xl bg-remote-elevated border border-remote-border text-zinc-200">
            <Tv className="h-4 w-4" />
          </div>
          <div className="min-w-0">
            <div className="flex items-center gap-1.5">
              <h1 className="truncate text-sm font-semibold text-zinc-100 leading-tight">
                {tvName || "SmartTV"}
              </h1>
              {inputLocked && (
                <span
                  title="Teclado e Mouse do PC travados"
                  className="inline-flex items-center gap-0.5 rounded-md bg-amber-500/15 px-1.5 py-0.5 text-[10px] font-medium text-amber-300 border border-amber-500/25"
                >
                  <Lock className="h-2.5 w-2.5" />
                  PC
                </span>
              )}
            </div>
            <div className="mt-1 flex items-center gap-2">
              <span
                className={`inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[10px] font-bold tracking-wider ${meta.badgeClass}`}
              >
                <span className={`h-1.5 w-1.5 rounded-full ${meta.dotClass}`} />
                {meta.label}
              </span>
              <span className="inline-flex items-center gap-1 text-xs font-medium text-zinc-400">
                {muted ? (
                  <VolumeX className="h-3.5 w-3.5 text-rose-400" />
                ) : (
                  <Volume2 className="h-3.5 w-3.5 text-zinc-400" />
                )}
                <span>{muted ? "Mudo" : `${Math.round(volume)}%`}</span>
              </span>
            </div>
          </div>
        </div>

        <div className="flex items-center gap-1.5 shrink-0">
          <button
            type="button"
            onClick={onOpenSettings}
            aria-label="Configurações do servidor"
            className="flex h-9 w-9 items-center justify-center rounded-xl bg-remote-elevated border border-remote-border text-zinc-400 hover:text-zinc-100 active:scale-95 transition"
          >
            <Settings className="h-4 w-4" />
          </button>
          <button
            type="button"
            onClick={onUnpair}
            aria-label="Desparear ou trocar TV"
            title="Desparear / Trocar TV"
            className="flex h-9 items-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border px-2.5 text-xs font-medium text-zinc-300 hover:text-rose-300 hover:border-rose-500/30 active:scale-95 transition"
          >
            <Unlink className="h-3.5 w-3.5" />
            <span className="hidden xs:inline">Trocar</span>
          </button>
        </div>
      </div>
    </header>
  );
}
