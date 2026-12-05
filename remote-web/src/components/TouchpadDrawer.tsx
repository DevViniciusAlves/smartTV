"use client";

import React, { useRef } from "react";
import { X, MousePointer2, Lock, Unlock } from "lucide-react";

interface TouchpadDrawerProps {
  open: boolean;
  inputLocked: boolean;
  onClose: () => void;
  onMouseMove: (dx: number, dy: number) => void;
  onMouseClick: (button: "left" | "right") => void;
  onToggleInputLock: () => void;
}

const SENSITIVITY = 1.65;

export function TouchpadDrawer({
  open,
  inputLocked,
  onClose,
  onMouseMove,
  onMouseClick,
  onToggleInputLock,
}: TouchpadDrawerProps) {
  const lastPosRef = useRef<{ x: number; y: number } | null>(null);
  const movedRef = useRef(false);

  if (!open) return null;

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    e.currentTarget.setPointerCapture(e.pointerId);
    lastPosRef.current = { x: e.clientX, y: e.clientY };
    movedRef.current = false;
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!lastPosRef.current) return;
    const rawDx = e.clientX - lastPosRef.current.x;
    const rawDy = e.clientY - lastPosRef.current.y;
    if (Math.abs(rawDx) > 1.5 || Math.abs(rawDy) > 1.5) {
      movedRef.current = true;
      lastPosRef.current = { x: e.clientX, y: e.clientY };
      onMouseMove(
        Math.round(rawDx * SENSITIVITY),
        Math.round(rawDy * SENSITIVITY)
      );
    }
  };

  const handlePointerUp = () => {
    if (lastPosRef.current && !movedRef.current) {
      onMouseClick("left");
    }
    lastPosRef.current = null;
    movedRef.current = false;
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/70 backdrop-blur-sm"
      onClick={onClose}
    >
      <div
        className="w-full max-w-md rounded-t-3xl bg-remote-surface border-t border-x border-remote-border p-5 pb-8 shadow-2xl select-none"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="mb-4 flex items-center justify-between">
          <div className="flex items-center gap-2 text-zinc-100">
            <MousePointer2 className="h-5 w-5 text-blue-400" />
            <h2 className="text-base font-semibold">Touchpad & Controle PC</h2>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label="Fechar touchpad"
            className="flex h-8 w-8 items-center justify-center rounded-full bg-remote-elevated text-zinc-400 hover:text-white active:scale-95 transition"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {/* Mini-Touchpad Surface */}
        <div
          onPointerDown={handlePointerDown}
          onPointerMove={handlePointerMove}
          onPointerUp={handlePointerUp}
          onPointerCancel={() => {
            lastPosRef.current = null;
          }}
          style={{ touchAction: "none" }}
          className="flex h-44 w-full flex-col items-center justify-center rounded-2xl bg-remote-bg border border-remote-border text-zinc-500 shadow-inner active:border-blue-500/40 transition"
        >
          <MousePointer2 className="h-6 w-6 opacity-40" />
          <span className="mt-2 text-xs font-medium opacity-60">
            Deslize para mover · Toque para clicar
          </span>
        </div>

        {/* Left / Right click buttons */}
        <div className="mt-2.5 grid grid-cols-2 gap-2.5">
          <button
            type="button"
            onPointerDown={(e) => {
              e.preventDefault();
              onMouseClick("left");
            }}
            className="flex h-11 items-center justify-center rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 active:scale-95 transition"
          >
            Clique Esquerdo
          </button>
          <button
            type="button"
            onPointerDown={(e) => {
              e.preventDefault();
              onMouseClick("right");
            }}
            className="flex h-11 items-center justify-center rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 active:scale-95 transition"
          >
            Clique Direito
          </button>
        </div>

        {/* Prominent PC Input Lock Toggle */}
        <div className="mt-4 border-t border-remote-border pt-4">
          <button
            type="button"
            onClick={onToggleInputLock}
            className={`flex w-full items-center justify-center gap-2.5 rounded-2xl border py-3.5 px-4 text-sm font-semibold shadow-tactile active:scale-[0.98] transition ${
              inputLocked
                ? "bg-amber-500/20 border-amber-500/50 text-amber-200"
                : "bg-remote-elevated border-remote-border text-zinc-100 hover:border-zinc-600"
            }`}
          >
            {inputLocked ? (
              <>
                <Unlock className="h-5 w-5 text-amber-300" />
                <span>Liberar Teclado e Mouse do PC</span>
              </>
            ) : (
              <>
                <Lock className="h-5 w-5 text-zinc-300" />
                <span>Travar Teclado e Mouse do PC</span>
              </>
            )}
          </button>
          <p className="mt-2 text-center text-[11px] text-zinc-500">
            Estado atual:{" "}
            <strong className={inputLocked ? "text-amber-300" : "text-zinc-300"}>
              {inputLocked ? "Travado (somente controle remoto)" : "Liberado"}
            </strong>
          </p>
        </div>
      </div>
    </div>
  );
}
