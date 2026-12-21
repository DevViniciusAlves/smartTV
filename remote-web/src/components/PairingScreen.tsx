"use client";

import React, { useState, useEffect } from "react";
import { Tv, Wifi, Loader2, AlertCircle, Lock, Smartphone } from "lucide-react";
import { ConnectionStatus } from "@/lib/protocol";
import {
  detectDeviceName,
  getSavedCustomDeviceName,
  saveCustomDeviceName,
} from "@/lib/storage";

interface PairingScreenProps {
  initialCode?: string;
  status: ConnectionStatus;
  waitingApproval: boolean;
  errorMessage: string | null;
  relayUrl: string;
  onSubmitCode: (code: string, relayUrl: string) => void;
}

export function PairingScreen({
  initialCode = "",
  status,
  waitingApproval,
  errorMessage,
  relayUrl,
  onSubmitCode,
}: PairingScreenProps) {
  const [code, setCode] = useState(
    initialCode.replace(/\D/g, "").slice(0, 6)
  );
  const [deviceName, setDeviceName] = useState("");

  useEffect(() => {
    const saved = getSavedCustomDeviceName();
    setDeviceName(saved || detectDeviceName());
  }, []);

  useEffect(() => {
    if (initialCode) {
      setCode(initialCode.replace(/\D/g, "").slice(0, 6));
    }
  }, [initialCode]);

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
    if (deviceName.trim()) {
      saveCustomDeviceName(deviceName.trim());
    }
    onSubmitCode(code, relayUrl);
  };

  return (
    <div className="flex h-[100dvh] w-full flex-col items-center justify-center bg-remote-bg px-5 py-6 text-zinc-100 overflow-hidden">
      <div className="w-full max-w-sm rounded-3xl bg-remote-surface border border-remote-border p-6 shadow-2xl">
        <div className="flex flex-col items-center text-center">
          <div className="flex h-14 w-14 items-center justify-center rounded-2xl bg-gradient-to-br from-blue-500/20 to-indigo-600/20 border border-blue-500/30 text-blue-400 shadow-inner">
            <Tv className="h-7 w-7" />
          </div>
          <h1 className="mt-3.5 text-xl font-bold tracking-tight text-white">
            Conectar à SmartTV
          </h1>
          <p className="mt-1 text-xs text-zinc-400">
            Digite o código de 6 dígitos exibido na tela da sua TV
          </p>
        </div>

        <form onSubmit={handleSubmit} className="mt-5 space-y-3.5">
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
              className="w-full rounded-2xl bg-remote-bg border border-remote-border py-3.5 text-center font-mono text-3xl font-bold tracking-[0.35em] text-white placeholder:text-zinc-700 focus:border-blue-500 focus:outline-none focus:ring-2 focus:ring-blue-500/25 disabled:opacity-60 transition"
            />
          </div>

          <div>
            <label
              htmlFor="device-name"
              className="mb-1 flex items-center gap-1.5 text-[11px] font-medium text-zinc-400"
            >
              <Smartphone className="h-3.5 w-3.5 text-zinc-500" />
              <span>Nome deste aparelho (exibido na TV)</span>
            </label>
            <input
              id="device-name"
              type="text"
              maxLength={32}
              value={deviceName}
              onChange={(e) => setDeviceName(e.target.value)}
              disabled={isBusy}
              placeholder="Ex: iPhone 13, Xiaomi, PC..."
              className="w-full rounded-xl bg-remote-bg border border-remote-border px-3 py-2.5 text-xs text-zinc-100 placeholder:text-zinc-600 focus:border-blue-500 focus:outline-none disabled:opacity-60 transition"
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
            className="flex w-full items-center justify-center gap-2 rounded-2xl bg-blue-600 py-3.5 text-sm font-semibold text-white shadow-lg shadow-blue-600/25 hover:bg-blue-500 active:scale-[0.98] disabled:bg-zinc-800 disabled:text-zinc-500 disabled:shadow-none transition"
          >
            {isBusy ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                <span>Conectando...</span>
              </>
            ) : (
              <>
                <Wifi className="h-4 w-4" />
                <span>Conectar</span>
              </>
            )}
          </button>
        </form>

        <div className="mt-5 flex items-center justify-center gap-1.5 border-t border-remote-border pt-3.5 text-[11px] text-zinc-500">
          <Lock className="h-3 w-3 text-zinc-500" />
          <span>Servidor oficial SmartTV (bloqueado)</span>
        </div>
      </div>
    </div>
  );
}
