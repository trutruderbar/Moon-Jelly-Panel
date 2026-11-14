// Prevent YouTube's large offline app-shell copy while retaining ordinary HTTP cache and site data.
(enabled => {
  if (!enabled || !/(^|\.)youtube\.com$/i.test(location.hostname)) return;
  let worker;
  try { worker = navigator.serviceWorker; } catch { return; }
  if (!worker || typeof worker.register !== 'function') return;
  const offlineWorker = value => {
    try { const url = new URL(String(value), location.href); return url.origin === location.origin && url.pathname === '/sw.js'; }
    catch { return false; }
  };
  const register = worker.register.bind(worker);
  worker.register = (url, options) => offlineWorker(url)
    ? Promise.reject(new DOMException('YouTube offline app-shell caching is disabled by the panel setting', 'NotSupportedError'))
    : register(url, options);
  // Unregister the matching worker, leaving all existing caches, downloads, cookies and login storage intact.
  worker.getRegistrations().then(registrations => Promise.all(registrations.filter(registration => {
    const script = registration.active || registration.waiting || registration.installing;
    return script && offlineWorker(script.scriptURL);
  }).map(registration => registration.unregister()))).catch(() => {});
})(__JELLY_REDUCE_YOUTUBE_CACHE__);
