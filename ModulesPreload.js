// Injected by the Windows host before the local modules page runs.
(() => {
  'use strict';
  const page = 'http://127.0.0.1:18467/';
  const bridge = window.chrome?.webview;
  if (window !== window.top || window.location.href !== page || !bridge) return;

  // Random starting point avoids a late reply being matched after the page reloads.
  let serial = crypto.getRandomValues(new Uint32Array(1))[0] & 0x3fffffff;
  const pending = new Map();
  bridge.addEventListener('message', ({data}) => {
    if (window.location.href !== page || !data || typeof data.ok !== 'boolean') return;
    const call = pending.get(data.id);
    if (!call) return;
    pending.delete(data.id);
    clearTimeout(call.timer);
    if (data.ok) call.resolve(data.value);
    else call.reject(new Error(data.error || 'Операция Terhon не выполнена.'));
  });

  function invoke(op, ...args) {
    return new Promise((resolve, reject) => {
      if (window.location.href !== page) throw Error('Недопустимый адрес страницы.');
      if (pending.size >= 128) throw Error('Слишком много одновременных запросов.');
      const id = ++serial;
      const timer = setTimeout(() => {
        pending.delete(id);
        reject(new Error('Terhon не ответил вовремя. Проверьте состояние операции перед повтором.'));
      }, 10 * 60 * 1000);
      pending.set(id, {resolve, reject, timer});
      try {
        bridge.postMessage({id, op, args});
      } catch (error) {
        clearTimeout(timer);
        pending.delete(id);
        reject(error);
      }
    });
  }

  const methods = {
    terminal: 'ai-terminal',
    openWorkspace: 'workspace-open',
    commanderSwarm: 'commander-swarm',
    commanderPhonePairUsb: 'commander-phone-pair-usb',
    commanderPhoneRotate: 'commander-phone-rotate',
    commanderPhoneStart: 'commander-phone-start',
    commanderPhoneStop: 'commander-phone-stop',
    commanderSession: 'commander-session',
    commanderTools: 'commander-tools',
    commanderCall: 'commander-call',
    torrentVerify: 'torrent-verify',
    torrentDeepStart: 'torrent-deep-start',
    torrentDeepStatus: 'torrent-deep-status',
    torrentDeepStop: 'torrent-deep-stop',
    torrentSearch: 'torrent-search',
    torrentBrowse: 'torrent-browse',
    torrentWebDownload: 'torrent-web-download',
    torrentDownload: 'torrent-download',
    torrentMagnet: 'torrent-magnet',
    torrentStatus: 'torrent-status',
    torrentFile: 'torrent-file',
    torrentFolder: 'torrent-folder',
    phonePair: 'phone-pair',
    phoneConnect: 'phone-connect',
    deviceHubPhone: 'device-hub-phone',
    phoneStatus: 'phone-status',
    phoneMirror: 'phone-mirror',
    openSounds: 'open-sounds',
    inventory: 'inventory',
    launch: 'launch-app',
    openBrowser: 'open-browser',
    runComputerTask: 'run-computer-task',
    computerTaskStatus: 'computer-task-status',
    openComputer: 'opencomputer',
    openModels: 'open-models',
    openFile: 'open-file',
    preview: 'preview-screen'
  };
  const api = Object.fromEntries(Object.entries(methods).map(([name, op]) =>
    [name, (...args) => invoke(op, ...args)]));
  Object.defineProperty(window, 'terhonDesktop', {value: Object.freeze(api)});
})();
