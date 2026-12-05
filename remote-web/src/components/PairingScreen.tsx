"use client";

import React, { useState, useEffect } from "react";
import { Tv, Wifi, Loader2, AlertCircle, Settings2, Check } from "lucide-react";
import { ConnectionStatus } from "@/lib/protocol";

interface PairingScreenProps {
  initialCode?: string;
  status: ConnectionStatus;
  waitingApproval: boolean;
  errorMessage: string | null;
  relayUrl: string;
  onSubmitCode: (code: string, relayUrl: string) => void;
  onSaveRelayUrl: (url: string) => void;
}

export function PairingScreen({
  initialCode = "",
  status,
  waitingApproval,
  errorMessage,
  relayUrl,
  onSubmitCode,
  onSaveRelayUrl,
}: PairingScreenProps) {
  const [code, setCode] = useState(
    initialCode.replace(/\D/g, "").slice(0, 6)
  );
  const [showServerConfig, setShowServerConfig] = useState(false);
  const [serverInput, setServerInput] = useState(relayUrl);
  const [savedToast, setSavedToast] = useState(false);

  useEffect(() => {
    if (initialCode) {
      setCode(initialCode.replace(/\D/g, "").slice(0, 6));
    }
  }, [initialCode]);

  useEffect(() => {
    setServerInput(relayUrl);
  }, [relayUrl]);

  const isBusy =
    status === "CONNECTING" ||
    status === "WAKING_SERVER" ||
    waitingApproval;

  const handleCodeChange = (value: string) => {
    const cleaned = value.replace(/[^0-9a-zA-Z]/g, "").toUpperCase().slice(0, 6);
    setCode(cleaned);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (code.length < 6 || isBusy) return;
    onSubmitCode(code, serverInput.trim() || relayUrl);
  };

  const handleSaveServer = () => {
    onSaveRelayUrl(serverInput.trim());
    setSavedToast(true);
    setTimeout(() => setSavedToast(false), 1800);
  };

  return (
    <div className="flex min-h-[100dvh] w-full flex-col items-center justify-center bg-remote-bg px-5 py-8 text-zinc-100">
      <div className="w-full max-w-sm rounded-3xl bg-remote-surface border border-remote-border p-6 shadow-2xl">
        <div className="flex flex-col items-center text-center">
          <div className="flex h-16 w-16 items-center justify-center rounded-2xl bg-gradient-to-br from-blue-500/20 to-indigo-600/20 border border-blue-500/30 text-blue-400 shadow-inner">
            <Tv className="h-8 w-8" />
          </div>
          <h1 className="mt-4 text-xl font-bold tracking-tight text-white">
            Conectar à SmartTV
          </h1>
          <p className="mt-1.5 text-sm text-zinc-400">
            Digite o código de 6 dígitos exibido na tela da sua TV
          </p>
        </div>

        <form onSubmit={handleSubmit} className="mt-6 space-y-4">
          <div>
            <label htmlFor="pair-code" className="sr-only">
              Código de 6 dígitos
            </label>
            <input
              id="pair-code"
              type="text"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              value={code}
              onChange={(e) => handleCodeChange(e.target.value)}
              disabled={isBusy}
              placeholder="000000"
              className="w-full rounded-2xl bg-remote-bg border border-remote-border py-4 text-center font-mono text-4xl font-bold tracking-[0.35em] text-white placeholder:text-zinc-700 focus:border-blue-500 focus:outline-none focus:ring-2 focus:ring-blue-500/25 disabled:opacity-60 transition"
            />
          </div>

          {errorMessage && (
            <div className="flex items-start gap-2.5 rounded-xl bg-rose-500/10 border border-rose-500/30 px-3.5 py-2.5 text-xs text-rose-300">
              <AlertCircle className="h-4 w-4 shrink-0 mt-0.5 text-rose-400" />
              <span>{errorMessage}</span>
            </div>
          )}

          {isBusy && (
            <div className="flex items-center justify-center gap-2.5 rounded-xl bg-amber-500/10 border border-amber-500/25 px-3.5 py-2.5 text-xs font-medium text-amber-200">
              <Loader2 className="h-4 w-4 animate-spin text-amber-400" />
              <span>
                {status === "WAKING_SERVER"
                  ? "Acordando servidor (pode levar alguns segundos)..."
                  : waitingApproval
                    ? "Aguardando aprovação na tela da TV..."
                    : "Conectando ao servidor..."}
              </span>
            </div>
          )}

          <button
            type="submit"
            disabled={code.length < 6 || isBusy}
            className="flex w-full items-center justify-center gap-2 rounded-2xl bg-blue-600 py-3.5 text-base font-semibold text-white shadow-lg shadow-blue-600/25 hover:bg-blue-500 active:scale-[0.98] disabled:bg-zinc-800 disabled:text-zinc-500 disabled:shadow-none transition"
          >
            {isBusy ? (
              <>
                <Loader2 className="h-5 w-5 animate-spin" />
                <span>Conectando...</span>
              </>
            ) : (
              <>
                <Wifi className="h-5 w-5" />
                <span>Conectar</span>
              </>
            )}
          </button>
        </form>

        <div className="mt-6 border-t border-remote-border pt-4">
          <button
            type="button"
            onClick={() => setShowServerConfig((v) => !v)}
            className="flex w-full items-center justify-center gap-1.5 text-xs text-zinc-500 hover:text-zinc-300 transition"
          >
            <Settings2 className="h-3.5 w-3.5" />
            <span>Configurar servidor WebSocket</span>
          </button>

          {showServerConfig && (
            <div className="mt-3 space-y-2 rounded-xl bg-remote-bg p-3 border border-remote-border">
              <label className="block text-[11px] font-medium text-zinc-400">
                URL do Relay WebSocket
              </label>
              <div className="flex gap-2">
                <input
                  type="url"
                  value={serverInput}
                  onChange={(e) => setServerInput(e.target.value)}
                  placeholder="wss://seu-relay.onrender.com"
                  className="min-w-0 flex-1 rounded-lg bg-remote-surface border border-remote-border px-2.5 py-1.5 text-xs text-zinc-200 focus:border-blue-500 focus:outline-none"
                />
                <button
                  type="button"
                  onClick={handleSaveServer}
                  className="flex items-center gap-1 rounded-lg bg-zinc-800 px-3 py-1.5 text-xs font-medium text-zinc-200 hover:bg-zinc-700 active:scale-95 transition"
                >
                  {savedToast ? (
                    <Check className="h-3.5 w-3.5 text-emerald-400" />
                  ) : (
                    "Salvar"
                  )}
                </button>
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
