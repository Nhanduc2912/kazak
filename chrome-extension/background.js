/**
 * kazak — Background Service Worker (MV3)
 * Handles badge updates, message routing, and proxies requests to localhost backend
 * to bypass browser Mixed Content (HTTPS -> HTTP) and CORS/CSP restrictions.
 * Every backend fetch includes the `X-Kazak-Client: extension` header.
 */

const BACKEND_BASE = 'http://localhost:5000';
const BACKEND_URL  = `${BACKEND_BASE}/api/analyze`;
const LATEST_URL   = `${BACKEND_BASE}/api/analyze/latest`;
const RESET_URL    = `${BACKEND_BASE}/api/analyze/reset`;
const STATUS_URL   = `${BACKEND_BASE}/api/analyze/status`;
const SETTINGS_URL = `${BACKEND_BASE}/api/settings`;

const CLIENT_HEADER = { 'X-Kazak-Client': 'extension' };

function backendFetch(url, options = {}) {
  const headers = Object.assign({}, CLIENT_HEADER, options.headers || {});
  return fetch(url, Object.assign({}, options, { headers }));
}

function clearBadge() {
  chrome.action.setBadgeText({ text: '' });
  chrome.action.setBadgeBackgroundColor({ color: '#e11d48' });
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

  // Proxy ANALYZE_REQUEST to brain-backend
  if (msg.type === 'ANALYZE_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch(BACKEND_URL, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            fen: msg.fen,
            bbox: msg.bbox,
            isWhiteBottom: msg.isWhiteBottom
          }),
          signal: AbortSignal.timeout(12000)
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
          sendResponse({ error: `HTTP error ${resp.status}` });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err) });
      }
    })();
    return true;
  }

  // Proxy LATEST_REQUEST to brain-backend
  if (msg.type === 'LATEST_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch(LATEST_URL, { signal: AbortSignal.timeout(2000) });
        if (resp.status === 204) {
          sendResponse({ status: 204 });
          return;
        }
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}` });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err) });
      }
    })();
    return true;
  }

  // Proxy RESET_REQUEST to brain-backend
  if (msg.type === 'RESET_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch(RESET_URL, {
          method: 'POST',
          signal: AbortSignal.timeout(2000)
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
        const resp = await backendFetch(STATUS_URL, { signal: AbortSignal.timeout(2000) });
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}` });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err) });
      }
    })();
    return true;
  }

  // Proxy SETTINGS_REQUEST to brain-backend (used by popup for read-only mode flags)
  if (msg.type === 'SETTINGS_REQUEST') {
    (async () => {
      try {
        const resp = await backendFetch(SETTINGS_URL, { signal: AbortSignal.timeout(2000) });
        if (!resp.ok) {
          sendResponse({ error: `HTTP error ${resp.status}` });
          return;
        }

        const data = await resp.json();
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ error: err?.message || String(err) });
      }
    })();
    return true;
  }

  return false;
});
