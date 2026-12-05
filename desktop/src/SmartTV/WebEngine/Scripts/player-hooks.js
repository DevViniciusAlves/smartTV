// SmartTV Media Player Hooks (Play/Pause, Rewind -10s, Forward +10s, Fullscreen)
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

  function seek(deltaSeconds) {
    const video = findActiveVideo();
    if (video && Number.isFinite(video.currentTime)) {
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

  window.__smartTvPlayer = {
    playPause,
    rewind: () => seek(-10),
    forward: () => seek(10),
    ensureFullscreen
  };
})();
