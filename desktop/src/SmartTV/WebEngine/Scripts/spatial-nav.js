// SmartTV Spatial Navigation Engine for Streaming Web Apps (Netflix, Prime Video, Disney+, Max)
(function () {
  if (window.__smartTvSpatialNav && window.__smartTvSpatialNav.v === 6) return;

  const FOCUS_CLASS = 'smarttv-dpad-focus';
  const STYLE_ID = 'smarttv-spatial-nav-style';

  function injectStyles() {
    if (document.getElementById(STYLE_ID)) return;
    const style = document.createElement('style');
    style.id = STYLE_ID;
    style.textContent = `
      .${FOCUS_CLASS} {
        outline: 4px solid #38BDF8 !important;
        outline-offset: 4px !important;
        box-shadow: 0 0 0 6px rgba(56, 189, 248, 0.35), 0 0 28px rgba(56, 189, 248, 0.65) !important;
        border-radius: 10px !important;
        transition: transform 140ms ease, box-shadow 140ms ease !important;
        z-index: 99999 !important;
      }
    `;
    (document.head || document.documentElement).appendChild(style);
  }

  let currentEl = null;

  function isVisible(el) {
    if (!el || !el.isConnected) return false;
    const style = window.getComputedStyle(el);
    if (style.display === 'none' || style.visibility === 'hidden' || parseFloat(style.opacity) === 0) {
      return false;
    }
    const rect = el.getBoundingClientRect();
    return rect.width >= 16 && rect.height >= 16;
  }

  function getScope() {
    const sels = '[role="dialog"],[aria-modal="true"],.previewModal--wrapper,.previewModal--container,.detail-modal,[data-testid="modal"]';
    const modals = Array.from(document.querySelectorAll(sels)).filter((m) => {
      if (!m.isConnected) return false;
      const st = window.getComputedStyle(m);
      if (st.display === 'none' || st.visibility === 'hidden' || parseFloat(st.opacity) < 0.08) return false;
      const r = m.getBoundingClientRect();
      return r.width > 260 && r.height > 200;
    });
    if (modals.length) {
      // Nested modal sections share the same classes (wrapper, container,
      // metadata...). The scope must be the OUTERMOST overlay by visible
      // area, never the last nested section in DOM order.
      let best = modals[0];
      let bestArea = -1;
      for (const m of modals) {
        const r = m.getBoundingClientRect();
        const area = Math.min(r.width, window.innerWidth) * Math.min(r.height, window.innerHeight);
        if (area > bestArea) { bestArea = area; best = m; }
      }
      return best;
    }

    const closeBtn = document.querySelector('button[aria-label*="close" i],button[aria-label*="fechar" i],[data-testid*="close" i]');
    if (closeBtn && isVisible(closeBtn)) {
      let p = closeBtn.parentElement;
      while (p && p !== document.body && p !== document.documentElement) {
        const r = p.getBoundingClientRect();
        if (r.width >= window.innerWidth * 0.35 && r.height >= window.innerHeight * 0.4 && r.width < window.innerWidth * 0.98) {
          const st = window.getComputedStyle(p);
          if (st.position === 'fixed' || st.position === 'absolute') return p;
        }
        if (r.width >= window.innerWidth * 0.98) break;
        p = p.parentElement;
      }
    }
    return document;
  }

  function getFocusableElements() {
    const selectors = [
      'a[href]',
      'button:not([disabled])',
      'input:not([disabled]):not([type="hidden"])',
      'textarea:not([disabled])',
      'select:not([disabled])',
      '[role="button"]',
      '[role="link"]',
      '[role="menuitem"]',
      '[role="tab"]',
      '[tabindex]:not([tabindex="-1"])',
      '.title-card a',
      '[data-uia*="episode" i] a',
      '[class*="episode" i] a',
      '[data-testid*="card"]',
      '[data-testid*="tile"]'
    ].join(',');

    const scopeEl = getScope();
    const nodes = Array.from(scopeEl.querySelectorAll(selectors));
    const seen = new Set();
    const result = [];
    for (const el of nodes) {
      if (seen.has(el)) continue;
      if (!isVisible(el)) continue;
      const rect = el.getBoundingClientRect();
      // Ignore tiny or huge full-page wrappers
      if (rect.width > window.innerWidth * 0.95 && rect.height > window.innerHeight * 0.95) continue;
      seen.add(el);
      // Drop near-duplicate nested targets (row container vs inner link in
      // episode lists): overlapping rects make focus bounce between them.
      const overlaps = result.some((o) => {
        const or = o.getBoundingClientRect();
        const ix = Math.max(0, Math.min(rect.right, or.right) - Math.max(rect.left, or.left));
        const iy = Math.max(0, Math.min(rect.bottom, or.bottom) - Math.max(rect.top, or.top));
        const minArea = Math.min(rect.width * rect.height, or.width * or.height);
        return minArea > 0 && (ix * iy) / minArea > 0.6;
      });
      if (!overlaps) result.push(el);
    }
    return result;
  }

  function setFocus(el) {
    if (!el) return;
    if (currentEl && currentEl !== el) {
      currentEl.classList.remove(FOCUS_CLASS);
    }
    currentEl = el;
    injectStyles();
    currentEl.classList.add(FOCUS_CLASS);
    try {
      currentEl.focus({ preventScroll: true });
    } catch (_) {}
    try {
      currentEl.scrollIntoView({ behavior: 'instant', block: 'nearest', inline: 'nearest' });
    } catch (_) {
      try {
        currentEl.scrollIntoView();
      } catch (__) {}
    }
  }

  function ensureFocus() {
    const sc = getScope();
    if (currentEl && isVisible(currentEl) && (sc === document || sc.contains(currentEl))) {
      const cr = currentEl.getBoundingClientRect();
      if (cr.bottom > 0 && cr.top < window.innerHeight && cr.right > 0 && cr.left < window.innerWidth) return currentEl;
    }
    const candidates = getFocusableElements();
    if (candidates.length === 0) return null;

    // Prefer an element near the upper-center of the viewport
    const targetX = window.innerWidth * 0.35;
    const targetY = window.innerHeight * 0.35;
    let best = candidates[0];
    let bestDist = Infinity;
    for (const el of candidates) {
      const r = el.getBoundingClientRect();
      if (r.bottom < 0 || r.top > window.innerHeight) continue;
      const cx = r.left + r.width / 2;
      const cy = r.top + r.height / 2;
      const d = Math.hypot(cx - targetX, cy - targetY);
      if (d < bestDist) {
        bestDist = d;
        best = el;
      }
    }
    setFocus(best);
    return best;
  }

  function move(direction) {
    const current = ensureFocus();
    if (!current) return false;

    const curRect = current.getBoundingClientRect();
    const curCx = curRect.left + curRect.width / 2;
    const curCy = curRect.top + curRect.height / 2;

    const candidates = getFocusableElements();
    let bestEl = null;
    let bestScore = Infinity;

    for (const el of candidates) {
      if (el === current) continue;
      const r = el.getBoundingClientRect();
      const cx = r.left + r.width / 2;
      const cy = r.top + r.height / 2;

      const dx = cx - curCx;
      const dy = cy - curCy;

      let primary = 0;
      let secondary = 0;

      if (direction === 'UP') {
        if (dy >= -8) continue;
        primary = -dy;
        secondary = Math.abs(dx);
      } else if (direction === 'DOWN') {
        if (dy <= 8) continue;
        primary = dy;
        secondary = Math.abs(dx);
      } else if (direction === 'LEFT') {
        if (dx >= -8) continue;
        primary = -dx;
        secondary = Math.abs(dy);
      } else if (direction === 'RIGHT') {
        if (dx <= 8) continue;
        primary = dx;
        secondary = Math.abs(dy);
      } else {
        return false;
      }

      // Penalize elements that are too far off the perpendicular axis
      const score = primary + secondary * 2.4;
      if (score < bestScore) {
        bestScore = score;
        bestEl = el;
      }
    }

    if (bestEl) {
      setFocus(bestEl);
      return true;
    }

    // Fallback: scroll page if no element found in UP/DOWN
    if (direction === 'DOWN') {
      window.scrollBy({ top: window.innerHeight * 0.55, behavior: 'smooth' });
      return true;
    }
    if (direction === 'UP') {
      window.scrollBy({ top: -window.innerHeight * 0.55, behavior: 'smooth' });
      return true;
    }
    return false;
  }

  function ok() {
    const el = ensureFocus();
    if (!el) return false;
    if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') {
      el.focus();
      return true;
    }
    el.click();
    return true;
  }

  function back() {
    // 1. Try to close any visible modal/dialog close button
    const closeSelectors = [
      'button[aria-label*="Close" i]',
      'button[aria-label*="Fechar" i]',
      'button[aria-label*="Back" i]',
      'button[aria-label*="Voltar" i]',
      '[data-testid*="close" i]',
      '[data-uia*="close" i]',
      '[role="button"][aria-label*="close" i]',
      '.previewModal-close'
    ].join(',');

    const closeBtn = document.querySelector(closeSelectors);
    if (closeBtn && isVisible(closeBtn)) {
      const o = { bubbles: true, cancelable: true, composed: true };
      try { closeBtn.dispatchEvent(new PointerEvent('pointerdown', { ...o, pointerType: 'mouse', button: 0, buttons: 1 })); } catch (_) {}
      try { closeBtn.dispatchEvent(new MouseEvent('mousedown', { ...o, button: 0, buttons: 1 })); } catch (_) {}
      try { closeBtn.dispatchEvent(new PointerEvent('pointerup', { ...o, pointerType: 'mouse', button: 0, buttons: 0 })); } catch (_) {}
      try { closeBtn.dispatchEvent(new MouseEvent('mouseup', { ...o, button: 0, buttons: 0 })); } catch (_) {}
      try { closeBtn.dispatchEvent(new MouseEvent('click', { ...o, button: 0, buttons: 0 })); } catch (_) {}
      try { closeBtn.click(); } catch (_) {}
      return true;
    }

    // 2. Dispatch Escape key
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', code: 'Escape', keyCode: 27, bubbles: true }));

    // 3. Navigate back in history if possible
    if (window.history.length > 1) {
      window.history.back();
      return true;
    }
    return false;
  }

  function inputText(text) {
    const active = document.activeElement;
    const target = (active && (active.tagName === 'INPUT' || active.tagName === 'TEXTAREA' || active.isContentEditable))
      ? active
      : document.querySelector('input[type="search"], input[type="text"], input:not([type="hidden"]), textarea');

    if (!target) return false;
    target.focus();
    if (target.isContentEditable) {
      document.execCommand('insertText', false, text);
    } else {
      const proto = target.tagName === 'TEXTAREA'
        ? window.HTMLTextAreaElement.prototype
        : window.HTMLInputElement.prototype;
      const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
      const nextVal = (target.value || '') + text;
      if (setter) setter.call(target, nextVal);
      else target.value = nextVal;
      target.dispatchEvent(new Event('input', { bubbles: true }));
      target.dispatchEvent(new Event('change', { bubbles: true }));
    }
    return true;
  }

  function backspace() {
    const active = document.activeElement;
    if (!active) return false;
    if (active.tagName === 'INPUT' || active.tagName === 'TEXTAREA') {
      const val = active.value || '';
      if (val.length > 0) {
        const proto = active.tagName === 'TEXTAREA'
          ? window.HTMLTextAreaElement.prototype
          : window.HTMLInputElement.prototype;
        const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
        const nextVal = val.slice(0, -1);
        if (setter) setter.call(active, nextVal);
        else active.value = nextVal;
        active.dispatchEvent(new Event('input', { bubbles: true }));
      }
      return true;
    }
    return false;
  }

  function enter() {
    const active = document.activeElement;
    if (active) {
      active.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, bubbles: true }));
      active.dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter', code: 'Enter', keyCode: 13, bubbles: true }));
      if (active.form) {
        try { active.form.requestSubmit(); } catch (_) {}
      }
      return true;
    }
    return ok();
  }

  function getClickPoint() {
    const e = ensureFocus();
    if (!e) return null;
    try { e.scrollIntoView({ behavior: 'instant', block: 'nearest', inline: 'nearest' }); } catch (_) {}
    const r = e.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return null;
    return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2), tag: e.tagName };
  }

  // Fingerprint of "where the user is" used to verify whether an activation
  // (CDP click) actually changed anything before falling back to synthetic
  // events — otherwise a successful click could get fired twice.
  function activationFingerprint() {
    let v = '';
    let best = null;
    let bestArea = -1;
    for (const el of document.querySelectorAll('video')) {
      const r = el.getBoundingClientRect();
      const a = Math.max(0, r.width * r.height);
      if (a > bestArea) { bestArea = a; best = el; }
    }
    if (best) v = (best.paused ? 'p' : 'r') + Math.floor(best.currentTime || 0);
    const dialogs = document.querySelectorAll('[role="dialog"],[aria-modal="true"]').length;
    return location.href + '|' + document.title + '|' + dialogs + '|' + v;
  }

  function beginActivate() {
    const e = ensureFocus();
    if (!e) return null;
    try { e.scrollIntoView({ behavior: 'instant', block: 'nearest', inline: 'nearest' }); } catch (_) {}
    const r = e.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return null;
    return {
      x: Math.round(r.left + r.width / 2),
      y: Math.round(r.top + r.height / 2),
      tag: e.tagName,
      fp: activationFingerprint()
    };
  }

  function activationChanged(fp) {
    if (!currentEl || !currentEl.isConnected || !isVisible(currentEl)) return true;
    return activationFingerprint() !== fp;
  }

  function fallbackActivate() {
    const e = ensureFocus();
    if (!e || !e.isConnected) return false;
    try { e.focus({ preventScroll: true }); } catch (_) {}
    const o = { bubbles: true, cancelable: true, composed: true };
    try { e.dispatchEvent(new PointerEvent('pointerdown', { ...o, pointerType: 'mouse', button: 0, buttons: 1 })); } catch (_) {}
    try { e.dispatchEvent(new MouseEvent('mousedown', { ...o, button: 0, buttons: 1 })); } catch (_) {}
    try { e.dispatchEvent(new PointerEvent('pointerup', { ...o, pointerType: 'mouse', button: 0, buttons: 0 })); } catch (_) {}
    try { e.dispatchEvent(new MouseEvent('mouseup', { ...o, button: 0, buttons: 0 })); } catch (_) {}
    try { e.dispatchEvent(new MouseEvent('click', { ...o, button: 0, buttons: 0 })); } catch (_) {}
    if (e.tagName === 'A' && e.href) {
      try { e.click(); } catch (_) {}
    }
    return true;
  }

  function isInDialogScope() {
    const dialogs = document.querySelectorAll('[role="dialog"],[aria-modal="true"]');
    for (const d of dialogs) {
      if (isVisible(d)) return true;
    }
    return false;
  }

  let lastScopeEl = null;

  function watchScopeChanges() {
    if (window.__smartTvScopeWatch) return;
    lastScopeEl = getScope();
    if (lastScopeEl !== document) {
      setTimeout(() => { try { ensureFocus(); } catch (_) {} }, 300);
    }
    try {
      const obs = new MutationObserver(() => {
        if (window.__smartTvScopeTimer) return;
        window.__smartTvScopeTimer = setTimeout(() => {
          window.__smartTvScopeTimer = null;
          try {
            const sc = getScope();
            if (sc !== lastScopeEl) {
              lastScopeEl = sc;
              currentEl = null;
              ensureFocus();
            }
          } catch (_) {}
        }, 250);
      });
      obs.observe(document.body, { childList: true, subtree: true });
      window.__smartTvScopeWatch = obs;
    } catch (_) {}
  }

  if (document.body) { watchScopeChanges(); }
  else { document.addEventListener('DOMContentLoaded', watchScopeChanges, { once: true }); }

  function findClosePoint() {
    const sc = getScope();
    if (sc === document) return null;
    const btn = sc.querySelector('button[aria-label*="close" i],button[aria-label*="fechar" i],[role="button"][aria-label*="close" i],[data-uia*="close" i],[data-testid*="close" i],.previewModal-close');
    if (!btn) return null;
    const r = btn.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0 || r.bottom <= 0 || r.top >= window.innerHeight || r.right <= 0 || r.left >= window.innerWidth) return null;
    return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) };
  }

  window.__smartTvSpatialNav = {
    v: 6,
    move,
    ok,
    back,
    inputText,
    backspace,
    enter,
    ensureFocus,
    getClickPoint,
    beginActivate,
    activationChanged,
    fallbackActivate,
    isInDialogScope,
    findClosePoint
  };
})();
