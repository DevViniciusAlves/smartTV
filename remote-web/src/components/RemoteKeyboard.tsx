"use client";

import React, { useState, useRef, useEffect } from "react";
import { X, Send, Delete, CornerDownLeft, Keyboard } from "lucide-react";

interface RemoteKeyboardProps {
  open: boolean;
  onClose: () => void;
  onSendText: (text: string) => void;
  onBackspace: () => void;
  onEnter: () => void;
}

export function RemoteKeyboard({
  open,
  onClose,
  onSendText,
  onBackspace,
  onEnter,
}: RemoteKeyboardProps) {
  const [text, setText] = useState("");
  const inputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    if (open) {
      const t = setTimeout(() => {
        inputRef.current?.focus();
      }, 120);
      return () => clearTimeout(t);
    }
  }, [open]);

  if (!open) return null;

  const handleChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const next = e.target.value;
    if (next.length > text.length && next.startsWith(text)) {
      const added = next.slice(text.length);
      onSendText(added);
    } else if (next.length < text.length && text.startsWith(next)) {
      const removedCount = text.length - next.length;
      for (let i = 0; i < removedCount; i++) {
        onBackspace();
      }
    } else {
      // Fallback for paste/autocorrect replacing text
      for (let i = 0; i < text.length; i++) {
        onBackspace();
      }
      if (next.length > 0) {
        onSendText(next);
      }
    }
    setText(next);
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "Backspace" && text.length === 0) {
      e.preventDefault();
      onBackspace();
    }
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    onEnter();
    setText("");
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-end justify-center bg-black/70 backdrop-blur-sm"
      onClick={onClose}
    >
      <div
        className="w-full max-w-md rounded-t-3xl bg-remote-surface border-t border-x border-remote-border p-5 pb-8 shadow-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="mb-4 flex items-center justify-between">
          <div className="flex items-center gap-2 text-zinc-100">
            <Keyboard className="h-5 w-5 text-blue-400" />
            <h2 className="text-base font-semibold">Teclado da TV</h2>
            <span className="rounded-full bg-emerald-500/15 border border-emerald-500/30 px-2 py-0.5 text-[10px] font-bold text-emerald-400">
              ● AO VIVO
            </span>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label="Fechar teclado"
            className="flex h-8 w-8 items-center justify-center rounded-full bg-remote-elevated text-zinc-400 hover:text-white active:scale-95 transition"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="space-y-3">
          <div className="flex gap-2">
            <input
              ref={inputRef}
              type="text"
              value={text}
              onChange={handleChange}
              onKeyDown={handleKeyDown}
              placeholder="Digite aqui — aparece ao vivo na TV..."
              autoComplete="off"
              autoCorrect="off"
              className="min-w-0 flex-1 rounded-xl bg-remote-bg border border-remote-border px-3.5 py-3 text-sm text-white placeholder:text-zinc-500 focus:border-blue-500 focus:outline-none"
            />
            <button
              type="submit"
              className="flex items-center justify-center gap-1.5 rounded-xl bg-blue-600 px-4 py-3 text-sm font-semibold text-white hover:bg-blue-500 active:scale-95 transition"
            >
              <CornerDownLeft className="h-4 w-4" />
              <span>Enter</span>
            </button>
          </div>

          <div className="grid grid-cols-2 gap-2.5 pt-1">
            <button
              type="button"
              onClick={onBackspace}
              className="flex h-11 items-center justify-center gap-2 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 active:scale-95 transition"
            >
              <Delete className="h-4 w-4" />
              <span>Apagar (Backspace)</span>
            </button>
            <button
              type="button"
              onClick={onEnter}
              className="flex h-11 items-center justify-center gap-2 rounded-xl bg-remote-elevated border border-remote-border text-xs font-medium text-zinc-200 active:scale-95 transition"
            >
              <CornerDownLeft className="h-4 w-4" />
              <span>Confirmar (Enter)</span>
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
