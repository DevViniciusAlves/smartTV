// SmartTV Media Player Hooks (Play/Pause, Rewind -10s, Forward +10s, Fullscreen,
// Skip Intro / Next Episode / Episodes selector detection)
(function () {
  if (window.__smartTvPlayer && window.__smartTvPlayer.v === 3) return;

  function findActiveVideo() {
    const videos = Array.from(document.querySelectorAll('video'));
    if (videos.length === 0) return null;
    let best = null;
    let bestScore = -1;
    for (const v of videos) {
      const r = v.getBoundingClientRect();
      if (r.width <= 0 || r.height <= 0) continue;
      const area = r.width * r.height;
      const playingBonus = !v.paused && v.readyState >= 2 ? 1000000 : 0;
      const unmutedBonus = !v.muted && v.volume > 0 ? 500000 : 0;
      const score = area + playingBonus + unmutedBonus;
      if (score > bestScore) {
        bestScore = score;
        best = v;
      }
    }
    return best;
  }

  // True ONLY inside a real media player (not browse-page hero previews or
  // trailer billboards, so D-pad LEFT/RIGHT never gets hijacked on catalog screens).
  function isPlayerActive() {
    const v = findActiveVideo();
    if (!v) return false;
    const r = v.getBoundingClientRect();
    const coversMost =
      r.width >= window.innerWidth * 0.65 &&
      r.height >= window.innerHeight * 0.55;
    if (!coversMost) return false;

    const path = (location.pathname || '').toLowerCase();
    const isKnownPlayerUrl =
      /\/watch(\/|$|\?)|\/video\/|\/play\/|\/player\//i.test(path);

    if (isKnownPlayerUrl) {
      return v.readyState >= 1;
    }

    // For sites without a dedicated /watch path (e.g. Prime modal player, Kick):
    // require unmuted audio AND ensure we are not on a catalog browse grid.
    if (v.muted || v.volume === 0 || v.readyState < 2) return false;

    const catalogCards = document.querySelectorAll(
      '.title-card, .slider-item, [data-testid*="card"], [data-testid*="tile"]'
    );
    let visibleCards = 0;
    for (const c of catalogCards) {
      const cr = c.getBoundingClientRect();
      if (cr.width > 60 && cr.height > 60 && cr.bottom > 0 && cr.top < window.innerHeight) {
        visibleCards++;
        if (visibleCards >= 6) return false;
      }
    }

    return r.width >= window.innerWidth * 0.78 && r.height >= window.innerHeight * 0.68;
  }

  function playPause() {
    const video = findActiveVideo();
    if (video) {
      if (video.paused) {
        video.play().catch(() => {});
      } else {
        video.pause();
      }
      return true;
    }
    document.dispatchEvent(new KeyboardEvent('keydown', { key: ' ', code: 'Space', keyCode: 32, bubbles: true }));
    return true;
  }

  let lastSeekAt = 0;

  function seek(deltaSeconds) {
    const video = findActiveVideo();
    if (!video || video.seeking) return false;
    const now = Date.now();
    if (now - lastSeekAt < 350) return false;
    lastSeekAt = now;
    if (Number.isFinite(video.currentTime)) {
      const duration = Number.isFinite(video.duration) ? video.duration : Infinity;
      const target = Math.max(0, Math.min(duration, video.currentTime + deltaSeconds));
      video.currentTime = target;
      return true;
    }
    const key = deltaSeconds < 0 ? 'ArrowLeft' : 'ArrowRight';
    const keyCode = deltaSeconds < 0 ? 37 : 39;
    document.dispatchEvent(new KeyboardEvent('keydown', { key, code: key, keyCode, bubbles: true }));
    return true;
  }

  function ensureFullscreen() {
    try {
      if (!document.fullscreenElement) {
        const video = findActiveVideo();
        const target = video || document.documentElement;
        if (target && target.requestFullscreen) {
          target.requestFullscreen().catch(() => {});
        }
      }
    } catch (_) {}
  }

  const ACTION_PATTERNS = {
    skipIntro: /pular\s+(a\s+)?(abertura|introdu[cç][aã]o|intro|recap|resumo)|skip\s+(intro|opening|recap)|saltar\s+(introducci[oó]n|apertura|intro)/i,
    nextEpisode: /pr[oó]ximo\s+(epis[oó]dio|cap[ií]tulo)|epis[oó]dio\s+seguinte|next\s+episode|siguiente\s+(episodio|cap[ií]tulo)|episodio\s+siguiente/i,
    prevEpisode: /ep\.?\s*anterior|anterior\s+(epis[oó]dio|cap[ií]tulo)|epis[oó]dio\s+anterior|cap[ií]tulo\s+anterior|previous\s+(episode|ep)|prior\s+episode|episodio\s+anterior|anterior\s+(episodio|cap[ií]tulo)|cap[ií]tulo\s+previo/i,
    episodes: /(\bepis[oó]dios?\b|\btemporad(a|as)\b|\bcap[ií]tulos?\b|\bseason(s)?\b|\bepisode(s)?\b|lista\s+de\s+epis[oó]dios|selecionar\s+temporada|ver\s+epis[oó]dios)/i
  };

  function isVisibleElement(e) {
    if (!e || !e.isConnected) return false;
    const r = e.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return false;
    const st = getComputedStyle(e);
    return st.display !== 'none' && st.visibility !== 'hidden' && parseFloat(st.opacity) >= 0.08;
  }

  function findActionElement(kind) {
    if (!isPlayerActive() && kind !== 'episodes') return null;

    if (kind === 'episodes') {
      // 1. Platform-specific player episode list buttons (Netflix, Prime, Disney+, Max)
      const directSelectors = [
        '[data-uia="control-episodes"]',
        'button[data-uia*="episodes" i]',
        '[data-testid*="episodes-button" i]',
        '[data-testid*="episode-list" i]',
        '.atvwebplayersdk-episodes-button',
        'button[aria-label*="Episódios" i]',
        'button[aria-label*="Episodios" i]',
        'button[aria-label*="Episodes" i]'
      ];
      for (const sel of directSelectors) {
        try {
          const el = document.querySelector(sel);
          if (el && isVisibleElement(el)) return el;
        } catch (_) {}
      }
    }

    const re = ACTION_PATTERNS[kind];
    if (!re) return null;

    const els = document.querySelectorAll('button, a, [role="button"]');
    for (const el of els) {
      const label = (
        (el.innerText || '') + ' ' +
        (el.getAttribute('aria-label') || '') + ' ' +
        (el.getAttribute('data-uia') || '') + ' ' +
        (el.title || '')
      ).replace(/\s+/g, ' ').trim();

      if (!label) continue;
      // Never confuse "Next/Previous Episode" with the "Episodes" list button
      if (kind === 'episodes' && (ACTION_PATTERNS.nextEpisode.test(label) || ACTION_PATTERNS.prevEpisode.test(label))) continue;
      if (re.test(label) && isVisibleElement(el)) return el;
    }
    return null;
  }

  function findButtonPoint(kind) {
    const el = findActionElement(kind);
    if (!el) return null;
    try { el.scrollIntoView({ behavior: 'instant', block: 'nearest', inline: 'nearest' }); } catch (_) {}
    const r = el.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return null;
    return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) };
  }

  function clickButton(kind) {
    const el = findActionElement(kind);
    if (!el) return false;
    el.click();
    return true;
  }

  window.__smartTvPlayer = {
    v: 3,
    playPause,
    rewind: () => seek(-10),
    forward: () => seek(10),
    seekBy: (deltaSeconds) => seek(deltaSeconds),
    currentTime: () => {
      const v = findActiveVideo();
      return v && Number.isFinite(v.currentTime) ? v.currentTime : -1;
    },
    isSeeking: () => {
      const v = findActiveVideo();
      return !!(v && v.seeking);
    },
    ensureFullscreen,
    isPlayerActive,
    findButtonPoint,
    clickButton
  };
})();
