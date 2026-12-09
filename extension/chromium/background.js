// Dynotch browser extension: reports downloads to the Dynotch app on this PC through native messaging.
// It sends only download metadata (name, size, progress, speed, state) and accepts only three commands
// from the app: pause, resume and cancel a download by id. Nothing else is read or sent.
'use strict';
const HOST = 'com.dynotch.browser';
const api = typeof browser !== 'undefined' ? browser : chrome;
let port = null;
const samples = new Map(); // id -> { t, bytes, speed }
let poll = null;
let lastAttempt = 0;
let lastStatus = '';

function browserName() {
  const ua = navigator.userAgent;
  if (ua.includes('Edg/')) return 'Edge';
  if (ua.includes('Firefox/')) return 'Firefox';
  if (navigator.brave) return 'Brave';
  if (ua.includes('OPR/')) return 'Opera';
  return 'Chrome';
}

// Status shown in the toolbar popup (and used to explain problems to the user).
function setStatus(connected, error, app) {
  const key = connected + '|' + (error || '') + '|' + (app || '');
  if (key === lastStatus) return; // unchanged: no storage write, so the popup does not flicker
  lastStatus = key;
  const status = { connected, error: error || null, app: app || null, browser: browserName(), at: Date.now() };
  try { api.storage.local.set({ status }); } catch (e) { /* storage unavailable */ }
  try {
    api.action.setBadgeText({ text: connected ? '' : '!' });
    api.action.setBadgeBackgroundColor({ color: '#d9534f' });
  } catch (e) { /* no action API (old Firefox) */ }
}

// Connects if needed. Called at start-up, on every download event and by a periodic alarm, so a failed attempt
// (e.g. Dynotch not installed or not registered yet) is retried even after the service worker was suspended.
function connect(force) {
  if (port) return;
  const now = Date.now();
  if (!force && now - lastAttempt < 15000) return; // at most one attempt every 15 s
  lastAttempt = now;
  try {
    port = api.runtime.connectNative(HOST);
  } catch (e) {
    port = null;
    setStatus(false, String(e && e.message || e));
    return;
  }
  port.onMessage.addListener(onCommand);
  port.onDisconnect.addListener(() => {
    const err = api.runtime.lastError ? api.runtime.lastError.message : (port && port.error ? port.error.message : 'disconnected');
    port = null;
    setStatus(false, err);
  });
  // "Connected" is only shown when Dynotch answers the hello (see onCommand).
  try {
    port.postMessage({ type: 'hello', browser: browserName(), version: api.runtime.getManifest().version });
  } catch (e) { /* onDisconnect reports it */ }
  refreshAll();
}

// Only a fixed whitelist of commands, only for downloads by numeric id.
function onCommand(message) {
  if (message && message.type === 'welcome') { setStatus(true, null, typeof message.app === 'string' ? message.app.slice(0, 20) : null); return; }
  if (!message || message.type !== 'command' || typeof message.id !== 'number') return;
  const id = message.id;
  if (message.action === 'pause') api.downloads.pause(id);
  else if (message.action === 'resume') api.downloads.resume(id);
  else if (message.action === 'cancel') api.downloads.cancel(id);
}

function report(item) {
  if (!item) return;
  connect();
  if (!port) return;
  const now = Date.now();
  const received = item.bytesReceived || 0;
  const prev = samples.get(item.id);
  let speed = prev ? prev.speed : 0;
  if (prev && now > prev.t) {
    const instant = Math.max(0, (received - prev.bytes) * 1000 / (now - prev.t));
    speed = prev.speed ? prev.speed * 0.6 + instant * 0.4 : instant; // smoothed
  }
  samples.set(item.id, { t: now, bytes: received, speed });
  const total = item.totalBytes > 0 ? item.totalBytes : (item.fileSize > 0 ? item.fileSize : -1);
  let eta = null;
  if (item.estimatedEndTime) eta = Math.max(0, (Date.parse(item.estimatedEndTime) - now) / 1000);
  else if (speed > 0 && total > 0) eta = (total - received) / speed;
  const name = (item.filename || '').split(/[\\/]/).pop() || 'download';
  try {
    port.postMessage({
      type: 'download', id: item.id, browser: browserName(), name, path: item.filename || null,
      total, received, speed: Math.round(speed), eta: eta === null ? null : Math.round(eta),
      state: item.state, paused: !!item.paused, canResume: !!item.canResume,
    });
  } catch (e) { /* port closed */ }
  if (item.state !== 'in_progress') samples.delete(item.id);
}

async function refreshAll() {
  const active = await api.downloads.search({ state: 'in_progress' });
  active.forEach(report);
  if (active.length && !poll) poll = setInterval(refreshAll, 1000);
  if (!active.length && poll) { clearInterval(poll); poll = null; }
}

api.downloads.onCreated.addListener(item => { report(item); refreshAll(); });
// Only changes of the download itself: when the browser starts it rechecks old downloads (exists, danger…),
// which must not look like a download that just finished.
const RELEVANT = ['state', 'paused', 'bytesReceived', 'totalBytes', 'filename', 'canResume', 'error'];
api.downloads.onChanged.addListener(async delta => {
  if (!RELEVANT.some(k => k in delta)) return;
  const [item] = await api.downloads.search({ id: delta.id });
  report(item);
  refreshAll();
});
api.runtime.onStartup.addListener(() => connect(true));
api.runtime.onInstalled.addListener(() => connect(true));
// The popup asks for a reconnection when it opens.
api.runtime.onMessage.addListener(message => { if (message && message.type === 'reconnect') connect(true); });
// Periodic retry that survives service-worker suspension.
if (api.alarms) {
  api.alarms.create('dynotch-reconnect', { periodInMinutes: 1 });
  api.alarms.onAlarm.addListener(alarm => { if (alarm.name === 'dynotch-reconnect') connect(true); });
}
connect(true);
