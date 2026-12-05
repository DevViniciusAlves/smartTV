// SmartTV WebView Polish: hide scrollbars, optionally hide cursor, spoof visibilityState
(function () {
  if (window.__smartTvPolish) return;

  // Spoof document.hidden = false and visibilityState = 'visible' so streams never auto-pause
  try {
    Object.defineProperty(document, 'hidden', { get: () => false, configurable: true });
    Object.defineProperty(document, 'visibilityState', { get: () => 'visible', configurable: true });
  } catch (_) {}

  const STYLE_ID = 'smarttv-polish-style';
  function injectPolishStyles() {
    if (document.getElementById(STYLE_ID)) return;
    const style = document.createElement('style');
    style.id = STYLE_ID;
    style.textContent = `
      html, body {
        scrollbar-width: none !important;
        -ms-overflow-style: none !important;
      }
      ::-webkit-scrollbar {
        display: none !important;
        width: 0 !important;
        height: 0 !important;
      }
      html.smarttv-cursor-hidden,
      html.smarttv-cursor-hidden * {
        cursor: none !important;
      }
    `;
    (document.head || document.documentElement).appendChild(style);
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', injectPolishStyles, { once: true });
  } else {
    injectPolishStyles();
  }

  window.__smartTvPolish = {
    setCursorHidden(hidden) {
      injectPolishStyles();
      document.documentElement.classList.toggle('smarttv-cursor-hidden', !!hidden);
    }
  };
})();
