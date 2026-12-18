"use client";

import React, {
  Suspense,
  useState,
  useEffect,
  useRef,
  useCallback,
} from "react";
import { useSearchParams } from "next/navigation";
import { Keyboard, MousePointer2, X, Check } from "lucide-react";
import {
  ConnectionStatus,
  DEFAULT_TV_STATE,
  RemoteAction,
  StreamApp,
  TvState,
} from "@/lib/protocol";
import {
  clearPairingData,
  getOrCreatePhoneId,
  getSavedRelayUrl,
  getWakeMac,
  loadPairingData,
  PairingData,
  savePairingData,
  saveRelayUrl,
  saveWakeMac,
} from "@/lib/storage";
import { RemoteWsClient } from "@/lib/wsClient";
import { StatusBar } from "@/components/StatusBar";
import { PairingScreen } from "@/components/PairingScreen";
import { DPad } from "@/components/DPad";
import { MediaControls } from "@/components/MediaControls";
import { StreamShortcuts } from "@/components/StreamShortcuts";
import { RemoteKeyboard } from "@/components/RemoteKeyboard";
import { TouchpadDrawer } from "@/components/TouchpadDrawer";

function ControleContent() {
  const searchParams = useSearchParams();
  const urlCode = searchParams.get("code") || "";

  const [hydrated, setHydrated] = useState(false);
  const [pairing, setPairing] = useState<PairingData | null>(null);
  const [relayUrl, setRelayUrl] = useState("");
  const [status, setStatus] = useState<ConnectionStatus>("DISCONNECTED");
  const [tvState, setTvState] = useState<TvState>(DEFAULT_TV_STATE);

  const [waitingApproval, setWaitingApproval] = useState(false);
  const [pairError, setPairError] = useState<string | null>(null);
  const [toast, setToast] = useState<string | null>(null);

  const [keyboardOpen, setKeyboardOpen] = useState(false);
  const [touchpadOpen, setTouchpadOpen] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [settingsUrlInput, setSettingsUrlInput] = useState("");

  const clientRef = useRef<RemoteWsClient | null>(null);
  const toastTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const autoPairedCodeRef = useRef<string | null>(null);

  const showToast = useCallback((message: string) => {
    setToast(message);
    if (toastTimerRef.current) clearTimeout(toastTimerRef.current);
    toastTimerRef.current = setTimeout(() => setToast(null), 2600);
  }, []);

  // Initialize WebSocket client once
  useEffect(() => {
    const client = new RemoteWsClient({
      onStatusChange: (nextStatus) => {
        setStatus(nextStatus);
        if (nextStatus === "CONNECTED") {
          setWaitingApproval(false);
          setPairError(null);
        }
      },
      onPairApproved: ({ tvId, pairToken, tvName, state }) => {
        const phoneId = getOrCreatePhoneId();
        const currentRelay = getSavedRelayUrl();
        const nextPairing: PairingData = {
          tvId,
          phoneId,
          pairToken,
          tvName,
          relayUrl: currentRelay,
        };
        savePairingData(nextPairing);
        setPairing(nextPairing);
        setWaitingApproval(false);
        setPairError(null);
        if (state?.macAddress) {
          saveWakeMac(state.macAddress);
        }
        if (state) {
          setTvState((prev) => ({ ...prev, ...state, tvName }));
        } else {
          setTvState((prev) => ({ ...prev, tvName }));
        }
        showToast(`Conectado à ${tvName}`);
      },
      onPairRejected: (reason) => {
        setWaitingApproval(false);
        setPairError(reason);
      },
      onAuthFailed: (reason) => {
        clearPairingData();
        setPairing(null);
        setWaitingApproval(false);
        setPairError(reason);
      },
      onTvState: (partial) => {
        if (partial.macAddress) {
          saveWakeMac(partial.macAddress);
        }
        setTvState((prev) => ({ ...prev, ...partial }));
      },
      onTvFeedback: (_kind, message) => {
        if (message) showToast(message);
      },
      onError: (message) => {
        setWaitingApproval(false);
        if (!loadPairingData()) {
          setPairError(message);
        } else {
          showToast(message);
        }
      },
    });

    clientRef.current = client;

    const savedRelay = getSavedRelayUrl();
    setRelayUrl(savedRelay);
    setSettingsUrlInput(savedRelay);

    const savedPairing = loadPairingData();
    const cleanedUrlCode = urlCode.replace(/[^0-9a-zA-Z]/g, "").toUpperCase().slice(0, 6);

    if (cleanedUrlCode.length === 6 && autoPairedCodeRef.current !== cleanedUrlCode) {
      autoPairedCodeRef.current = cleanedUrlCode;
      const phoneId = getOrCreatePhoneId();
      setWaitingApproval(true);
      setPairError(null);
      client.pairWithCode(savedRelay, cleanedUrlCode, phoneId);

      // Remove ?code= from URL bar cleanly so reload doesn't re-trigger pairing
      try {
        const nextUrl = new URL(window.location.href);
        nextUrl.searchParams.delete("code");
        window.history.replaceState({}, "", nextUrl.toString());
      } catch {
        // Ignore history errors
      }
    } else if (savedPairing) {
      setPairing(savedPairing);
      setTvState((prev) => ({ ...prev, tvName: savedPairing.tvName }));
      client.connectWithPairing(savedPairing);
    }

    setHydrated(true);

    return () => {
      client.disconnect();
      if (toastTimerRef.current) clearTimeout(toastTimerRef.current);
    };
  }, [showToast, urlCode]);

  const handleSubmitCode = useCallback((code: string, targetRelayUrl: string) => {
    const cleanUrl = targetRelayUrl.trim() || getSavedRelayUrl();
    saveRelayUrl(cleanUrl);
    setRelayUrl(cleanUrl);
    setSettingsUrlInput(cleanUrl);
    setPairError(null);
    setWaitingApproval(true);

    const phoneId = getOrCreatePhoneId();
    clientRef.current?.pairWithCode(cleanUrl, code, phoneId);
  }, []);

  const handleSaveRelayUrl = useCallback(
    (url: string) => {
      const clean = url.trim();
      saveRelayUrl(clean);
      const effective = getSavedRelayUrl();
      setRelayUrl(effective);
      setSettingsUrlInput(effective);

      if (pairing) {
        const updated: PairingData = { ...pairing, relayUrl: effective };
        savePairingData(updated);
        setPairing(updated);
        clientRef.current?.connectWithPairing(updated);
        showToast("Servidor atualizado. Reconectando...");
      }
    },
    [pairing, showToast]
  );

  const handleUnpair = useCallback(() => {
    clientRef.current?.unpair();
    clearPairingData();
    setPairing(null);
    setTvState(DEFAULT_TV_STATE);
    setPairError(null);
    setWaitingApproval(false);
  }, []);

  const sendAction = useCallback(
    (action: RemoteAction, payload?: Record<string, unknown>) => {
      clientRef.current?.sendCommand(action, payload);
    },
    []
  );

  const handleOpenStream = useCallback(
    (stream: StreamApp) => {
      sendAction("OPEN_STREAM", { streamId: stream.id, url: stream.url });
      setTvState((prev) => ({ ...prev, activeStream: stream.id }));
    },
    [sendAction]
  );

  if (!hydrated) {
    return (
      <div className="flex min-h-[100dvh] items-center justify-center bg-remote-bg text-zinc-500 text-sm">
        Carregando controle...
      </div>
    );
  }

  if (!pairing) {
    return (
      <PairingScreen
        initialCode={urlCode}
        status={status}
        waitingApproval={waitingApproval}
        errorMessage={pairError}
        relayUrl={relayUrl}
        onSubmitCode={handleSubmitCode}
        onSaveRelayUrl={handleSaveRelayUrl}
      />
    );
  }

  const controlsDisabled = status !== "CONNECTED";

  return (
    <main className="mx-auto flex min-h-[100dvh] w-full max-w-md flex-col justify-between gap-3.5 bg-remote-bg px-4 py-3.5 pb-6">
      {/* Top Status Bar */}
      <StatusBar
        status={status}
        tvName={tvState.tvName || pairing.tvName}
        volume={tvState.volume}
        muted={tvState.muted}
        inputLocked={tvState.inputLocked}
        audioOutputs={tvState.audioOutputs}
        shutdownTimerMinutes={tvState.shutdownTimerMinutes}
        onUnpair={handleUnpair}
        onOpenSettings={() => {
          setSettingsUrlInput(relayUrl);
          setSettingsOpen(true);
        }}
        onShutdownPc={(seconds, label) => {
          sendAction("SHUTDOWN_PC", { seconds, label });
          showToast(
            seconds === 0
              ? "Desligando PC agora..."
              : `PC agendado para desligar em ${label}`
          );
        }}
        onCancelShutdown={() => {
          sendAction("CANCEL_SHUTDOWN");
          showToast("Desligamento do PC cancelado!");
        }}
        onWakePc={() => {
          const sent = clientRef.current?.wakePc(getWakeMac() || undefined);
          showToast(
            sent
              ? "Pacote mágico enviado! Aguardando o PC ligar..."
              : "Sem conexão com o servidor. Tentando reconectar..."
          );
        }}
        onRequestAudioOutputs={() => {
          sendAction("LIST_AUDIO_OUTPUTS");
        }}
        onSetAudioOutput={(deviceId) => {
          sendAction("SET_AUDIO_OUTPUT", { deviceId });
          showToast("Alterando saída de som...");
        }}
        onOpenWindow={() => {
          sendAction("SHOW_WINDOW");
          showToast("Abrindo SmartTV no PC...");
        }}
      />

      {/* Toast Feedback */}
      {toast && (
        <div className="fixed left-1/2 top-20 z-40 -translate-x-1/2 rounded-full bg-zinc-900/95 border border-zinc-700 px-4 py-1.5 text-xs font-medium text-zinc-100 shadow-xl backdrop-blur">
          {toast}
        </div>
      )}

      {/* Center D-Pad */}
      <DPad onAction={sendAction} disabled={controlsDisabled} />

      {/* Media & Volume Controls */}
      <MediaControls
        onAction={sendAction}
        muted={tvState.muted}
        disabled={controlsDisabled}
      />

      {/* Drawer Triggers: Teclado & Touchpad/PC Lock */}
      <div className="grid grid-cols-2 gap-2.5 select-none">
        <button
          type="button"
          disabled={controlsDisabled}
          onClick={() => setKeyboardOpen(true)}
          className="flex h-11 items-center justify-center gap-2 rounded-2xl bg-remote-surface border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 disabled:opacity-40 transition"
        >
          <Keyboard className="h-4 w-4 text-blue-400" />
          <span>Teclado</span>
        </button>
        <button
          type="button"
          disabled={controlsDisabled}
          onClick={() => setTouchpadOpen(true)}
          className={`flex h-11 items-center justify-center gap-2 rounded-2xl border text-xs font-medium shadow-tactile active:scale-95 disabled:opacity-40 transition ${
            tvState.inputLocked
              ? "bg-amber-500/15 border-amber-500/40 text-amber-200"
              : "bg-remote-surface border-remote-border text-zinc-200"
          }`}
        >
          <MousePointer2 className="h-4 w-4 text-blue-400" />
          <span>{tvState.inputLocked ? "Touchpad (PC Travado)" : "Touchpad & PC"}</span>
        </button>
      </div>

      {/* 5 Stream Shortcuts */}
      <StreamShortcuts
        activeStream={tvState.activeStream}
        onOpenStream={handleOpenStream}
        disabled={controlsDisabled}
      />

      {/* Keyboard Drawer */}
      <RemoteKeyboard
        open={keyboardOpen}
        onClose={() => setKeyboardOpen(false)}
        onSendText={(text) => sendAction("TEXT_INPUT", { text })}
        onBackspace={() => sendAction("KEY_BACKSPACE")}
        onEnter={() => sendAction("KEY_ENTER")}
      />

      {/* Touchpad & PC Input Lock Drawer */}
      <TouchpadDrawer
        open={touchpadOpen}
        inputLocked={tvState.inputLocked}
        onClose={() => setTouchpadOpen(false)}
        onMouseMove={(dx, dy) => sendAction("MOUSE_MOVE", { dx, dy })}
        onMouseClick={(button) => sendAction("MOUSE_CLICK", { button })}
        onToggleInputLock={() => sendAction("TOGGLE_INPUT_LOCK")}
      />

      {/* Discreet Server Settings Modal */}
      {settingsOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setSettingsOpen(false)}
        >
          <div
            className="w-full max-w-sm rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="mb-3 flex items-center justify-between">
              <h3 className="text-sm font-semibold text-white">
                Configurações do Servidor
              </h3>
              <button
                type="button"
                onClick={() => setSettingsOpen(false)}
                className="flex h-7 w-7 items-center justify-center rounded-full bg-remote-elevated text-zinc-400 hover:text-white"
              >
                <X className="h-4 w-4" />
              </button>
            </div>
            <label className="block text-xs text-zinc-400 mb-1.5">
              URL do Relay WebSocket
            </label>
            <input
              type="url"
              value={settingsUrlInput}
              onChange={(e) => setSettingsUrlInput(e.target.value)}
              placeholder="wss://seu-relay.onrender.com"
              className="w-full rounded-xl bg-remote-bg border border-remote-border px-3 py-2.5 text-xs text-zinc-100 focus:border-blue-500 focus:outline-none"
            />
            <div className="mt-4 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setSettingsOpen(false)}
                className="rounded-xl bg-remote-elevated px-3.5 py-2 text-xs font-medium text-zinc-300"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  handleSaveRelayUrl(settingsUrlInput);
                  setSettingsOpen(false);
                }}
                className="flex items-center gap-1.5 rounded-xl bg-blue-600 px-3.5 py-2 text-xs font-semibold text-white hover:bg-blue-500"
              >
                <Check className="h-3.5 w-3.5" />
                <span>Salvar</span>
              </button>
            </div>
          </div>
        </div>
      )}
    </main>
  );
}

export default function ControlePage() {
  return (
    <Suspense
      fallback={
        <div className="flex min-h-[100dvh] items-center justify-center bg-remote-bg text-zinc-500 text-sm">
          Carregando controle...
        </div>
      }
    >
      <ControleContent />
    </Suspense>
  );
}
