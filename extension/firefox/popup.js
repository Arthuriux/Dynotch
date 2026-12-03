'use strict';
const api = typeof browser !== 'undefined' ? browser : chrome;
const es = (navigator.language || '').toLowerCase().startsWith('es');
const T = es ? {
  ok: 'Conectada a Dynotch',
  okDetail: 'Tus descargas aparecen en la isla.',
  off: 'Sin conexión con Dynotch',
  notFound: 'El navegador no encuentra el registro de Dynotch. En Dynotch: Configuración › Navegador › "Conectar navegadores". Si ya lo hiciste, el navegador sigue abierto en segundo plano: ciérralo también desde el icono junto al reloj (o desactiva "Seguir ejecutando aplicaciones en segundo plano") y vuelve a abrirlo.',
  forbidden: 'Dynotch no reconoce esta extensión (ID distinto). Carga la carpeta "chromium" que trae Dynotch.',
  exited: 'El puente de Dynotch se cerró. Comprueba que Dynotch está abierto.',
  other: 'Error del navegador: ',
} : {
  ok: 'Connected to Dynotch',
  okDetail: 'Your downloads appear in the island.',
  off: 'Not connected to Dynotch',
  notFound: 'The browser cannot find the Dynotch registration. In Dynotch: Settings › Browser › "Connect browsers". If you already did, the browser is still running in the background: quit it from the icon next to the clock (or turn off "Continue running background apps") and open it again.',
  forbidden: 'Dynotch does not recognize this extension (different ID). Load the "chromium" folder shipped with Dynotch.',
  exited: 'The Dynotch bridge closed. Make sure Dynotch is running.',
  other: 'Browser error: ',
};

function explain(error) {
  if (!error) return T.exited;
  if (/not found/i.test(error)) return T.notFound;
  if (/forbidden/i.test(error)) return T.forbidden;
  if (/exited|disconnected/i.test(error)) return T.exited;
  return T.other + error;
}

function show(status) {
  const ok = status && status.connected;
  document.getElementById('state').className = 'state' + (ok ? ' ok' : '');
  document.getElementById('title').textContent = ok ? T.ok : T.off;
  const when = status && status.at ? new Date(status.at).toLocaleTimeString() : '';
  document.getElementById('detail').textContent = ok ? T.okDetail : explain(status && status.error) + (status && status.error ? `\n(${status.error} ${when})` : '');
}

api.runtime.sendMessage({ type: 'reconnect' }).catch(() => {});
setTimeout(() => api.storage.local.get('status').then(r => show(r.status)), 400);
api.storage.onChanged.addListener(changes => { if (changes.status) show(changes.status.newValue); });
