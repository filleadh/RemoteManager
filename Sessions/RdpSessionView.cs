using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Threading;
using RemoteManager.Models;
using RemoteManager.Services;

namespace RemoteManager.Sessions
{
    /// <summary>
    /// RDP session using the Remote Desktop ActiveX control that ships with Windows (same engine as mstsc).
    /// Resize handling, per the connection's ResizeMode:
    ///   Dynamic   -> IMsRdpClient9.UpdateSessionDisplaySettings: the remote desktop changes resolution
    ///                in the live session (no reconnect). Falls back to SmartSize on hosts older than 2012 R2.
    ///   SmartSize -> remote resolution stays, picture is scaled.
    ///   Fixed     -> fixed resolution.
    /// </summary>
    public sealed class RdpSessionView : SessionView
    {
        private const int MinSize = 200, MaxSize = 8192;

        private readonly WindowsFormsHost _host = new();
        private readonly TextBlock _overlay = new()
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.Gainsboro,
            FontSize = 14,
            TextAlignment = TextAlignment.Center,
        };
        private readonly Button _reconnectButton = new() { Content = "Reconnect", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 12, 0, 0) };
        private readonly StackPanel _overlayPanel = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _resizeTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

        private RdpAxHost? _ax;
        private object? _rdp;
        private int _idleTicks;
        private int _resizeFailures;
        private int _lastConnected = -1;
        private bool _dynamicResizeSupported = true;
        private bool _usingSmartSizingFallback;
        private bool _disposed;
        private (int W, int H) _lastSentSize;

        public RdpSessionView(ConnectionEntry entry) : base(entry)
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1e, 0x1e, 0x1e));
            _overlayPanel.Children.Add(_overlay);
            _overlayPanel.Children.Add(_reconnectButton);
            _reconnectButton.Click += (_, _) => Reconnect();

            var grid = new Grid();
            grid.Children.Add(_overlayPanel);
            grid.Children.Add(_host);
            Content = grid;

            _statusTimer.Tick += (_, _) => PollStatus();
            _resizeTimer.Tick += (_, _) => { _resizeTimer.Stop(); ApplyResize(); };
            SizeChanged += (_, _) => ScheduleResize();
            // A hidden tab ignores resizes; catch up when it is shown again.
            IsVisibleChanged += (_, _) => { if (IsVisible) ScheduleResize(); };
        }

        public override void Start()
        {
            if (IsLoaded) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Connect));
            else Loaded += OnFirstLoaded;
        }

        private void OnFirstLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnFirstLoaded;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Connect));
        }

        private void ShowOverlay(string text, bool showButton)
        {
            _overlay.Text = text;
            _reconnectButton.Visibility = showButton ? Visibility.Visible : Visibility.Collapsed;
            _overlayPanel.Visibility = Visibility.Visible;
            _host.Visibility = showButton ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Connect()
        {
            if (_disposed) return;
            RefreshSettings();
            _lastConnected = -1;
            _idleTicks = 0;
            _dynamicResizeSupported = Settings.ResizeMode == RdpResizeMode.Dynamic;
            _usingSmartSizingFallback = false;
            SetState(SessionState.Connecting);
            ShowOverlay($"Connecting to {Entry.Host} ...", false);

            try
            {
                _ax = RdpAxHost.Create();
                _host.Child = _ax;
                _ax.CreateControl();
                _rdp = _ax.Ocx ?? throw new InvalidOperationException("RDP control did not initialise.");

                var (w, h) = TargetSize();
                dynamic rdp = _rdp;

                rdp.Server = Entry.Host.Trim();
                if (!string.IsNullOrEmpty(Settings.Username)) rdp.UserName = Settings.Username;
                if (!string.IsNullOrEmpty(Settings.Domain)) rdp.Domain = Settings.Domain;
                rdp.DesktopWidth = w;
                rdp.DesktopHeight = h;
                rdp.ColorDepth = Settings.ColorDepth;

                dynamic adv = rdp.AdvancedSettings9;
                adv.RDPPort = Entry.EffectivePort;
                adv.EnableCredSspSupport = true;       // NLA
                adv.AuthenticationLevel = 2;           // warn if the server certificate can't be verified
                adv.SmartSizing = Settings.ResizeMode == RdpResizeMode.SmartSize;
                adv.RedirectClipboard = Settings.RedirectClipboard;
                adv.RedirectDrives = Settings.RedirectDrives;
                adv.RedirectPrinters = Settings.RedirectPrinters;
                adv.EnableAutoReconnect = true;
                adv.ConnectToAdministerServer = Settings.ConnectToAdminSession;
                adv.BitmapPersistence = 1;
                adv.GrabFocusOnConnect = true;

                rdp.SecuredSettings3.KeyboardHookMode = Settings.SendWindowsShortcutsToRemote ? 1 : 0;

                var password = Secrets.Unprotect(Settings.EncryptedPassword);
                if (!string.IsNullOrEmpty(password))
                {
                    // If this interface isn't available the control simply prompts for the password itself.
                    TrySet(() => ((IMsTscNonScriptable)_rdp!).ClearTextPassword = password);
                }

                rdp.Connect();
                _statusTimer.Start();
            }
            catch (Exception ex)
            {
                ShowOverlay($"Could not start RDP session:\n{ex.Message}", true);
                SetState(SessionState.Failed);
                DestroyControl();
            }
        }

        private void PollStatus()
        {
            if (_rdp == null) return;
            int connected;
            try { connected = (int)((dynamic)_rdp).Connected; } // 0 = disconnected, 1 = connected, 2 = connecting
            catch { connected = 0; }

            // Control never left "disconnected" after Connect(): treat as a failed start after ~15 s.
            if (connected == 0 && _lastConnected == -1 && ++_idleTicks < 30) return;
            if (connected == _lastConnected) return;
            var previous = _lastConnected;
            _lastConnected = connected;

            switch (connected)
            {
                case 1:
                    _overlayPanel.Visibility = Visibility.Collapsed;
                    _host.Visibility = Visibility.Visible;
                    SetState(SessionState.Connected);
                    _lastSentSize = default;
                    _resizeFailures = 0;
                    ApplyResize(); // apply DPI scaling / any size change made while connecting
                    break;
                case 2:
                    SetState(SessionState.Connecting);
                    break;
                default:
                    _statusTimer.Stop();
                    var reason = "";
                    try
                    {
                        int ext = (int)((dynamic)_rdp).ExtendedDisconnectReason;
                        if (ext != 0) reason = $"\n(extended reason code {ext})";
                    }
                    catch { }
                    ShowOverlay($"Disconnected from {Entry.Host}{reason}", true);
                    SetState(previous == 1 ? SessionState.Disconnected : SessionState.Failed);
                    DestroyControl();
                    break;
            }
        }

        /// <summary>Desktop size in physical pixels for the current tab area.</summary>
        private (int W, int H) TargetSize()
        {
            if (Settings.ResizeMode == RdpResizeMode.Fixed)
                return (Clamp(Settings.FixedWidth), Clamp(Settings.FixedHeight));

            var dpi = VisualTreeHelper.GetDpi(this);
            var w = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
            var h = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
            if (w < MinSize || h < MinSize) { w = 1280; h = 800; }
            return (Clamp(w) & ~1, Clamp(h)); // width must be even
        }

        private static int Clamp(int v) => Math.Max(MinSize, Math.Min(MaxSize, v));

        private void ScheduleResize()
        {
            if (Settings.ResizeMode == RdpResizeMode.Dynamic && !_dynamicResizeSupported)
            {
                _dynamicResizeSupported = true;
                _resizeFailures = 0;
            }
            _resizeTimer.Stop();
            _resizeTimer.Interval = TimeSpan.FromMilliseconds(400);
            _resizeTimer.Start();
        }

        private void ApplyResize()
        {
            if (_rdp == null || _lastConnected != 1 || !_dynamicResizeSupported) return;
            if (!IsVisible || ActualWidth < 50 || ActualHeight < 50) return; // hidden tab: resize when shown

            var (w, h) = TargetSize();
            if ((w, h) == _lastSentSize) return;

            var scale = (uint)Math.Round(VisualTreeHelper.GetDpi(this).DpiScaleX * 100);
            uint deviceScale = scale >= 200 ? 180u : scale >= 140 ? 140u : 100u;
            try
            {
                // Live resolution change inside the running session - no reconnect.
                ((dynamic)_rdp).UpdateSessionDisplaySettings((uint)w, (uint)h, (uint)w, (uint)h, 0u, Math.Max(100u, scale), deviceScale);
                if (_usingSmartSizingFallback)
                {
                    ((dynamic)_rdp).AdvancedSettings9.SmartSizing = false;
                    _usingSmartSizingFallback = false;
                }
                _lastSentSize = (w, h);
                _resizeFailures = 0;
                _resizeTimer.Interval = TimeSpan.FromMilliseconds(400);
            }
            catch (Exception)
            {
                // Usually the session is still logging on (display channel not ready yet): retry.
                // Only if it never succeeds (~15 s) assume an old host and fall back to scaling.
                if (_lastSentSize == default && ++_resizeFailures >= 15)
                {
                    _dynamicResizeSupported = false;
                    TrySet(() => { ((dynamic)_rdp).AdvancedSettings9.SmartSizing = true; _usingSmartSizingFallback = true; });
                }
                else
                {
                    _resizeTimer.Interval = TimeSpan.FromSeconds(1);
                    _resizeTimer.Start();
                }
            }
        }

        private static void TrySet(Action a)
        {
            try { a(); } catch { /* optional feature */ }
        }

        private void DestroyControl()
        {
            _statusTimer.Stop();
            var ax = _ax;
            _rdp = null;
            _ax = null;
            _host.Child = null;
            try { ax?.Dispose(); } catch { }
        }

        public override void FocusSession()
        {
            try { _ax?.Focus(); } catch { }
        }

        public override void Reconnect()
        {
            Disconnect();
            DestroyControl();
            Connect();
        }

        public override void Disconnect()
        {
            if (_rdp == null) return;
            try
            {
                if ((int)((dynamic)_rdp).Connected != 0) ((dynamic)_rdp).Disconnect();
            }
            catch { }
            finally
            {
                SetState(SessionState.Disconnected);
            }
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _resizeTimer.Stop();
            Disconnect();
            DestroyControl();
            _host.Dispose();
        }
    }
}
