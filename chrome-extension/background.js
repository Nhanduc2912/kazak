/**
 * kazak — Background Service Worker (MV3)
 * Handles badge updates, message routing, and proxies requests to localhost backend
 * to bypass browser Mixed Content (HTTPS -> HTTP) and CORS/CSP restrictions.
 */

const BACKEND_URL = 'http://localhost:5000/api/analyze';
const LATEST_URL  = 'http://localhost:5000/api/analyze/latest';
const RESET_URL   = 'http://localhost:5000/api/analyze/reset';

chrome.runtime.onInstalled.addListener(() => {
  chrome.action.setBadgeText({ text: '♟' });
  chrome.action.setBadgeBackgroundColor({ color: '#1e3a5f' });
});

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (!msg || !msg.type) {
    return false;
  }

  if (msg.type === 'UPDATE_BADGE') {
    const text = msg.text || '';
    chrome.action.setBadgeText({ text: text.length > 5 ? text.slice(0, 5) : text });
    chrome.action.setBadgeBackgroundColor({ color: msg.color || '#22c55e' });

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
        const resp = await fetch(BACKEND_URL, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            fen: msg.fen,
            bbox: msg.bbox,
            isWhiteBottom: msg.isWhiteBottom
          }),
          signal: AbortSignal.timeout(6000)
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
        const resp = await fetch(LATEST_URL, { signal: AbortSignal.timeout(2000) });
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
        const resp = await fetch(RESET_URL, {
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

  return false;
});
