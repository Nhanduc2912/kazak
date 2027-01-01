/**
 * kazak — Background Service Worker (MV3)
 * Handles badge updates, configurable localhost backend port, message routing,
 * and proxies requests to brain-backend to bypass browser Mixed Content (HTTPS -> HTTP)
 * and CORS/CSP restrictions.
 * Every backend fetch includes `X-Kazak-Client: extension` and `X-Kazak-Extension-Version`.
 */

const DEFAULT_BACKEND_PORT = 5000;
const MIN_BACKEND_PORT     = 1024;
const MAX_BACKEND_PORT     = 65535;
const STORAGE_PORT_KEY     = 'backendPort';

let cachedBackendPort = null;

function clampPort(raw) {
  const num = typeof raw === 'string' && raw.trim() !== '' ? Number(raw.trim()) : raw;
  if (typeof num !== 'number' || !Number.isFinite(num)) return DEFAULT_BACKEND_PORT;
  return Math.max(MIN_BACKEND_PORT, Math.min(MAX_BACKEND_PORT, Math.round(num)));
}

function getExtensionVersion() {
  try {
    return chrome.runtime.getManifest()?.version || '3.0.1';
  } catch (_) {
    return '3.0.1';
  }
}

async function getBackendPort() {
  if (typeof cachedBackendPort === 'number') return cachedBackendPort;
  try {
    const stored = await chrome.storage.local.get(STORAGE_PORT_KEY);
    cachedBackendPort = clampPort(stored?.[STORAGE_PORT_KEY]);
  } catch (_) {
    cachedBackendPort = DEFAULT_BACKEND_PORT;
  }
  return cachedBackendPort;
}

async function setBackendPort(rawPort) {
  const port = clampPort(rawPort);
  cachedBackendPort = port;
  try {
    await chrome.storage.local.set({ [STORAGE_PORT_KEY]: port });
  } catch (_) {}
  return port;
}

async function getBackendBase() {
  const port = await getBackendPort();
  return `http://localhost:${port}`;
}

async function backendFetch(path, options = {}) {
  const base = await getBackendBase();
  const headers = Object.assign(
    {
      'X-Kazak-Client': 'extension',
      'X-Kazak-Extension-Version': getExtensionVersion(),
    },
    options.headers || {}
  );
  return fetch(`${base}${path}`, Object.assign({}, options, { headers }));
}

function clearBadge() {
  chrome.action.setBadgeText({ text: '' });
  chrome.action.setBadgeBackgroundColor({ color: '#e11d48' });
}

if (chrome.storage?.onChanged) {
  chrome.storage.onChanged.addListener((changes, areaName) => {
    if (areaName === 'local' && changes?.[STORAGE_PORT_KEY]) {
      cachedBackendPort = clampPort(changes[STORAGE_PORT_KEY].newValue);
    }
  });
}

chrome.runtime.onInstalled.addListener(() => {
  clearBadge();
});

chrome.runtime.onStartup.addListener(() => {
  clearBadge();
});

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (!msg || !msg.type) {
    return false;
  }

  if (msg.type === 'CLEAR_BADGE') {
    clearBadge();
    return false;
  }

  if (msg.type === 'UPDATE_BADGE') {
    const raw = typeof msg.text === 'string' ? msg.text.trim() : '';
    if (!raw) {
      clearBadge();
    } else {
      chrome.action.setBadgeText({ text: raw.length > 5 ? raw.slice(0, 5) : raw });
      chrome.action.setBadgeBackgroundColor({ color: msg.color || '#22c55e' });
    }

    // Forward to popup if it's open
    chrome.runtime.sendMessage({ type: 'ANALYSIS_RESULT', analysis: msg.analysis }).catch(() => {});
    return false;
  }

  if (msg.type === 'FEN_UPDATE') {
    chrome.runtime.sendMessage(msg).catch(() => {});
    return false;
  }

  if (msg.type === 'GET_BACKEND_PORT') {
    (async () => {
      const port = await getBackendPort();
      sendResponse({ ok: true, port });
    })();
    return true;
  }

  if (msg.type === 'SET_BACKEND_PORT') {
    (async () => {
      const port = await setBackendPort(msg.port);
      sendResponse({ ok: true, port });
    })();
    return true;
  }

  // Proxy ANALYZE_REQUEST to brain-backend
  if (msg.type === 'ANALYZE_REQUEST') {
    (async () => {
      try {
        const payload = {
          fen: msg.fen,
          bbox: msg.bbox,
          isWhiteBottom: msg.isWhiteBottom,
        };
        if (msg.gameMeta && typeof msg.gameMeta === 'object') {
          payload.gameMeta = msg.gameMeta;
        }

        const resp = await backendFetch('/api/analyze', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(payload),
          signal: AbortSignal.timeout(12000),
        });

        if (resp.status === 499) {
          sendResponse({ status: 499 });
          return;
        }
        if (resp.status === 429) {
          sendResponse({ status: 429 });
          return;
        }
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}`, status: resp.status });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err), networkError: true });
      }
    })();
    return true;
  }

  // Proxy LATEST_REQUEST to brain-backend
  if (msg.type === 'LATEST_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch('/api/analyze/latest', { signal: AbortSignal.timeout(2000) });
        if (resp.status === 204) {
          sendResponse({ status: 204 });
          return;
        }
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}`, status: resp.status });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err), networkError: true });
      }
    })();
    return true;
  }

  // Proxy RESET_REQUEST to brain-backend
  if (msg.type === 'RESET_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch('/api/analyze/reset', {
          method: 'POST',
          signal: AbortSignal.timeout(2000),
        });
        sendResponse({ ok: resp.ok });
      } catch (err) {
        sendResponse({ error: err?.message || String(err) });
      }
    })();
    return true;
  }

  // Proxy STATUS_REQUEST to brain-backend (used by popup)
  if (msg.type === 'STATUS_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch('/api/analyze/status', { signal: AbortSignal.timeout(2000) });
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}`, status: resp.status });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err), networkError: true });
      }
    })();
    return true;
  }

  // Proxy SETTINGS_REQUEST to brain-backend (used by popup for read-only mode flags)
  if (msg.type === 'SETTINGS_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch('/api/settings', { signal: AbortSignal.timeout(2000) });
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}`, status: resp.status });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err), networkError: true });
      }
    })();
    return true;
  }

  return false;
});
