// Bridge between xterm.js (terminal emulation) and the C# SSH session (SshSessionView.cs).
// Messages from C#:  config | data (base64 bytes) | text | reset | focus | paste
// Messages to C#:    loaded | ready | input | binary | resize | title | copy | paste-request
(function () {
  'use strict';
  const host = window.chrome && window.chrome.webview;
  const el = document.getElementById('term');
  let term = null;
  let fit = null;
  let copyOnSelect = true;

  const themes = {
    'Dark': { background: '#1e1e1e', foreground: '#d4d4d4', cursor: '#aeafad', selectionBackground: '#264f78' },
    'Light': { background: '#ffffff', foreground: '#1e1e1e', cursor: '#1e1e1e', selectionBackground: '#add6ff',
      black: '#000000', red: '#cd3131', green: '#00bc00', yellow: '#949800', blue: '#0451a5', magenta: '#bc05bc', cyan: '#0598bc', white: '#555555',
      brightBlack: '#666666', brightRed: '#cd3131', brightGreen: '#14ce14', brightYellow: '#b5ba00', brightBlue: '#0451a5', brightMagenta: '#bc05bc', brightCyan: '#0598bc', brightWhite: '#a5a5a5' },
    'Campbell': { background: '#0c0c0c', foreground: '#cccccc', cursor: '#ffffff', selectionBackground: '#3a3a3a',
      black: '#0c0c0c', red: '#c50f1f', green: '#13a10e', yellow: '#c19c00', blue: '#0037da', magenta: '#881798', cyan: '#3a96dd', white: '#cccccc',
      brightBlack: '#767676', brightRed: '#e74856', brightGreen: '#16c60c', brightYellow: '#f9f1a5', brightBlue: '#3b78ff', brightMagenta: '#b4009e', brightCyan: '#61d6d6', brightWhite: '#f2f2f2' },
    'Solarized Dark': { background: '#002b36', foreground: '#839496', cursor: '#93a1a1', selectionBackground: '#073642',
      black: '#073642', red: '#dc322f', green: '#859900', yellow: '#b58900', blue: '#268bd2', magenta: '#d33682', cyan: '#2aa198', white: '#eee8d5',
      brightBlack: '#002b36', brightRed: '#cb4b16', brightGreen: '#586e75', brightYellow: '#657b83', brightBlue: '#839496', brightMagenta: '#6c71c4', brightCyan: '#93a1a1', brightWhite: '#fdf6e3' },
    'Dracula': { background: '#282a36', foreground: '#f8f8f2', cursor: '#f8f8f2', selectionBackground: '#44475a',
      black: '#21222c', red: '#ff5555', green: '#50fa7b', yellow: '#f1fa8c', blue: '#bd93f9', magenta: '#ff79c6', cyan: '#8be9fd', white: '#f8f8f2',
      brightBlack: '#6272a4', brightRed: '#ff6e6e', brightGreen: '#69ff94', brightYellow: '#ffffa5', brightBlue: '#d6acff', brightMagenta: '#ff92df', brightCyan: '#a4ffff', brightWhite: '#ffffff' }
  };

  function post(msg) { if (host) host.postMessage(msg); }

  function b64ToBytes(b64) {
    const bin = atob(b64);
    const out = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
    return out;
  }

  function sendSize() {
    if (!term) return;
    post({ type: 'resize', cols: term.cols, rows: term.rows, width: el.clientWidth, height: el.clientHeight });
  }

  function init(cfg) {
    copyOnSelect = cfg.copyOnSelect !== false;
    const theme = themes[cfg.colorScheme] || themes['Dark'];
    document.body.style.background = theme.background;

    term = new Terminal({
      fontFamily: cfg.fontFamily || 'Consolas, monospace',
      fontSize: cfg.fontSize || 14,
      scrollback: cfg.scrollback || 10000,
      cursorBlink: true,
      theme: theme,
      allowProposedApi: false,
      macOptionIsMeta: false,
      rightClickSelectsWord: false,
      windowsMode: false // remote end is Linux/Unix: keep true VT line semantics
    });
    fit = new FitAddon.FitAddon();
    term.loadAddon(fit);
    term.open(el);
    fit.fit();

    // Keyboard -> SSH
    term.onData(d => post({ type: 'input', data: d }));
    term.onBinary(d => post({ type: 'binary', data: btoa(d) }));
    term.onResize(() => sendSize());
    term.onTitleChange(t => post({ type: 'title', title: t }));

    // PuTTY-style: select = copy, right-click = paste. Ctrl+Shift+C / Ctrl+Shift+V also work.
    term.onSelectionChange(() => {
      if (copyOnSelect && term.hasSelection()) post({ type: 'copy', data: term.getSelection() });
    });
    el.addEventListener('contextmenu', e => {
      e.preventDefault();
      if (!copyOnSelect && term.hasSelection()) { post({ type: 'copy', data: term.getSelection() }); term.clearSelection(); }
      else post({ type: 'paste-request' });
    });
    term.attachCustomKeyEventHandler(e => {
      if (e.type !== 'keydown') return true;
      if (e.ctrlKey && e.shiftKey && (e.code === 'KeyC')) {
        if (term.hasSelection()) post({ type: 'copy', data: term.getSelection() });
        return false;
      }
      if (e.ctrlKey && e.shiftKey && (e.code === 'KeyV')) { post({ type: 'paste-request' }); return false; }
      if (e.shiftKey && e.code === 'Insert') { post({ type: 'paste-request' }); return false; }
      return true;
    });

    // Window/tab resizes -> re-fit -> onResize -> SSH window-change (no reconnect)
    let pending = 0;
    new ResizeObserver(() => {
      cancelAnimationFrame(pending);
      pending = requestAnimationFrame(() => {
        if (el.clientWidth > 0 && el.clientHeight > 0) { try { fit.fit(); } catch (_) { } }
      });
    }).observe(el);

    post({ type: 'ready', cols: term.cols, rows: term.rows, width: el.clientWidth, height: el.clientHeight });
    term.focus();
  }

  if (host) {
    host.addEventListener('message', ev => {
      const m = ev.data;
      if (!m || typeof m !== 'object') return;
      switch (m.type) {
        case 'config': if (!term) init(m); break;
        case 'data': if (term) term.write(b64ToBytes(m.data)); break;
        case 'text': if (term) term.write(m.data); break;
        case 'reset': if (term) term.reset(); break;
        case 'paste': if (term && m.data) term.paste(m.data); break; // honours bracketed-paste mode
        case 'focus': if (term) term.focus(); break;
        case 'fit': if (fit) { try { fit.fit(); } catch (_) { } sendSize(); } break;
      }
    });
    post({ type: 'loaded' });
  }
})();
