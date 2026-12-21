"use client";

import React, { useEffect, useRef, useState } from "react";
import {
  Volume2,
  VolumeX,
  Unlink,
  Settings,
  Tv,
  Lock,
  Power,
  Clock,
  XCircle,
  Speaker,
  Loader2,
  Monitor,
} from "lucide-react";
import { AudioOutput, ConnectionStatus } from "@/lib/protocol";

interface StatusBarProps {
  status: ConnectionStatus;
  tvName: string;
  volume: number;
  muted: boolean;
  inputLocked: boolean;
  audioOutputs?: AudioOutput[];
  shutdownTimerMinutes?: number;
  onUnpair: () => void;
  onOpenSettings: () => void;
  onShutdownPc?: (seconds: number, label: string) => void;
  onCancelShutdown?: () => void;
  onWakePc?: () => void;
  onOpenWindow?: () => void;
  onExitApp?: () => void;
  onRequestAudioOutputs?: () => void;
  onSetAudioOutput?: (deviceId: string) => void;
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
  audioOutputs,
  shutdownTimerMinutes,
  onUnpair,
  onOpenSettings,
  onShutdownPc,
  onCancelShutdown,
  onWakePc,
  onRequestAudioOutputs,
  onSetAudioOutput,
  onOpenWindow,
  onExitApp,
}: StatusBarProps) {
  const meta = getStatusMeta(status);
  const [shutdownModalOpen, setShutdownModalOpen] = useState(false);
  const [disconnectModalOpen, setDisconnectModalOpen] = useState(false);
  const [exitAppModalOpen, setExitAppModalOpen] = useState(false);
  const [openWindowModalOpen, setOpenWindowModalOpen] = useState(false);
  const [audioModalOpen, setAudioModalOpen] = useState(false);
  const [audioLoading, setAudioLoading] = useState(false);
  const [audioTimedOut, setAudioTimedOut] = useState(false);
  const [confirmNow, setConfirmNow] = useState(false);

  // Snapshot of audioOutputs as it was when the modal opened, so a fresh
  // response is detected by reference change rather than by mere presence —
  // a list left over from a previous open must not count as an answer.
  const audioRequestRef = useRef<AudioOutput[] | undefined>(undefined);

  useEffect(() => {
    if (!audioLoading) return;
    const timer = setTimeout(() => {
      setAudioLoading(false);
      setAudioTimedOut(true);
    }, 5000);
    return () => clearTimeout(timer);
  }, [audioLoading]);

  useEffect(() => {
    if (audioOutputs !== audioRequestRef.current) {
      audioRequestRef.current = audioOutputs;
      if (audioLoading) setAudioLoading(false);
      setAudioTimedOut(false);
    }
  }, [audioOutputs, audioLoading]);

  const requestAudioOutputs = () => {
    audioRequestRef.current = audioOutputs;
    setAudioTimedOut(false);
    setAudioLoading(true);
    onRequestAudioOutputs?.();
  };

  const scheduleOptions = (() => {
    const baseOptions = [
      { label: "30 minutos", seconds: 1800, cmd: "shutdown -s -t 1800" },
      { label: "1 hora", seconds: 3600, cmd: "shutdown -s -t 3600" },
      { label: "2 horas", seconds: 7200, cmd: "shutdown -s -t 7200" },
      { label: "4 horas", seconds: 14400, cmd: "shutdown -s -t 14400" },
    ];

    // If a custom shutdown timer is configured on the TV, insert it as the first option
    if (shutdownTimerMinutes && shutdownTimerMinutes > 0 && shutdownTimerMinutes <= 60) {
      const customOption = { label: `${shutdownTimerMinutes} min`, seconds: shutdownTimerMinutes * 60, cmd: `shutdown -s -t ${shutdownTimerMinutes * 60}` };
      return [customOption, ...baseOptions];
    }

    return baseOptions;
  })();

  return (
    <header className="w-full shrink-0 rounded-2xl bg-remote-surface border border-remote-border px-3 py-2 shadow-tactile space-y-1.5">
      {/* Row 1: TV name + Status Pill + Settings/Unpair */}
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2 min-w-0">
          <div className="flex h-7 w-7 shrink-0 items-center justify-center rounded-lg bg-remote-elevated border border-remote-border text-zinc-200">
            <Tv className="h-3.5 w-3.5" />
          </div>
          <div className="flex items-center gap-1.5 min-w-0">
            <h1 className="truncate text-sm font-semibold text-zinc-100 leading-tight">
              {tvName || "SmartTV"}
            </h1>
            <span
              className={`inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-full border px-2 py-0.5 text-[10px] font-bold tracking-wider ${meta.badgeClass}`}
            >
              <span className={`h-1.5 w-1.5 rounded-full ${meta.dotClass}`} />
              {meta.label}
            </span>
          </div>
        </div>

        <div className="flex items-center gap-1.5 shrink-0">
          <button
            type="button"
            onClick={onOpenSettings}
            aria-label="Configurações do servidor"
            title="Servidor oficial (bloqueado)"
            className="flex h-7 w-7 items-center justify-center rounded-lg bg-remote-elevated border border-remote-border text-zinc-400 hover:text-zinc-100 active:scale-95 transition"
          >
            <Settings className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            onClick={() => setDisconnectModalOpen(true)}
            aria-label="Desparear ou trocar TV"
            title="Desparear / Trocar TV"
            className="flex h-7 w-7 items-center justify-center rounded-lg bg-remote-elevated border border-remote-border text-zinc-300 hover:text-rose-300 hover:border-rose-500/30 active:scale-95 transition"
          >
            <Unlink className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* Row 2: Volume + Audio Output + PC Lock badge + Actions */}
      <div className="flex items-center justify-between gap-1.5 border-t border-white/5 pt-1.5">
        <div className="flex items-center gap-1.5 min-w-0">
          <span className="inline-flex items-center gap-1 text-xs font-semibold text-zinc-200">
            {muted ? (
              <VolumeX className="h-3.5 w-3.5 text-rose-400" />
            ) : (
              <Volume2 className="h-3.5 w-3.5 text-emerald-400" />
            )}
            <span>{muted ? "Mudo" : `${Math.round(volume)}%`}</span>
          </span>
          {status !== "TV_OFFLINE" && status !== "DISCONNECTED" && (
            <button
              type="button"
              onClick={() => {
                setAudioModalOpen(true);
                requestAudioOutputs();
              }}
              aria-label="Saída de som"
              title="Escolher saída de som"
              className="flex h-6 w-6 items-center justify-center rounded-md bg-remote-elevated border border-remote-border text-zinc-400 hover:text-zinc-100 active:scale-95 transition"
            >
              <Speaker className="h-3.5 w-3.5" />
            </button>
          )}
          {inputLocked && (
            <span
              title="Modo Controle ativo"
              className="inline-flex items-center gap-0.5 rounded-md bg-amber-500/15 px-1 py-0.5 text-[9px] font-semibold text-amber-300 border border-amber-500/25"
            >
              <Lock className="h-2.5 w-2.5" />
              <span className="hidden min-[390px]:inline">PC</span>
            </span>
          )}
        </div>

        <div className="flex items-center gap-1 shrink-0">
          {status !== "TV_OFFLINE" && (
            <button
              type="button"
              onClick={() => setOpenWindowModalOpen(true)}
              aria-label="Abrir SmartTV no PC"
              title="Abrir a tela do SmartTV no PC"
              className="flex h-7 items-center gap-1 whitespace-nowrap rounded-lg bg-sky-950/60 border border-sky-500/40 px-1.5 min-[390px]:px-2 text-[10px] min-[390px]:text-[11px] font-semibold text-sky-300 hover:bg-sky-950/80 active:scale-95 transition"
            >
              <Monitor className="h-3 w-3 shrink-0" />
              <span>Abrir TV</span>
            </button>
          )}
          {status === "TV_OFFLINE" ? (
            <button
              type="button"
              onClick={() => onWakePc?.()}
              aria-label="Ligar PC"
              className="flex h-7 items-center gap-1 whitespace-nowrap rounded-lg bg-emerald-950/60 border border-emerald-500/40 px-2 text-[10px] min-[390px]:text-[11px] font-semibold text-emerald-300 hover:bg-emerald-950/80 active:scale-95 transition"
            >
              <Power className="h-3 w-3 shrink-0" />
              <span>Ligar PC</span>
            </button>
          ) : (
            <>
              <button
                type="button"
                onClick={() => {
                  setConfirmNow(false);
                  setShutdownModalOpen(true);
                }}
                aria-label="Desligar PC"
                className="flex h-7 items-center gap-1 whitespace-nowrap rounded-lg bg-rose-950/60 border border-rose-500/40 px-1.5 min-[390px]:px-2 text-[10px] min-[390px]:text-[11px] font-semibold text-rose-300 hover:bg-rose-950/80 active:scale-95 transition"
              >
                <Power className="h-3 w-3 shrink-0" />
                <span>Desligar PC</span>
              </button>
              <button
                type="button"
                disabled={status !== "CONNECTED"}
                onClick={() => setExitAppModalOpen(true)}
                aria-label="Sair do SmartTV"
                title="Fechar SmartTV no PC"
                className="flex h-7 items-center gap-1 whitespace-nowrap rounded-lg bg-rose-950/45 border border-rose-500/35 px-1.5 min-[390px]:px-2 text-[10px] min-[390px]:text-[11px] font-semibold text-rose-300 hover:bg-rose-950/65 active:scale-95 disabled:opacity-40 transition"
              >
                <Power className="h-3 w-3 shrink-0" />
                <span>Sair</span>
              </button>
            </>
          )}
        </div>
      </div>

      {shutdownModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setShutdownModalOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center gap-2 text-rose-300">
              <Power className="h-5 w-5" />
              <h3 className="text-base font-semibold text-white">Desligar PC</h3>
            </div>
            <p className="mt-1 text-xs text-zinc-400">
              Agende o desligamento do PC onde a SmartTV está rodando:
            </p>

            <div className="mt-4 grid grid-cols-2 gap-2">
              {scheduleOptions.map((opt) => (
                <button
                  key={opt.seconds}
                  type="button"
                  onClick={() => {
                    onShutdownPc?.(opt.seconds, opt.label);
                    setShutdownModalOpen(false);
                  }}
                  className="flex flex-col items-center justify-center gap-1 rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-semibold text-zinc-100 hover:border-blue-500/50 active:scale-95 transition"
                >
                  <Clock className="h-4 w-4 text-blue-400" />
                  <span>{opt.label}</span>
                </button>
              ))}
            </div>

            <div className="mt-3 space-y-2">
              {!confirmNow ? (
                <button
                  type="button"
                  onClick={() => setConfirmNow(true)}
                  className="flex w-full items-center justify-center gap-1.5 rounded-xl bg-rose-600/90 py-2.5 text-xs font-semibold text-white hover:bg-rose-500 active:scale-95 transition"
                >
                  <Power className="h-4 w-4" />
                  <span>Desligar PC Agora</span>
                </button>
              ) : (
                <button
                  type="button"
                  onClick={() => {
                    onShutdownPc?.(0, "agora");
                    setShutdownModalOpen(false);
                  }}
                  className="flex w-full items-center justify-center gap-1.5 rounded-xl bg-rose-600 py-2.5 text-xs font-bold text-white animate-pulse active:scale-95 transition"
                >
                  <Power className="h-4 w-4" />
                  <span>Confirmar: Desligar Agora!</span>
                </button>
              )}

              <button
                type="button"
                onClick={() => {
                  onCancelShutdown?.();
                  setShutdownModalOpen(false);
                }}
                className="flex w-full items-center justify-center gap-1.5 rounded-xl bg-emerald-600/20 border border-emerald-500/40 py-2.5 text-xs font-semibold text-emerald-300 hover:bg-emerald-600/30 active:scale-95 transition"
              >
                <XCircle className="h-4 w-4" />
                <span>Cancelar Desligamento</span>
              </button>

              <button
                type="button"
                onClick={() => setShutdownModalOpen(false)}
                className="w-full rounded-xl bg-remote-elevated border border-remote-border py-2 text-xs font-medium text-zinc-300 active:scale-95 transition"
              >
                Fechar
              </button>
            </div>
          </div>
        </div>
      )}

      {audioModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setAudioModalOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center gap-2 text-blue-300">
              <Speaker className="h-5 w-5" />
              <h3 className="text-base font-semibold text-white">Saída de som</h3>
            </div>
            <p className="mt-1 text-xs text-zinc-400">
              Escolha o dispositivo de áudio do PC:
            </p>

            <div className="mt-4 max-h-64 space-y-2 overflow-y-auto pr-1">
              {audioLoading ? (
                <div className="flex items-center justify-center gap-2 py-8 text-xs text-zinc-400">
                  <Loader2 className="h-4 w-4 animate-spin text-blue-400" />
                  <span>Buscando dispositivos...</span>
                </div>
              ) : audioTimedOut ? (
                <div className="rounded-xl border border-amber-500/30 bg-amber-500/10 px-3 py-4 text-center">
                  <p className="text-xs font-semibold text-amber-300">
                    O PC não respondeu
                  </p>
                  <p className="mt-1 text-[11px] leading-relaxed text-amber-200/70">
                    Verifique se o SmartTV está aberto no PC e atualizado.
                  </p>
                </div>
              ) : !audioOutputs || audioOutputs.length === 0 ? (
                <div className="py-8 text-center text-xs text-zinc-500">
                  Nenhuma saída encontrada.
                </div>
              ) : (
                audioOutputs.map((output) => (
                  <button
                    key={output.id}
                    type="button"
                    onClick={() => {
                      onSetAudioOutput?.(output.id);
                      setAudioModalOpen(false);
                    }}
                    className={`flex w-full items-center gap-2.5 rounded-xl border px-3 py-2.5 text-left transition active:scale-95 ${
                      output.isDefault
                        ? "bg-blue-950/50 border-blue-500/50"
                        : "bg-remote-elevated border-remote-border hover:border-blue-500/40"
                    }`}
                  >
                    <span
                      className={`h-2 w-2 shrink-0 rounded-full ${
                        output.isDefault
                          ? "bg-blue-400 shadow-[0_0_6px_rgba(96,165,250,0.85)]"
                          : "bg-zinc-600"
                      }`}
                    />
                    <span className="min-w-0 flex-1">
                      <span className="block truncate text-xs font-semibold text-zinc-100">
                        {output.name}
                      </span>
                      {output.isDefault && (
                        <span className="text-[10px] font-medium text-blue-300">
                          Ativo
                        </span>
                      )}
                    </span>
                  </button>
                ))
              )}
            </div>

            <div className="mt-3 space-y-2">
              <button
                type="button"
                onClick={requestAudioOutputs}
                disabled={audioLoading}
                className="flex w-full items-center justify-center gap-1.5 rounded-xl bg-remote-elevated border border-remote-border py-2 text-xs font-medium text-zinc-300 active:scale-95 transition disabled:opacity-50"
              >
                {audioLoading && (
                  <Loader2 className="h-3 w-3 animate-spin text-blue-400" />
                )}
                <span>{audioTimedOut ? "Tentar novamente" : "Atualizar lista"}</span>
              </button>
              <button
                type="button"
                onClick={() => setAudioModalOpen(false)}
                className="w-full rounded-xl bg-remote-elevated border border-remote-border py-2 text-xs font-medium text-zinc-300 active:scale-95 transition"
              >
                Fechar
              </button>
            </div>
          </div>
        </div>
      )}
      {disconnectModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setDisconnectModalOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center gap-2 text-rose-300">
              <Unlink className="h-5 w-5" />
              <h3 className="text-base font-semibold text-white">
                Desconectar controle
              </h3>
            </div>
            <p className="mt-2 text-sm text-zinc-300">
              Tem certeza que deseja desconectar o controle?
            </p>
            <p className="mt-1 text-xs text-zinc-400">
              Será necessário parear novamente com o código de 6 dígitos
              exibido na TV.
            </p>
            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={() => setDisconnectModalOpen(false)}
                className="rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 active:scale-95 transition"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  onUnpair();
                  setDisconnectModalOpen(false);
                }}
                className="rounded-xl bg-rose-600 py-2.5 text-xs font-semibold text-white hover:bg-rose-500 active:scale-95 transition"
              >
                Desconectar
              </button>
            </div>
          </div>
        </div>
      )}
      {exitAppModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setExitAppModalOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center gap-2 text-rose-300">
              <Power className="h-5 w-5" />
              <h3 className="text-base font-semibold text-white">
                Fechar SmartTV no PC?
              </h3>
            </div>
            <p className="mt-2 text-xs leading-relaxed text-zinc-400">
              Isso encerrará o aplicativo da TV e devolverá o controle normal ao
              computador.
            </p>
            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={() => setExitAppModalOpen(false)}
                className="rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 active:scale-95 transition"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  onExitApp?.();
                  setExitAppModalOpen(false);
                }}
                className="rounded-xl bg-rose-600 py-2.5 text-xs font-semibold text-white hover:bg-rose-500 active:scale-95 transition"
              >
                Fechar TV
              </button>
            </div>
          </div>
        </div>
      )}
      {openWindowModalOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setOpenWindowModalOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center gap-2 text-sky-300">
              <Monitor className="h-5 w-5" />
              <h3 className="text-base font-semibold text-white">
                Abrir SmartTV no PC?
              </h3>
            </div>
            <p className="mt-2 text-xs leading-relaxed text-zinc-400">
              A janela do SmartTV será exibida na tela do computador.
            </p>
            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={() => setOpenWindowModalOpen(false)}
                className="rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 active:scale-95 transition"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  onOpenWindow?.();
                  setOpenWindowModalOpen(false);
                }}
                className="rounded-xl bg-sky-600 py-2.5 text-xs font-semibold text-white hover:bg-sky-500 active:scale-95 transition"
              >
                Abrir TV
              </button>
            </div>
          </div>
        </div>
      )}
    </header>
  );
}
