// SmartTV Spatial Navigation Engine v8 for Streaming Web Apps (Netflix, Prime Video, Disney+, Max, Kick)
(function () {
  if (window.__smartTvSpatialNav && window.__smartTvSpatialNav.v === 8) return;

  const FC = 'smarttv-dpad-focus';
  const SID = 'smarttv-spatial-nav-style';
  let cur = null;

  function inj() {
    if (document.getElementById(SID)) return;
    const s = document.createElement('style');
    s.id = SID;
    s.textContent =
      '.' + FC + '{outline:3.5px solid #38BDF8!important;outline-offset:3px!important;' +
      'box-shadow:0 0 0 5px rgba(56,189,248,.38),0 0 24px rgba(56,189,248,.75)!important;' +
      'border-radius:10px!important;z-index:99999!important;transition:box-shadow .12s ease!important;}' +
      '*:focus:not(input):not(textarea):not(.' + FC + '){outline:none!important;}';
    (document.head || document.documentElement).appendChild(s);
  }

  function clearAllFocusClasses(exceptEl) {
    try {
      const prevs = document.querySelectorAll('.' + FC);
      for (const el of prevs) {
        if (el !== exceptEl) el.classList.remove(FC);
      }
    } catch (_) {}
  }

  function isJunkLink(e) {
    if (e.tagName !== 'A') return false;
    if (e.closest('header,nav,[role=navigation]')) return false;
    if (e.querySelector('img,svg,picture,video')) return false;
    if (e.closest('.previewModal--tags,[data-uia*=tags],.tag-item,.evidence-tags,footer,.member-footer')) return true;
    const st = getComputedStyle(e);
    const r = e.getBoundingClientRect();
    return st.display === 'inline' || r.height < 24;
  }

  function isVisible(e) {
    if (!e || !e.isConnected) return false;
    if (isJunkLink(e)) return false;
    const st = getComputedStyle(e);
    if (st.display === 'none' || st.visibility === 'hidden' || parseFloat(st.opacity) < 0.08 || st.pointerEvents === 'none') {
      return false;
    }
    const r = e.getBoundingClientRect();
    if (r.width < 20 || r.height < 20) return false;
    // Only elements actually visible on screen (prevents breaking transform carousels like Netflix)
    if (r.right <= 12 || r.left >= innerWidth - 12) return false;
    if (r.bottom <= -120 || r.top >= innerHeight + 200) return false;
    return true;
  }

  function getScope() {
    const sels = '[role=dialog],[aria-modal=true],.previewModal--wrapper,.previewModal--container,.detail-modal,[data-testid=modal],[data-uia=previewModal],[data-uia*="episode-list" i],[data-uia*="episodes-modal" i],.watch-video--episodes-container,[data-testid*="episode-list" i],[class*="EpisodeList" i]';
    const ms = Array.from(document.querySelectorAll(sels)).filter((m) => {
      if (!m.isConnected) return false;
      const st = getComputedStyle(m);
      if (st.display === 'none' || st.visibility === 'hidden' || parseFloat(st.opacity) < 0.08) return false;
      const r = m.getBoundingClientRect();
      return r.width > 260 && r.height > 200;
    });
    if (ms.length) {
      let best = ms[0], bestArea = -1;
      for (const m of ms) {
        const r = m.getBoundingClientRect();
        const area = Math.min(r.width, innerWidth) * Math.min(r.height, innerHeight);
        if (area > bestArea) { bestArea = area; best = m; }
      }
      return best;
    }
    const closeBtn = document.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],[data-testid*=close i]');
    if (closeBtn && isVisible(closeBtn)) {
      let p = closeBtn.parentElement;
      while (p && p !== document.body && p !== document.documentElement) {
        const r = p.getBoundingClientRect();
        if (r.width >= innerWidth * 0.35 && r.height >= innerHeight * 0.4 && r.width < innerWidth * 0.98) {
          const st = getComputedStyle(p);
          if (st.position === 'fixed' || st.position === 'absolute') return p;
        }
        if (r.width >= innerWidth * 0.98) break;
        p = p.parentElement;
      }
    }
    return document;
  }

  function getScrollable(startEl, vertical) {
    let p = startEl;
    while (p && p !== document.body && p !== document.documentElement) {
      const st = getComputedStyle(p);
      if (vertical && (st.overflowY === 'auto' || st.overflowY === 'scroll') && p.scrollHeight > p.clientHeight + 16) {
        return p;
      }
      if (!vertical && p.scrollWidth > p.clientWidth + 16 && (st.overflowX === 'auto' || st.overflowX === 'scroll' || st.overflowX === 'overlay')) {
        return p;
      }
      p = p.parentElement;
    }
    return window;
  }

  function getFocusable() {
    const sc = getScope();
    const sel = [
      'button:not([disabled])',
      '[role=button]:not([aria-disabled=true])',
      'a[href]',
      'input:not([disabled]):not([type=hidden])',
      'textarea:not([disabled])',
      'select:not([disabled])',
      '.slider-item a',
      '.title-card-container a',
      '.title-card a',
      '[data-testid*=card]',
      '[data-testid*=tile]',
      '[data-testid*=set-item]',
      '.titleCardList--container',
      '.episodeSelector-container .titleCard-imageWrapper',
      '[data-uia*=episode i] a',
      '[data-uia*=episode-item i]',
      '[class*=episode i] a',
      '[class*=episode-row i]',
      '[tabindex="0"]'
    ].join(',');
    const raw = Array.from(sc.querySelectorAll(sel)).filter(isVisible);
    const out = [];
    for (const e of raw) {
      const r = e.getBoundingClientRect();
      if (r.width > innerWidth * 0.96 && r.height > innerHeight * 0.96) continue;
      const cls = (e.className && typeof e.className === 'string') ? e.className : '';
      if (/handleNext|handlePrev/i.test(cls)) continue;
      const dup = out.some((o) => {
        const or = o.getBoundingClientRect();
        const ix = Math.max(0, Math.min(r.right, or.right) - Math.max(r.left, or.left));
        const iy = Math.max(0, Math.min(r.bottom, or.bottom) - Math.max(r.top, or.top));
        const minArea = Math.min(r.width * r.height, or.width * or.height);
        return minArea > 0 && (ix * iy) / minArea > 0.55;
      });
      if (!dup) out.push(e);
    }
    return out;
  }

  function setFocus(e) {
    if (!e) return;
    inj();
    clearAllFocusClasses(e);
    cur = e;
    cur.classList.add(FC);

    if (document.activeElement && document.activeElement !== cur && document.activeElement !== document.body) {
      try { document.activeElement.blur(); } catch (_) {}
    }
    try { cur.focus({ preventScroll: true }); } catch (_) {}

    // Scroll vertically ONLY if element is near/outside vertical viewport.
    // Never force horizontal inline:center scroll (breaks Netflix transform sliders).
    const r = cur.getBoundingClientRect();
    if (r.top < 70 || r.bottom > innerHeight - 50) {
      try {
        cur.scrollIntoView({ behavior: 'smooth', block: 'center', inline: 'nearest' });
      } catch (_) {
        try { cur.scrollIntoView({ block: 'nearest', inline: 'nearest' }); } catch (__) {}
      }
    }
  }

  function ensureFocus() {
    const sc = getScope();
    if (cur && isVisible(cur) && (sc === document || sc.contains(cur))) {
      clearAllFocusClasses(cur);
      if (!cur.classList.contains(FC)) cur.classList.add(FC);
      const cr = cur.getBoundingClientRect();
      if (cr.bottom > 0 && cr.top < innerHeight && cr.right > 0 && cr.left < innerWidth) return cur;
    }
    const c = getFocusable();
    if (!c.length) return null;
    const pri = c.find((e) => /continuar|assistir|play|reproduzir/i.test((e.innerText || e.getAttribute('aria-label') || '')));
    setFocus(pri || c[0]);
    return pri || c[0];
  }

  function edgeDist(cr, r, dir) {
    const cx = cr.left + cr.width / 2, cy = cr.top + cr.height / 2;
    const ex = r.left + r.width / 2, ey = r.top + r.height / 2;
    if (dir === 'RIGHT') {
      if (ex <= cx + 10) return null;
      const gap = r.left - cr.right;
      const yOverlap = Math.min(cr.bottom, r.bottom) - Math.max(cr.top, r.top);
      const maxH = Math.max(cr.height, r.height);
      const sameBand = yOverlap > Math.min(cr.height, r.height) * 0.25 || Math.abs(ey - cy) <= maxH * 0.55;
      const perp = yOverlap > 0 ? Math.abs(ey - cy) * 0.25 : Math.min(Math.abs(r.top - cr.bottom), Math.abs(cr.top - r.bottom));
      return { primary: Math.max(0, gap >= -16 ? gap : ex - cx), perp, sameBand };
    }
    if (dir === 'LEFT') {
      if (ex >= cx - 10) return null;
      const gap = cr.left - r.right;
      const yOverlap = Math.min(cr.bottom, r.bottom) - Math.max(cr.top, r.top);
      const maxH = Math.max(cr.height, r.height);
      const sameBand = yOverlap > Math.min(cr.height, r.height) * 0.25 || Math.abs(ey - cy) <= maxH * 0.55;
      const perp = yOverlap > 0 ? Math.abs(ey - cy) * 0.25 : Math.min(Math.abs(r.top - cr.bottom), Math.abs(cr.top - r.bottom));
      return { primary: Math.max(0, gap >= -16 ? gap : cx - ex), perp, sameBand };
    }
    if (dir === 'DOWN') {
      if (ey <= cy + 10) return null;
      const gap = r.top - cr.bottom;
      const xOverlap = Math.min(cr.right, r.right) - Math.max(cr.left, r.left);
      const maxW = Math.max(cr.width, r.width);
      const sameBand = xOverlap > 0 || Math.abs(ex - cx) <= maxW * 0.6;
      const perp = xOverlap > 0 ? Math.abs(ex - cx) * 0.3 : Math.min(Math.abs(r.left - cr.right), Math.abs(cr.left - r.right));
      return { primary: Math.max(0, gap >= -16 ? gap : ey - cy), perp, sameBand };
    }
    if (dir === 'UP') {
      if (ey >= cy - 10) return null;
      const gap = cr.top - r.bottom;
      const xOverlap = Math.min(cr.right, r.right) - Math.max(cr.left, r.left);
      const maxW = Math.max(cr.width, r.width);
      const sameBand = xOverlap > 0 || Math.abs(ex - cx) <= maxW * 0.6;
      const perp = xOverlap > 0 ? Math.abs(ex - cx) * 0.3 : Math.min(Math.abs(r.left - cr.right), Math.abs(cr.left - r.right));
      return { primary: Math.max(0, gap >= -16 ? gap : cy - ey), perp, sameBand };
    }
    return null;
  }

  function triggerCarouselButton(currentEl, dir) {
    const isRight = dir === 'RIGHT';
    const sel = isRight
      ? '.handleNext,[data-uia*="next" i],[data-testid*="next" i],[data-testid*="right" i],button[aria-label*="próximo" i],button[aria-label*="next" i],button[aria-label*="mais títulos" i],button[aria-label*="see more" i]'
      : '.handlePrev,[data-uia*="prev" i],[data-testid*="prev" i],[data-testid*="left" i],button[aria-label*="anterior" i],button[aria-label*="prev" i]';

    let p = currentEl.parentElement;
    for (let depth = 0; depth < 8 && p && p !== document.body; depth++) {
      const btn = p.querySelector(sel);
      if (btn && btn !== currentEl) {
        const br = btn.getBoundingClientRect();
        if (br.width > 0 && br.height > 0) {
          const rowTop = currentEl.getBoundingClientRect().top;
          try { btn.click(); } catch (_) {}
          // After carousel slides, focus the first newly revealed visible card in the same row
          setTimeout(() => {
            try {
              const items = getFocusable().filter((el) => Math.abs(el.getBoundingClientRect().top - rowTop) < 90);
              if (items.length) {
                items.sort((a, b) => a.getBoundingClientRect().left - b.getBoundingClientRect().left);
                setFocus(isRight ? items[0] : items[items.length - 1]);
              }
            } catch (_) {}
          }, 380);
          return true;
        }
      }
      p = p.parentElement;
    }
    return false;
  }

  function move(dir) {
    const c = ensureFocus();
    if (!c) return false;
    const cr = c.getBoundingClientRect();
    const isHoriz = dir === 'LEFT' || dir === 'RIGHT';
    const items = getFocusable();

    let bestSame = null, bestSameScore = Infinity;
    let bestAny = null, bestAnyScore = Infinity;

    for (const e of items) {
      if (e === c) continue;
      const r = e.getBoundingClientRect();
      const d = edgeDist(cr, r, dir);
      if (!d) continue;
      const score = d.primary + d.perp * (isHoriz ? 4.5 : 2.2);
      if (d.sameBand && score < bestSameScore) {
        bestSameScore = score;
        bestSame = e;
      }
      if (score < bestAnyScore) {
        bestAnyScore = score;
        bestAny = e;
      }
    }

    const chosen = isHoriz ? bestSame : (bestSame || bestAny);
    if (chosen) {
      setFocus(chosen);
      return true;
    }

    const vert = !isHoriz;
    const scroller = getScrollable(c, vert);
    if (vert) {
      const delta = (dir === 'DOWN' ? 1 : -1) * Math.round(innerHeight * 0.45);
      if (scroller === window) window.scrollBy({ top: delta, behavior: 'smooth' });
      else scroller.scrollBy({ top: delta, behavior: 'smooth' });
      return true;
    } else {
      if (scroller !== window) {
        const before = scroller.scrollLeft;
        const delta = (dir === 'RIGHT' ? 1 : -1) * Math.round(scroller.clientWidth * 0.65);
        scroller.scrollBy({ left: delta, behavior: 'smooth' });
        if (scroller.scrollLeft !== before) return true;
      }
      if (triggerCarouselButton(c, dir)) {
        return true;
      }
    }
    return false;
  }

  function getClickPoint() {
    const e = ensureFocus();
    if (!e) return null;
    const r = e.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return null;
    return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2), tag: e.tagName };
  }

  function activationFingerprint() {
    let v = '', best = null, bs = -1;
    for (const el of document.querySelectorAll('video')) {
      const r = el.getBoundingClientRect(), a = Math.max(0, r.width * r.height);
      if (a > bs) { bs = a; best = el; }
    }
    if (best) v = (best.paused ? 'p' : 'r') + Math.floor(best.currentTime || 0);
    const dialogs = document.querySelectorAll('[role="dialog"],[aria-modal="true"]').length;
    return location.href + '|' + document.title + '|' + dialogs + '|' + v;
  }

  function beginActivate() {
    const e = ensureFocus();
    if (!e) return null;
    const r = e.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return null;
    return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2), tag: e.tagName, fp: activationFingerprint() };
  }

  function activationChanged(fp) {
    if (!cur || !cur.isConnected || !isVisible(cur)) return true;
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
    if (e.tagName === 'A' && e.href) { try { e.click(); } catch (_) {} }
    return true;
  }

  function isInDialogScope() {
    return getScope() !== document;
  }

  function ok() {
    const e = ensureFocus();
    if (!e) return false;
    e.click();
    setTimeout(() => ensureFocus(), 320);
    return true;
  }

  function back() {
    const sc = getScope();
    if (sc !== document) {
      const closeBtn = sc.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],.previewModal-close,[data-uia=previewModal-closebtn],[data-testid=close-button]');
      if (closeBtn) {
        const o = { bubbles: true, cancelable: true, composed: true };
        try { closeBtn.dispatchEvent(new PointerEvent('pointerdown', { ...o, pointerType: 'mouse', button: 0, buttons: 1 })); } catch (_) {}
        try { closeBtn.dispatchEvent(new MouseEvent('mousedown', { ...o, button: 0, buttons: 1 })); } catch (_) {}
        try { closeBtn.dispatchEvent(new PointerEvent('pointerup', { ...o, pointerType: 'mouse', button: 0, buttons: 0 })); } catch (_) {}
        try { closeBtn.dispatchEvent(new MouseEvent('mouseup', { ...o, button: 0, buttons: 0 })); } catch (_) {}
        try { closeBtn.dispatchEvent(new MouseEvent('click', { ...o, button: 0, buttons: 0 })); } catch (_) {}
        try { closeBtn.click(); } catch (_) {}
        setTimeout(() => ensureFocus(), 300);
        return true;
      }
    }
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', code: 'Escape', keyCode: 27, bubbles: true }));
    if (history.length > 1) { history.back(); return true; }
    return false;
  }

  function inputText(t) {
    const a = document.activeElement;
    if (a && (a.tagName === 'INPUT' || a.tagName === 'TEXTAREA')) {
      a.value = (a.value || '') + t;
      a.dispatchEvent(new Event('input', { bubbles: true }));
      return true;
    }
    return false;
  }

  function backspace() {
    const a = document.activeElement;
    if (a && (a.tagName === 'INPUT' || a.tagName === 'TEXTAREA')) {
      a.value = (a.value || '').slice(0, -1);
      a.dispatchEvent(new Event('input', { bubbles: true }));
      return true;
    }
    return false;
  }

  function enter() { return ok(); }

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
              clearAllFocusClasses(null);
              cur = null;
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
    const btn = sc.querySelector('button[aria-label*=close i],button[aria-label*=fechar i],[role=button][aria-label*=close i],[data-uia*=close i],[data-testid*=close i],.previewModal-close');
    if (!btn) return null;
    const r = btn.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0 || r.bottom <= 0 || r.top >= innerHeight || r.right <= 0 || r.left >= innerWidth) return null;
    return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) };
  }

  window.__smartTvSpatialNav = {
    v: 8,
    move,
    ok,
    getClickPoint,
    back,
    inputText,
    backspace,
    enter,
    ensureFocus,
    beginActivate,
    activationChanged,
    fallbackActivate,
    isInDialogScope,
    findClosePoint
  };
})();
