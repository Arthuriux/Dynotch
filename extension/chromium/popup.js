'use strict';
const api = typeof browser !== 'undefined' ? browser : chrome;
const es = (navigator.language || '').toLowerCase().startsWith('es');
const T = es ? {
  ok: 'Conectada a Dynotch',
  okDetail: 'Tus descargas de {browser} aparecen en la isla.',
  since: 'Conectada desde las {time}.',
  off: 'Sin conexión con Dynotch',
  notFound: 'El navegador no encuentra el registro de Dynotch. En Dynotch: Configuración › Navegador › "Conectar navegadores". Si ya lo hiciste, recarga esta extensión en la página de extensiones del navegador (botón ⟳) o ciérralo por completo, también desde el icono junto al reloj, y vuelve a abrirlo.',
  forbidden: 'Dynotch no reconoce esta extensión (ID distinto). Carga la carpeta "chromium" que trae Dynotch.',
  exited: 'El puente de Dynotch se cerró. Comprueba que Dynotch está abierto.',
  other: 'Error del navegador: ',
  retry: 'Reintentar',
  retrying: 'Reintentando…',
} : {
  ok: 'Connected to Dynotch',
  okDetail: 'Your {browser} downloads appear in the island.',
  since: 'Connected since {time}.',
  off: 'Not connected to Dynotch',
  notFound: 'The browser cannot find the Dynotch registration. In Dynotch: Settings › Browser › "Connect browsers". If you already did, reload this extension on the browser\'s extensions page (⟳ button), or quit the browser completely, also from the icon next to the clock, and open it again.',
  forbidden: 'Dynotch does not recognize this extension (different ID). Load the "chromium" folder shipped with Dynotch.',
  exited: 'The Dynotch bridge closed. Make sure Dynotch is running.',
  other: 'Browser error: ',
  retry: 'Retry',
  retrying: 'Retrying…',
};

function explain(error) {
  if (!error) return T.exited;
  if (/not found/i.test(error)) return T.notFound;
  if (/forbidden/i.test(error)) return T.forbidden;
  if (/exited|disconnected/i.test(error)) return T.exited;
  return T.other + error;
}

// Feedback: which browser is connected, to which Dynotch version and since when; otherwise why not.
function show(status) {
  const ok = status && status.connected;
  document.getElementById('state').className = 'state' + (ok ? ' ok' : '');
  document.getElementById('title').textContent = ok && status.app ? `${T.ok} ${status.app}` : (ok ? T.ok : T.off);
  const when = status && status.at ? new Date(status.at).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : '';
  document.getElementById('detail').textContent = ok
    ? T.okDetail.replace('{browser}', status.browser || '') + '\n' + T.since.replace('{time}', when)
    : explain(status && status.error) + (status && status.error ? `\n(${status.error} ${when})` : '');
  const retry = document.getElementById('retry');
  retry.hidden = !!ok;
  retry.disabled = false;
  retry.textContent = T.retry;
}

document.getElementById('retry').addEventListener('click', () => {
  const retry = document.getElementById('retry');
  retry.disabled = true;
  retry.textContent = T.retrying;
  api.runtime.sendMessage({ type: 'reconnect' }).catch(() => {});
  setTimeout(() => api.storage.local.get('status').then(r => show(r.status)), 1500);
});

api.runtime.sendMessage({ type: 'reconnect' }).catch(() => {});
setTimeout(() => api.storage.local.get('status').then(r => show(r.status)), 400);
api.storage.onChanged.addListener(changes => { if (changes.status) show(changes.status.newValue); });
