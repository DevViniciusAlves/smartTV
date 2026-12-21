// SmartTV Media Player Hooks (Play/Pause, Rewind -10s, Forward +10s, Fullscreen,
// Skip Intro / Next Episode button detection by visible label text)
(function () {
  if (window.__smartTvPlayer) return;

  function findActiveVideo() {
    const videos = Array.from(document.querySelectorAll('video'));
    if (videos.length === 0) return null;
    // Prefer a video that is currently playing or has the largest visible area
    let best = videos[0];
    let bestScore = -1;
    for (const v of videos) {
      const r = v.getBoundingClientRect();
      const area = Math.max(0, r.width * r.height);
      const playingBonus = !v.paused ? 1000000 : 0;
      const score = area + playingBonus;
      if (score > bestScore) {
        bestScore = score;
        best = v;
      }
    }
    return best;
  }

  // True only inside the real player: a large UNMUTED video. Browse-page hero
  // previews and modal trailers are muted, so D-pad arrows keep navigating
  // there instead of seeking. A paused player video still counts.
  function isPlayerActive() {
    const v = findActiveVideo();
    if (!v || v.muted) return false;
    const r = v.getBoundingClientRect();
    return r.width >= window.innerWidth * 0.55 && r.height >= window.innerHeight * 0.45;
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
    // Fallback: Space key
    document.dispatchEvent(new KeyboardEvent('keydown', { key: ' ', code: 'Space', keyCode: 32, bubbles: true }));
    return true;
  }

  let lastSeekAt = 0;

  function seek(deltaSeconds) {
    const video = findActiveVideo();
    // Rapid direct currentTime sets on MSE streams (Netflix) corrupt the
    // buffered range and surface as playback error D7375. Coalesce bursts
    // and never seek while a previous seek is still pending.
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

  // Stream-agnostic label matching (PT/EN/ES) for the overlays every service
  // renders over the player: Netflix, Prime Video, Disney+ and Max.
  const ACTION_PATTERNS = {
    skipIntro: /pular\s+(a\s+)?(abertura|introdu[c?][a?]o|intro)|skip\s+(intro|opening)|saltar\s+(introducci[o?]n|apertura|intro)/i,
    nextEpisode: /pr[o?]ximo\s+(epis[o?]dio|cap[i?]tulo)|epis[o?]dio\s+seguinte|next\s+episode|siguiente\s+(episodio|cap[i?]tulo)|episodio\s+siguiente/i,
    // "Episodes/Seasons" selector (shown on series pages/players). Kept specific to avoid false positives.
    episodes: /(\bepis[o?]dios?\b|\btemporad(a|as)\b|\bcap[i?]tulos?\b|\bseason(s)?\b|\bepisode(s)?\b|lista\s+de\s+epis[o?]dios|selecionar\s+temporada)/i
  };
  function isVisibleElement(e) {
    const r = e.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return false;
    const st = getComputedStyle(e);
    return st.display !== 'none' && st.visibility !== 'hidden' && parseFloat(st.opacity) >= 0.1;
  }

  function findActionElement(kind) {
    // For skip/next we require active playback; for episodes we also allow visible series pages.
    if (kind !== 'episodes' && !isPlayerActive()) return null;
    const re = ACTION_PATTERNS[kind];
    if (!re) return null;
    const els = document.querySelectorAll('button, a, [role="button"]');
    for (const el of els) {
      const label = (((el.innerText || '') + ' ' + (el.getAttribute('aria-label') || '') + ' ' + (el.title || '')).replace(/\s+/g, ' ').trim());
      if (label && re.test(label) && isVisibleElement(el)) return el;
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
