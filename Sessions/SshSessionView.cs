using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Renci.SshNet;
using Renci.SshNet.Common;
using RemoteManager.Dialogs;
using RemoteManager.Models;
using RemoteManager.Services;

namespace RemoteManager.Sessions
{
    /// <summary>
    /// SSH session: SSH.NET for the protocol, xterm.js (in WebView2) for terminal emulation.
    /// Resizes send an SSH "window-change" request on the same channel, so the session is never
    /// reconnected and full-screen apps (vim, top, htop, tmux) redraw at the new size.
    /// </summary>
    public sealed class SshSessionView : SessionView
    {
        private const string VirtualHost = "remotemanager.terminal";
        private static Task<CoreWebView2Environment>? _env;

        private readonly WebView2 _web = new();
        private SshClient? _client;
        private ShellStream? _shell;
        private CancellationTokenSource? _cts;
        private Channel<byte[]>? _writes;
        private bool _pageReady;
        private bool _connecting;
        private bool _disposed;
        private uint _cols = 80, _rows = 24, _pxW = 640, _pxH = 480;

        public SshSessionView(ConnectionEntry entry) : base(entry)
        {
            Content = _web;
        }

        public override void Start() => _ = InitWebViewAsync();

        public override void FocusSession()
        {
            _web.Focus();
            Post(new { type = "focus" });
        }

        private async Task InitWebViewAsync()
        {
            try
            {
                // One shared browser environment; profile lives in %LOCALAPPDATA% (the exe folder may be read-only).
                var profile = Path.Combine(ConnectionStore.LocalDataDir, "WebView2");
                _env ??= CoreWebView2Environment.CreateAsync(null, profile);

                try
                {
                    await _web.EnsureCoreWebView2Async(await _env);
                }
                catch (Exception ex) when (ex.HResult == unchecked((int)0x8007139F))
                {
                    // Retry in a separate process profile. This avoids stale or conflicting browser state
                    // from another app instance while keeping connection and host-key data untouched.
                    profile = Path.Combine(ConnectionStore.LocalDataDir, $"WebView2-recovery-{Environment.ProcessId}");
                    Directory.CreateDirectory(profile);
                    _env = CoreWebView2Environment.CreateAsync(null, profile);
                    await _web.EnsureCoreWebView2Async(await _env);
                }
                if (_disposed) return;

                var core = _web.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false; // F5/Ctrl+R must reach the shell, not reload the page
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsWebMessageEnabled = true;

                core.SetVirtualHostNameToFolderMapping(VirtualHost,
                    Path.Combine(AppContext.BaseDirectory, "Terminal"), CoreWebView2HostResourceAccessKind.Deny);

                // The page is local only: block any other navigation and pop-ups.
                core.NavigationStarting += (_, e) =>
                {
                    if (!e.Uri.StartsWith($"https://{VirtualHost}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
                };
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.WebMessageReceived += OnWebMessage;
                core.ProcessFailed += (_, e) => SetState(SessionState.Failed);

                core.Navigate($"https://{VirtualHost}/terminal.html");
            }
            catch (WebView2RuntimeNotFoundException)
            {
                MessageBox.Show("Microsoft Edge WebView2 Runtime is required for SSH terminals.\n" +
                                "Install it from https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                    "Remote Manager", MessageBoxButton.OK, MessageBoxImage.Error);
                SetState(SessionState.Failed);
            }
            catch (Exception ex)
            {
                var profile = Path.Combine(ConnectionStore.LocalDataDir, "WebView2");
                MessageBox.Show($"Could not start the terminal: {ex.Message}\nHRESULT: 0x{ex.HResult:X8}\nProfile: {profile}",
                    "Remote Manager", MessageBoxButton.OK, MessageBoxImage.Error);
                SetState(SessionState.Failed);
            }
        }

        // ---------------------------------------------------------------- page <-> C#

        private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("type", out var t)) return;

            switch (t.GetString())
            {
                case "loaded":
                    Post(new
                    {
                        type = "config",
                        fontFamily = Settings.FontFamily,
                        fontSize = Settings.FontSize,
                        colorScheme = Settings.ColorScheme,
                        scrollback = Settings.Scrollback,
                        copyOnSelect = Settings.CopyOnSelect,
                    });
                    break;

                case "ready":
                    ReadSize(m);
                    _pageReady = true;
                    _ = ConnectAsync();
                    break;

                case "input":
                    var text = m.GetProperty("data").GetString() ?? "";
                    if (_shell == null)
                    {
                        // PuTTY-like: press Enter in a dead session to reconnect
                        if (text == "\r" && !_connecting && State != SessionState.Connecting) Reconnect();
                        return;
                    }
                    _writes?.Writer.TryWrite(Encoding.UTF8.GetBytes(text));
                    break;

                case "binary":
                    if (_shell != null)
                        _writes?.Writer.TryWrite(Convert.FromBase64String(m.GetProperty("data").GetString() ?? ""));
                    break;

                case "resize":
                    ReadSize(m);
                    ResizeRemote();
                    break;

                case "title":
                    SetRemoteTitle(m.GetProperty("title").GetString() ?? "");
                    break;

                case "copy":
                    var sel = m.GetProperty("data").GetString();
                    if (!string.IsNullOrEmpty(sel)) TrySetClipboard(sel);
                    break;

                case "paste-request":
                    try
                    {
                        if (Clipboard.ContainsText()) Post(new { type = "paste", data = Clipboard.GetText() });
                    }
                    catch { /* clipboard busy */ }
                    break;
            }
        }

        private void ReadSize(JsonElement m)
        {
            if (m.TryGetProperty("cols", out var c) && c.GetInt32() > 0) _cols = (uint)c.GetInt32();
            if (m.TryGetProperty("rows", out var r) && r.GetInt32() > 0) _rows = (uint)r.GetInt32();
            if (m.TryGetProperty("width", out var w) && w.GetDouble() > 0) _pxW = (uint)w.GetDouble();
            if (m.TryGetProperty("height", out var h) && h.GetDouble() > 0) _pxH = (uint)h.GetDouble();
        }

        private void ResizeRemote()
        {
            var shell = _shell;
            if (shell == null) return;
            uint c = _cols, r = _rows, w = _pxW, h = _pxH;
            Task.Run(() =>
            {
                try { shell.ChangeWindowSize(c, r, w, h); } // SSH "window-change" -> SIGWINCH on the host
                catch { /* channel closing */ }
            });
        }

        private void Post(object msg)
        {
            if (_disposed || _web.CoreWebView2 == null) return;
            try { _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg)); }
            catch { /* webview gone */ }
        }

        private void WriteLocal(string text) => Post(new { type = "text", data = text });

        private static void TrySetClipboard(string text)
        {
            for (var i = 0; i < 3; i++)
            {
                try { Clipboard.SetText(text); return; }
                catch { Thread.Sleep(30); }
            }
        }

        // ---------------------------------------------------------------- SSH

        private async Task ConnectAsync()
        {
            if (_connecting || _disposed || !_pageReady) return;
            _connecting = true;
            SetState(SessionState.Connecting);
            RefreshSettings();

            var owner = Window.GetWindow(this);
            var host = Entry.Host.Trim();
            var port = Entry.EffectivePort;
            WriteLocal($"\x1b[90mConnecting to {host}:{port} ...\x1b[0m\r\n");
            var hostKeyRejected = false;

            try
            {
                var user = Settings.Username;
                if (string.IsNullOrWhiteSpace(user))
                {
                    user = Prompt.Ask(owner, Entry.Name, $"Login as (user name for {host}):", false) ?? "";
                    if (string.IsNullOrWhiteSpace(user)) { Fail("Cancelled."); return; }
                }

                var password = Settings.AlwaysPromptForPassword ? null : Secrets.Unprotect(Settings.EncryptedPassword);
                var methods = new List<AuthenticationMethod>();

                if (!string.IsNullOrWhiteSpace(Settings.PrivateKeyPath))
                {
                    var key = LoadKey(owner, Settings.PrivateKeyPath, password);
                    if (key == null) { Fail("Private key not loaded."); return; }
                    methods.Add(new PrivateKeyAuthenticationMethod(user, key));
                }
                else if (Settings.AlwaysPromptForPassword || string.IsNullOrEmpty(password))
                {
                    password = Prompt.Ask(owner, Entry.Name, $"Password for {user}@{host}:", true);
                    if (password == null) { Fail("Cancelled."); return; }
                }

                if (!string.IsNullOrEmpty(password))
                    methods.Add(new PasswordAuthenticationMethod(user, password));

                // Keyboard-interactive prompts are server-defined, so never send a stored password automatically.
                var ki = new KeyboardInteractiveAuthenticationMethod(user);
                ki.AuthenticationPrompt += (_, e) =>
                {
                    foreach (var p in e.Prompts)
                    {
                        p.Response = Dispatcher.Invoke(() =>
                            Prompt.Ask(owner, Entry.Name, string.IsNullOrWhiteSpace(e.Instruction)
                                ? p.Request.Trim() : e.Instruction.Trim() + "\n\n" + p.Request.Trim(), !p.IsEchoed)) ?? "";
                    }
                };
                methods.Add(ki);

                var info = new ConnectionInfo(host, port, user, methods.ToArray())
                {
                    // Long internal timeout: host-key and MFA prompts run while SSH.NET waits on this.
                    Timeout = TimeSpan.FromMinutes(3),
                };

                _cts = new CancellationTokenSource();
                // Short limit for reaching the server; lifted as soon as the user is being asked something.
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                connectCts.CancelAfter(TimeSpan.FromSeconds(20));

                _client = new SshClient(info) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
                _client.HostKeyReceived += (_, e) =>
                {
                    try { connectCts.CancelAfter(Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { }
                    e.CanTrust = Dispatcher.Invoke(() => VerifyHostKey(owner, host, port, e));
                    hostKeyRejected = !e.CanTrust;
                };

                try
                {
                    await _client.ConnectAsync(connectCts.Token);
                }
                catch (OperationCanceledException) when (!_cts.IsCancellationRequested)
                {
                    throw new TimeoutException($"Timed out connecting to {host}:{port}.");
                }

                _shell = _client.CreateShellStream(Settings.TerminalType, _cols, _rows, _pxW, _pxH, 64 * 1024);
                _writes = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });

                var shell = _shell;
                var ct = _cts.Token;
                _ = Task.Run(() => ReadLoop(shell, ct));
                _ = Task.Run(() => WriteLoop(shell, _writes.Reader, ct));

                _client.ErrorOccurred += (_, e) =>
                    Dispatcher.InvokeAsync(() => OnTransportClosed(e.Exception));

                SetState(SessionState.Connected);
                ResizeRemote(); // in case the tab was resized while connecting
            }
            catch (SshAuthenticationException ex)
            {
                Fail("Authentication failed: " + ex.Message);
            }

            catch (SshConnectionException) when (hostKeyRejected)
            {
                Fail("Host key was not accepted — connection aborted.");
            }
            catch (SocketException ex)
            {
                Fail("Network error: " + ex.Message);
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
            }
            finally
            {
                _connecting = false;
            }
        }

        private PrivateKeyFile? LoadKey(Window? owner, string path, string? passphrase)
        {
            if (!File.Exists(path))
            {
                WriteLocal($"\x1b[31mPrivate key not found: {path}\x1b[0m\r\n");
                return null;
            }
            try
            {
                return new PrivateKeyFile(path); // unencrypted key
            }
            catch (SshPassPhraseNullOrEmptyException)
            {
                // Try the saved password as the passphrase first, then ask.
                if (!string.IsNullOrEmpty(passphrase))
                {
                    try { return new PrivateKeyFile(path, passphrase); } catch { /* fall through */ }
                }
                var p = Prompt.Ask(owner, Entry.Name, $"Passphrase for key {Path.GetFileName(path)}:", true);
                if (p == null) return null;
                try { return new PrivateKeyFile(path, p); }
                catch (Exception ex)
                {
                    WriteLocal($"\x1b[31mCould not open key: {ex.Message}\x1b[0m\r\n");
                    return null;
                }
            }
            catch (Exception ex)
            {
                WriteLocal($"\x1b[31mCould not open key (PuTTY .ppk files must be converted to OpenSSH format with PuTTYgen): {ex.Message}\x1b[0m\r\n");
                return null;
            }
        }

        private static bool VerifyHostKey(Window? owner, string host, int port, HostKeyEventArgs e)
        {
            var fp = $"{e.HostKeyName} SHA256:{e.FingerPrintSHA256}";
            switch (KnownHosts.Check(host, port, fp, out var stored))
            {
                case KnownHosts.Result.Match:
                    return true;

                case KnownHosts.Result.Unknown:
                {
                    var r = Ask(owner,
                        $"The host key for {host}:{port} is not cached.\n\n{fp}\n\n" +
                        "Yes = trust and remember this key\nNo = connect once without saving\nCancel = abort",
                        "Unknown host key", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                    if (r == MessageBoxResult.Yes) KnownHosts.Trust(host, port, fp);
                    return r is MessageBoxResult.Yes or MessageBoxResult.No;
                }

                default:
                {
                    var r = Ask(owner,
                        $"WARNING: the host key for {host}:{port} has CHANGED.\n\nSaved:   {stored}\nOffered: {fp}\n\n" +
                        "This can mean the server was rebuilt, or that someone is intercepting the connection.\n\n" +
                        "Accept the new key and replace the saved one?",
                        "Host key changed", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (r != MessageBoxResult.Yes) return false;
                    KnownHosts.Trust(host, port, fp);
                    return true;
                }
            }
        }

        private static MessageBoxResult Ask(Window? owner, string text, string caption, MessageBoxButton b, MessageBoxImage i, MessageBoxResult def)
            => owner != null ? MessageBox.Show(owner, text, caption, b, i, def) : MessageBox.Show(text, caption, b, i, def);

        private async Task ReadLoop(ShellStream shell, CancellationToken ct)
        {
            var buf = new byte[32 * 1024];
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var n = await shell.ReadAsync(buf.AsMemory(0, buf.Length), ct);
                    if (n <= 0) break;
                    // Raw bytes -> base64 -> xterm.js decodes UTF-8 itself (no split multibyte chars).
                    var chunk = Convert.ToBase64String(buf, 0, n);
                    _ = Dispatcher.InvokeAsync(() => Post(new { type = "data", data = chunk }));
                }
            }
            catch { /* closed */ }

            _ = Dispatcher.InvokeAsync(() => OnRemoteClosed(shell));
        }

        private static async Task WriteLoop(ShellStream shell, ChannelReader<byte[]> reader, CancellationToken ct)
        {
            try
            {
                await foreach (var bytes in reader.ReadAllAsync(ct))
                {
                    shell.Write(bytes, 0, bytes.Length);
                    shell.Flush();
                }
            }
            catch { /* closed */ }
        }

        private void OnRemoteClosed(ShellStream shell)
        {
            if (!ReferenceEquals(shell, _shell) || _disposed) return;
            Teardown();
            WriteLocal("\r\n\x1b[33m[Session closed — press Enter to reconnect]\x1b[0m\r\n");
            SetState(SessionState.Disconnected);
        }

        private void Fail(string message)
        {
            Teardown();
            WriteLocal($"\x1b[31m{message}\x1b[0m\r\n\x1b[33m[Press Enter to retry]\x1b[0m\r\n");
            SetState(SessionState.Failed);
        }

        private void Teardown()
        {
            var cts = _cts; var shell = _shell; var client = _client; var writes = _writes;
            _cts = null; _shell = null; _client = null; _writes = null;
            writes?.Writer.TryComplete();
            try { cts?.Cancel(); } catch { }
            Task.Run(() =>
            {
                try { shell?.Dispose(); } catch { }
                try { if (client?.IsConnected == true) client.Disconnect(); } catch { }
                try { client?.Dispose(); } catch { }
                cts?.Dispose();
            });
        }

        public override void Reconnect()
        {
            if (_connecting) return;
            Teardown();
            Post(new { type = "reset" });
            _ = ConnectAsync();
        }

        public override void Disconnect()
        {
            if (_shell == null && _client == null) return;
            var shell = _shell;
            if (shell != null) OnRemoteClosed(shell);
            else
            {
                Teardown();
                SetState(SessionState.Disconnected);
            }
        }

        private void OnTransportClosed(Exception exception)
        {
            if (_disposed) return;
            Teardown();
            WriteLocal($"\r\n\x1b[31mConnection lost: {exception.Message}\x1b[0m\r\n");
            SetState(SessionState.Disconnected);
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Teardown();
            try { _web.Dispose(); } catch { }
        }
    }
}
