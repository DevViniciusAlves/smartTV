"use client";

import React, {
  Suspense,
  useState,
  useEffect,
  useRef,
  useCallback,
} from "react";
import { useSearchParams } from "next/navigation";
import { Keyboard, MousePointer2, X, Lock, ShieldCheck, ArrowLeft, Home, Menu, Sun, SunDim, Monitor, ListVideo, RefreshCw, Clock } from "lucide-react";
import {
  ConnectionStatus,
  DEFAULT_TV_STATE,
  MonitorInfo,
  RemoteAction,
  StreamApp,
  TvState,
} from "@/lib/protocol";
import {
  clearPairingData,
  getOrCreatePhoneId,
  getSavedRelayUrl,
  getWakeMac,
  loadLastTvState,
  loadPairingData,
  OFFICIAL_RELAY_URL,
  PairingData,
  saveLastTvState,
  savePairingData,
  saveWakeMac,
  warmUpDeviceNameDetection,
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
  const isPreview = searchParams.get("preview") === "1";

  const [hydrated, setHydrated] = useState(false);
  const [pairing, setPairing] = useState<PairingData | null>(null);
  const [status, setStatus] = useState<ConnectionStatus>("CONNECTING");
  const [tvState, setTvState] = useState<TvState>(DEFAULT_TV_STATE);

  const [waitingApproval, setWaitingApproval] = useState(false);
  const [pairError, setPairError] = useState<string | null>(null);
  const [toast, setToast] = useState<string | null>(null);

  const [keyboardOpen, setKeyboardOpen] = useState(false);
  const [touchpadOpen, setTouchpadOpen] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [confirmHomeOpen, setConfirmHomeOpen] = useState(false);
  const [brightnessOpen, setBrightnessOpen] = useState(false);
  const [brightnessValue, setBrightnessValue] = useState(100);
  const [selectedMonitorIndex, setSelectedMonitorIndex] = useState(0);
  const [episodesOpen, setEpisodesOpen] = useState(false);

  const clientRef = useRef<RemoteWsClient | null>(null);
  const toastTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const brightnessTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const brightnessPendingRef = useRef<number | null>(null);
  const selectedMonitorIndexRef = useRef(0);
  const autoPairedCodeRef = useRef<string | null>(null);

  const showToast = useCallback((message: string) => {
    setToast(message);
    if (toastTimerRef.current) clearTimeout(toastTimerRef.current);
    toastTimerRef.current = setTimeout(() => setToast(null), 2600);
  }, []);

  // Initialize WebSocket client immediately on mount
  useEffect(() => {
    warmUpDeviceNameDetection();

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
        const nextPairing: PairingData = {
          tvId,
          phoneId,
          pairToken,
          tvName,
          relayUrl: OFFICIAL_RELAY_URL,
        };
        savePairingData(nextPairing);
        setPairing(nextPairing);
        setWaitingApproval(false);
        setPairError(null);
        if (state?.macAddress) {
          saveWakeMac(state.macAddress);
        }
        setTvState((prev) => {
          const merged = { ...prev, ...(state || {}), tvName };
          saveLastTvState(merged);
          return merged;
        });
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
        setTvState((prev) => {
          const merged = { ...prev, ...partial };
          saveLastTvState(merged);
          return merged;
        });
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

    if (isPreview) {
      setPairing({
        tvId: "preview-tv",
        phoneId: "preview-phone",
        pairToken: "preview-token",
        tvName: "VINI",
        relayUrl: OFFICIAL_RELAY_URL,
      });
      setStatus("CONNECTED");
      setTvState({
        ...DEFAULT_TV_STATE,
        tvName: "VINI",
        volume: 41,
        brightness: 100,
        monitors: [
          { index: 0, name: "Monitor 1", isPrimary: true, brightness: 100 },
          { index: 1, name: "Monitor 2", isPrimary: false, brightness: 65 },
        ],
        selectedMonitorIndex: 0,
        activeStream: "netflix",
        inputLocked: true,
        playerActive: true,
      });
      setHydrated(true);
      return;
    }

    const savedRelay = getSavedRelayUrl();
    const savedPairing = loadPairingData();
    const cachedState = loadLastTvState();
    const cleanedUrlCode = urlCode
      .replace(/[^0-9a-zA-Z]/g, "")
      .toUpperCase()
      .slice(0, 6);

    if (
      cleanedUrlCode.length === 6 &&
      autoPairedCodeRef.current !== cleanedUrlCode
    ) {
      autoPairedCodeRef.current = cleanedUrlCode;
      const phoneId = getOrCreatePhoneId();
      setWaitingApproval(true);
      setPairError(null);
      client.pairWithCode(savedRelay, cleanedUrlCode, phoneId);

      try {
        const nextUrl = new URL(window.location.href);
        nextUrl.searchParams.delete("code");
        window.history.replaceState({}, "", nextUrl.toString());
      } catch {
        // Ignore history errors
      }
    } else if (savedPairing) {
      setPairing(savedPairing);
      setTvState((prev) => ({
        ...prev,
        ...(cachedState || {}),
        tvName: savedPairing.tvName,
      }));
      client.connectWithPairing(savedPairing);
    } else {
      setStatus("DISCONNECTED");
    }

    setHydrated(true);

    return () => {
      client.disconnect();
      if (toastTimerRef.current) clearTimeout(toastTimerRef.current);
    };
  }, [isPreview, showToast, urlCode]);

  const handleSubmitCode = useCallback((code: string) => {
    setPairError(null);
    setWaitingApproval(true);
    const phoneId = getOrCreatePhoneId();
    clientRef.current?.pairWithCode(OFFICIAL_RELAY_URL, code, phoneId);
  }, []);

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

  // Envia o brilho pendente (uma vez) e limpa o throttle do slider.
  const flushBrightness = useCallback(() => {
    if (brightnessTimerRef.current) {
      clearTimeout(brightnessTimerRef.current);
      brightnessTimerRef.current = null;
    }
    if (brightnessPendingRef.current !== null) {
      sendAction("SET_BRIGHTNESS", {
        brightness: brightnessPendingRef.current,
        monitorIndex: selectedMonitorIndexRef.current,
      });
      brightnessPendingRef.current = null;
    }
  }, [sendAction]);

  // Arrasto do slider: atualiza na hora na tela do celular e envia
  // para a TV com throttle para não inundar o relay/desktop.
  const handleBrightnessChange = useCallback(
    (value: number) => {
      setBrightnessValue(value);
      brightnessPendingRef.current = value;
      if (!brightnessTimerRef.current) {
        brightnessTimerRef.current = setTimeout(flushBrightness, 120);
      }
    },
    [flushBrightness]
  );

  // Soltou o dedo / perdeu foco: garante que o valor final chegue na TV.
  const handleBrightnessCommit = useCallback(() => {
    flushBrightness();
  }, [flushBrightness]);

  // Abre o modal de episódios do celular: fecha o painel de episódios na TV
  // (BACK) e mostra o "modalzinho" de episódios no controle.
  // Abre o modal de episódios do celular: fecha o painel de episódios na TV
  // (BACK) e mostra o "modalzinho" de episódios no controle.
  const handleOpenEpisodes = useCallback(() => {
    if (status === "DISCONNECTED" || status === "TV_OFFLINE" || !tvState.playerActive)
      return;
    sendAction("OPEN_EPISODES");
    setEpisodesOpen(true);
  }, [status, tvState.playerActive, sendAction]);

  const handleCloseEpisodes = useCallback(() => {
    // Fecha o painel de episódios na TV e sai do modo episódios no celular.
    sendAction("BACK");
    setEpisodesOpen(false);
  }, [sendAction]);

  const handleRefreshEpisodes = useCallback(() => {
    sendAction("OPEN_EPISODES");
    vibrateEpisodes();
  }, [sendAction]);

  const vibrateEpisodes = useCallback(() => {
    if (typeof navigator !== "undefined" && typeof navigator.vibrate === "function") {
      try { navigator.vibrate(10); } catch { }
    }
  }, []);

  const handleOpenBrightness = useCallback(() => {
    const index =
      tvState.selectedMonitorIndex ?? tvState.monitors?.[0]?.index ?? 0;
    const entry = tvState.monitors?.find((m) => m.index === index);
    selectedMonitorIndexRef.current = index;
    setSelectedMonitorIndex(index);
    setBrightnessValue(entry?.brightness ?? tvState.brightness ?? 100);
    setBrightnessOpen(true);
  }, [tvState]);

  // Trocou de monitor: entrega o valor pendente do monitor anterior, troca a
  // seleção (desktop + estado local) e posiciona o slider no nível dele.
  const handleSelectMonitor = useCallback(
    (monitor: MonitorInfo) => {
      flushBrightness();
      selectedMonitorIndexRef.current = monitor.index;
      setSelectedMonitorIndex(monitor.index);
      setBrightnessValue(monitor.brightness ?? 100);
      sendAction("SET_MONITOR", { monitorIndex: monitor.index });
    },
    [flushBrightness, sendAction]
  );

  const handleCloseBrightness = useCallback(() => {
    flushBrightness();
    setBrightnessOpen(false);
  }, [flushBrightness]);

  useEffect(() => {
    return () => {
      if (brightnessTimerRef.current) clearTimeout(brightnessTimerRef.current);
    };
  }, []);

  const handleOpenStream = useCallback(
    (stream: StreamApp) => {
      sendAction("OPEN_STREAM", { streamId: stream.id, url: stream.url });
      setTvState((prev) => ({ ...prev, activeStream: stream.id }));
    },
    [sendAction]
  );

  if (!hydrated) {
    return (
      <div className="flex h-[100dvh] items-center justify-center bg-remote-bg text-zinc-500 text-xs">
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
        relayUrl={OFFICIAL_RELAY_URL}
        onSubmitCode={handleSubmitCode}
      />
    );
  }

  const controlsDisabled = status === "DISCONNECTED" || status === "TV_OFFLINE";

  return (
    <main className="mx-auto flex h-[100dvh] max-h-[100dvh] w-full max-w-md flex-col justify-between gap-2 overflow-hidden bg-remote-bg px-3.5 pt-[max(0.65rem,env(safe-area-inset-top))] pb-[max(0.65rem,env(safe-area-inset-bottom))]">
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
        onOpenSettings={() => setSettingsOpen(true)}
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
        onExitApp={() => sendAction("EXIT_APP")}
      />

      {/* Toast Feedback */}
      {toast && (
        <div className="fixed left-1/2 top-16 z-40 -translate-x-1/2 whitespace-nowrap rounded-full bg-zinc-900/95 border border-zinc-700 px-3.5 py-1.5 text-xs font-medium text-zinc-100 shadow-xl backdrop-blur">
          {toast}
        </div>
      )}

      {/* Navigation Row: Voltar | Início | Menu | Brilho (above D-Pad) */}
      <div className="grid grid-cols-4 gap-1.5 shrink-0 select-none">
        <button
          type="button"
          disabled={controlsDisabled}
          onClick={() => sendAction("BACK")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 disabled:opacity-40 transition"
        >
          <ArrowLeft className="h-3.5 w-3.5 text-zinc-300" />
          <span>Voltar</span>
        </button>
        <button
          type="button"
          disabled={controlsDisabled}
          onClick={() => setConfirmHomeOpen(true)}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 disabled:opacity-40 transition"
        >
          <Home className="h-3.5 w-3.5 text-zinc-300" />
          <span>Início</span>
        </button>
        <button
          type="button"
          disabled={controlsDisabled}
          onClick={() => sendAction("MENU")}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 disabled:opacity-40 transition"
        >
          <Menu className="h-3.5 w-3.5 text-zinc-300" />
          <span>Menu</span>
        </button>
        <button
          type="button"
          disabled={controlsDisabled}
          onClick={handleOpenBrightness}
          className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 disabled:opacity-40 transition"
        >
          <Sun className="h-3.5 w-3.5 text-amber-300" />
          <span>Brilho</span>
        </button>
      </div>

      {/* Center D-Pad (flex-1 so it adapts smoothly to every phone height) */}
      <DPad onAction={sendAction} disabled={controlsDisabled} />

      {/* Bottom Controls Stack (Fixed, aligned, no scroll needed) */}
      <div className="shrink-0 space-y-2">
        {/* Media, Volume & Utility Controls */}
        <MediaControls
          onAction={sendAction}
          muted={tvState.muted}
          playerActive={!!tvState.playerActive}
          disabled={controlsDisabled}
          onOpenEpisodes={handleOpenEpisodes}
        />

        {/* Drawer Triggers: Teclado & Touchpad/PC Lock */}
        <div className="grid grid-cols-2 gap-1.5 select-none">
          <button
            type="button"
            disabled={controlsDisabled}
            onClick={() => setKeyboardOpen(true)}
            className="flex h-9 items-center justify-center gap-1.5 rounded-xl bg-remote-surface border border-remote-border text-xs font-medium text-zinc-200 shadow-tactile active:scale-95 disabled:opacity-40 transition"
          >
            <Keyboard className="h-3.5 w-3.5 text-blue-400" />
            <span>Teclado</span>
          </button>
          <button
            type="button"
            disabled={controlsDisabled}
            onClick={() => setTouchpadOpen(true)}
            className={`flex h-9 items-center justify-center gap-1.5 rounded-xl border text-xs font-medium shadow-tactile active:scale-95 disabled:opacity-40 transition ${
              tvState.inputLocked
                ? "bg-amber-500/15 border-amber-500/40 text-amber-200"
                : "bg-remote-surface border-remote-border text-zinc-200"
            }`}
          >
            <MousePointer2 className="h-3.5 w-3.5 text-blue-400" />
            <span className="truncate">
              {tvState.inputLocked ? "Touchpad (Travado)" : "Touchpad & PC"}
            </span>
          </button>
        </div>

        {/* 6 Stream Shortcuts */}
        <StreamShortcuts
          activeStream={tvState.activeStream}
          onOpenStream={handleOpenStream}
          disabled={controlsDisabled}
        />
      </div>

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

      {/* Confirmation modal for HOME */}
      {confirmHomeOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setConfirmHomeOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="flex items-center gap-2 text-blue-300">
              <Home className="h-5 w-5" />
              <h3 className="text-base font-semibold text-white">
                Voltar para o Início?
              </h3>
            </div>
            <p className="mt-2 text-xs leading-relaxed text-zinc-400">
              Isso fechará o streaming atual na TV e voltará para a tela inicial.
            </p>
            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={() => setConfirmHomeOpen(false)}
                className="rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 active:scale-95 transition"
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => {
                  sendAction("HOME");
                  setConfirmHomeOpen(false);
                }}
                className="rounded-xl bg-blue-600 py-2.5 text-xs font-semibold text-white hover:bg-blue-500 active:scale-95 transition"
              >
                Ir para Início
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Brightness Modal: drag slider to set screen brightness 0-100 */}
      {brightnessOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={handleCloseBrightness}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="mb-1 flex items-center justify-between">
              <div className="flex items-center gap-2">
                <Sun className="h-5 w-5 text-amber-300" />
                <h3 className="text-base font-semibold text-white">
                  Brilho da Tela
                </h3>
              </div>
              <button
                type="button"
                onClick={handleCloseBrightness}
                aria-label="Fechar"
                className="flex h-7 w-7 items-center justify-center rounded-full bg-remote-elevated text-zinc-400 hover:text-white active:scale-95 transition"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="mt-1 flex items-end justify-center gap-2">
              <span className="flex h-12 w-12 items-center justify-center rounded-full bg-amber-500/15 border border-amber-400/40">
                <Sun className="h-6 w-6 text-amber-300" />
              </span>
              <span className="text-3xl font-bold tabular-nums text-white">
                {brightnessValue}
                <span className="text-base font-medium text-zinc-400">%</span>
              </span>
            </div>

            {tvState.monitors && tvState.monitors.length > 0 && (
              <div className="mt-4 space-y-1.5">
                <p className="text-[10px] font-semibold uppercase tracking-wider text-zinc-500">
                  Monitor
                </p>
                {tvState.monitors.map((m) => {
                  const selected = m.index === selectedMonitorIndex;
                  return (
                    <button
                      key={m.index}
                      type="button"
                      disabled={controlsDisabled}
                      onClick={() => handleSelectMonitor(m)}
                      className={`flex w-full items-center gap-2 rounded-xl border px-3 py-2 text-left active:scale-[0.98] disabled:opacity-40 transition ${
                        selected
                          ? "bg-amber-500/15 border-amber-400/50 text-amber-100"
                          : "bg-remote-elevated border-remote-border text-zinc-300"
                      }`}
                    >
                      <Monitor
                        className={`h-4 w-4 shrink-0 ${selected ? "text-amber-300" : "text-zinc-400"}`}
                      />
                      <span className="min-w-0 flex-1 truncate text-xs font-medium">
                        {m.name}
                      </span>
                      {m.isPrimary && (
                        <span className="shrink-0 rounded-md bg-remote-surface border border-remote-border px-1.5 py-0.5 text-[9px] font-semibold uppercase tracking-wide text-zinc-400">
                          Principal
                        </span>
                      )}
                      <span className="shrink-0 text-xs tabular-nums text-zinc-400">
                        {m.brightness}%
                      </span>
                    </button>
                  );
                })}
              </div>
            )}

            <div className="mt-4 flex items-center gap-2.5">
              <SunDim className="h-4 w-4 shrink-0 text-zinc-500" />
              <input
                type="range"
                min={0}
                max={100}
                step={1}
                value={brightnessValue}
                disabled={controlsDisabled}
                aria-label="Brilho da tela"
                onChange={(e) =>
                  handleBrightnessChange(Number(e.target.value))
                }
                onPointerUp={handleBrightnessCommit}
                onBlur={handleBrightnessCommit}
                className="brightness-slider w-full disabled:opacity-40"
                style={{
                  background: `linear-gradient(to right, #f59e0b 0%, #f59e0b ${brightnessValue}%, #27272a ${brightnessValue}%, #27272a 100%)`,
                }}
              />
              <Sun className="h-5 w-5 shrink-0 text-amber-300" />
            </div>

            <div className="mt-1 flex justify-between px-6 text-[10px] tabular-nums text-zinc-500">
              <span>0%</span>
              <span>100%</span>
            </div>

            <p className="mt-3 text-center text-[11px] leading-relaxed text-zinc-400">
              Arraste a barra para ajustar o brilho da tela da TV.
            </p>

            <button
              type="button"
              onClick={handleCloseBrightness}
              className="mt-4 w-full rounded-xl bg-remote-elevated border border-remote-border py-2.5 text-xs font-medium text-zinc-200 hover:bg-zinc-800 active:scale-95 transition"
            >
              Fechar
            </button>
          </div>
        </div>
      )}

      {/* Episodes Modal: modo de navegação de episódios no celular */}
      {episodesOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/80 px-5 backdrop-blur-sm"
          onClick={handleCloseEpisodes}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="mb-2 flex items-center justify-between">
              <div className="flex items-center gap-2">
                <ListVideo className="h-5 w-5 text-sky-400" />
                <h3 className="text-base font-semibold text-white">Episódios</h3>
              </div>
              <button
                type="button"
                onClick={handleCloseEpisodes}
                aria-label="Fechar episódios"
                className="flex h-7 w-7 items-center justify-center rounded-full bg-remote-elevated text-zinc-400 hover:text-white active:scale-95 transition"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="mb-3 text-xs text-zinc-400">
              Lista de episódios da série em reprodução na TV.
            </div>

            {/* Episode list area (placeholder — desktop opens the panel on the TV player) */}
            <div className="space-y-2">
              <div className="flex items-center justify-between px-3 py-2 rounded-xl bg-remote-elevated border border-remote-border text-xs text-zinc-300">
                <span>Série atual</span>
                <span className="font-medium">{tvState.activeStream ?? "—"}</span>
              </div>
              <div className="flex items-center justify-between px-3 py-2 rounded-xl bg-remote-surface/50 border border-remote-border text-xs text-zinc-500">
                <span>Próximo episódio</span>
                <span className="font-medium">S01E02</span>
              </div>
            </div>

            <p className="mt-3 text-center text-[11px] leading-relaxed text-zinc-500">
              O painel de episódios foi aberto na TV. Use as setas do controle
              para navegar na lista.
            </p>

            <div className="mt-4 grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={handleRefreshEpisodes}
                className="flex h-9 items-center justify-center gap-1 rounded-xl border px-1.5 text-[11px] font-medium text-sky-300 border-sky-400/50 active:scale-95 transition"
              >
                <RefreshCw className="h-3.5 w-3.5 shrink-0" />
                <span className="truncate">Atualizar</span>
              </button>
              <button
                type="button"
                onClick={handleCloseEpisodes}
                className="flex h-9 items-center justify-center gap-1 rounded-xl bg-rose-600 px-1.5 text-[11px] font-medium text-white hover:bg-rose-500 active:scale-95 transition"
              >
                <Clock className="h-3.5 w-3.5 shrink-0" />
                <span className="truncate">Voltar ao player</span>
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Locked Server Settings Modal */}
      {settingsOpen && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 px-5 backdrop-blur-sm"
          onClick={() => setSettingsOpen(false)}
        >
          <div
            className="w-full max-w-xs rounded-2xl bg-remote-surface border border-remote-border p-5 shadow-2xl"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="mb-3 flex items-center justify-between">
              <div className="flex items-center gap-2">
                <ShieldCheck className="h-4 w-4 text-blue-400" />
                <h3 className="text-sm font-semibold text-white">
                  Configurações do Servidor
                </h3>
              </div>
              <button
                type="button"
                onClick={() => setSettingsOpen(false)}
                aria-label="Fechar"
                className="flex h-7 w-7 items-center justify-center rounded-full bg-remote-elevated text-zinc-400 hover:text-white active:scale-95 transition"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <label className="mb-1.5 flex items-center justify-between text-xs text-zinc-400">
              <span>URL do Relay WebSocket</span>
              <span className="inline-flex items-center gap-1 rounded-md bg-amber-500/15 border border-amber-500/30 px-1.5 py-0.5 text-[10px] font-semibold text-amber-300">
                <Lock className="h-2.5 w-2.5" />
                Bloqueado
              </span>
            </label>
            <div className="relative">
              <input
                type="url"
                value={OFFICIAL_RELAY_URL}
                readOnly
                disabled
                className="w-full cursor-not-allowed rounded-xl bg-remote-bg/80 border border-remote-border px-3 py-2.5 pr-9 text-xs text-zinc-400 opacity-85"
              />
              <Lock className="pointer-events-none absolute right-3 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-zinc-500" />
            </div>

            <p className="mt-2.5 text-[11px] leading-relaxed text-zinc-400">
              O endereço do servidor oficial é fixo e bloqueado para evitar
              falhas de conexão.
            </p>

            <div className="mt-4 flex justify-end">
              <button
                type="button"
                onClick={() => setSettingsOpen(false)}
                className="w-full rounded-xl bg-remote-elevated border border-remote-border py-2 text-xs font-medium text-zinc-200 hover:bg-zinc-800 active:scale-95 transition"
              >
                Fechar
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
        <div className="flex h-[100dvh] items-center justify-center bg-remote-bg text-zinc-500 text-xs">
          Carregando controle...
        </div>
      }
    >
      <ControleContent />
    </Suspense>
  );
}
