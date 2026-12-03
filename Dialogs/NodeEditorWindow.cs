using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using RemoteManager.Models;
using RemoteManager.Services;
using ColorCanvas = Xceed.Wpf.Toolkit.ColorCanvas;

namespace RemoteManager.Dialogs
{
    /// <summary>
    /// Properties dialog for a group or a connection. Every setting row has an "Inherit" box:
    /// checked = value comes from the parent group (shown greyed, with its source), unchecked = override here.
    /// </summary>
    public sealed class NodeEditorWindow : Window
    {
        private readonly TreeNodeBase _node;
        private readonly EffectiveSettings _inherited;
        private readonly InheritableSettings _draft;
        private readonly List<Func<string?>> _commits = new();

        // connection-only fields
        private TextBox? _name, _host, _port, _notes;
        private ComboBox? _protocol;
        private CheckBox? _closeTabOnDisconnect;
        private TabItem? _sshTab, _rdpTab;
        private bool _autoName;
        private string? _selectedGroupColor;
        private TextBlock? _groupColorValue;
        private readonly List<(Button Button, string? Value)> _groupColorButtons = new();

        private static readonly (string Name, string? Value, string Hex)[] GroupColors =
        {
            ("Default", null, "#E3A21A"),
            ("Blue", "Blue", "#3794FF"),
            ("Green", "Green", "#2EA043"),
            ("Orange", "Orange", "#E3A21A"),
            ("Red", "Red", "#F14C4C"),
            ("Teal", "Teal", "#00A6A6"),
        };

        public NodeEditorWindow(Window owner, TreeNodeBase node)
        {
            _node = node;
            _draft = node.Settings.Clone();
            _inherited = EffectiveSettings.For(node.Parent); // what this node would get if it set nothing

            Owner = owner;
            Title = node is GroupNode g
                ? (g.IsRoot ? "Global defaults" : $"Group properties — {node.Name}")
                : $"Connection properties — {node.Name}";
            Width = 560;
            Height = 600;
            MinWidth = 480;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var tabs = new TabControl { Margin = new Thickness(10, 10, 10, 0) };
            tabs.Items.Add(new TabItem { Header = "General", Content = Scroll(BuildGeneral()) });
            tabs.Items.Add(new TabItem { Header = "Credentials", Content = Scroll(BuildCredentials()) });
            _sshTab = new TabItem { Header = "SSH terminal", Content = Scroll(BuildTerminal()) };
            _rdpTab = new TabItem { Header = "RDP display", Content = Scroll(BuildRdp()) };
            tabs.Items.Add(_sshTab);
            tabs.Items.Add(_rdpTab);
            UpdateProtocolTabs();

            var ok = new Button { Content = "OK", Width = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 90, IsCancel = true };
            ok.Click += (_, _) => Commit();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(tabs);
            Content = root;

            Loaded += (_, _) => { _name?.Focus(); _name?.SelectAll(); };
        }

        private static ScrollViewer Scroll(UIElement content) =>
            new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8) };

        private static Grid NewGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return g;
        }

        private static void AddRow(Grid g, string label, UIElement editor, UIElement? extra = null, string? hint = null)
        {
            var row = g.RowDefinitions.Count;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 8, 0) };
            Grid.SetRow(lbl, row);
            g.Children.Add(lbl);

            FrameworkElement cell = (FrameworkElement)editor;
            if (hint != null)
            {
                var sp = new StackPanel();
                sp.Children.Add(editor);
                sp.Children.Add(new TextBlock { Text = hint, Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
                cell = sp;
            }
            cell.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, 1);
            g.Children.Add(cell);

            if (extra is FrameworkElement fe)
            {
                fe.Margin = new Thickness(8, 6, 0, 0);
                fe.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetRow(fe, row);
                Grid.SetColumn(fe, 2);
                g.Children.Add(fe);
            }
        }

        private static void AddHeader(Grid g, string text)
        {
            var row = g.RowDefinitions.Count;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var tb = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 2) };
            Grid.SetRow(tb, row);
            Grid.SetColumnSpan(tb, 3);
            g.Children.Add(tb);
        }

        private string From(Func<InheritableSettings, object?> get) => EffectiveSettings.SourceOf(_node.Parent, get);

        // ------------------------------------------------------------- generic inheritable rows

        /// <summary>Wire an editor to an "Inherit" checkbox. commit(inherit) returns an error or null.</summary>
        private void Inheritable(Grid g, string label, Control editor, bool inheritsNow, string inheritedText,
            Action showInherited, Func<bool, string?> commit)
        {
            var inherit = new CheckBox { Content = "Inherit", IsChecked = inheritsNow };
            var hint = new TextBlock { Foreground = Brushes.Gray, FontSize = 11 };
            void Sync()
            {
                var on = inherit.IsChecked == true;
                editor.IsEnabled = !on;
                hint.Text = on ? $"inherited: {inheritedText}" : "";
                hint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (on) showInherited();
            }
            inherit.Checked += (_, _) => Sync();
            inherit.Unchecked += (_, _) => Sync();

            var sp = new StackPanel();
            sp.Children.Add(editor);
            sp.Children.Add(hint);
            AddRow(g, label, sp, inherit);
            Sync();
            _commits.Add(() => commit(inherit.IsChecked == true));
        }

        private void TextSetting(Grid g, string label, string? own, string inheritedValue, string source, Action<string?> set)
        {
            var tb = new TextBox { Text = own ?? "" };
            Inheritable(g, label, tb, string.IsNullOrEmpty(own), $"{Show(inheritedValue)}  (from {source})",
                () => tb.Text = inheritedValue,
                inherit => { set(inherit ? null : tb.Text.Trim()); return null; });
        }

        private void ComboSetting(Grid g, string label, string? own, string inheritedValue, string source,
            IEnumerable<string> options, bool editable, Action<string?> set)
        {
            var cb = new ComboBox { IsEditable = editable, ItemsSource = options.ToList() };
            cb.Text = own ?? inheritedValue;
            if (!editable) cb.SelectedItem = own ?? inheritedValue;
            Inheritable(g, label, cb, string.IsNullOrEmpty(own), $"{inheritedValue}  (from {source})",
                () => { cb.Text = inheritedValue; if (!editable) cb.SelectedItem = inheritedValue; },
                inherit => { set(inherit ? null : (cb.Text ?? "").Trim()); return null; });
        }

        private void NumberSetting(Grid g, string label, double? own, double inheritedValue, string source,
            double min, double max, Action<double?> set)
        {
            var tb = new TextBox { Text = (own ?? inheritedValue).ToString(CultureInfo.CurrentCulture) };
            Inheritable(g, label, tb, own == null, $"{inheritedValue}  (from {source})",
                () => tb.Text = inheritedValue.ToString(CultureInfo.CurrentCulture),
                inherit =>
                {
                    if (inherit) { set(null); return null; }
                    if (!double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) || v < min || v > max)
                        return $"{label} must be a number between {min} and {max}.";
                    set(v);
                    return null;
                });
        }

        private void BoolSetting(Grid g, string label, bool? own, bool inheritedValue, string source, Action<bool?> set)
        {
            var cb = new CheckBox { IsChecked = own ?? inheritedValue, VerticalAlignment = VerticalAlignment.Center };
            Inheritable(g, label, cb, own == null, $"{(inheritedValue ? "on" : "off")}  (from {source})",
                () => cb.IsChecked = inheritedValue,
                inherit => { set(inherit ? null : cb.IsChecked == true); return null; });
        }

        private static string Show(string v) => string.IsNullOrEmpty(v) ? "(none)" : v;

        // ------------------------------------------------------------- tabs

        private UIElement BuildGeneral()
        {
            var g = NewGrid();
            _name = new TextBox { Text = _node.Name };
            AddRow(g, "Name", _name);

            if (_node is ConnectionEntry c)
            {
                _autoName = _node.Name == "New connection" || string.Equals(_node.Name, c.Host, StringComparison.OrdinalIgnoreCase);
                _protocol = new ComboBox { ItemsSource = Enum.GetValues<ConnectionProtocol>(), SelectedItem = c.Protocol };
                _protocol.SelectionChanged += (_, _) => UpdateProtocolTabs();
                AddRow(g, "Protocol", _protocol);
                _host = new TextBox { Text = c.Host };
                AddRow(g, "Host name / IP", _host);
                _name.TextChanged += (_, _) =>
                {
                    if (!string.Equals(_name.Text.Trim(), _host.Text.Trim(), StringComparison.OrdinalIgnoreCase)) _autoName = false;
                };
                _host.TextChanged += (_, _) =>
                {
                    if (_autoName) _name.Text = _host.Text.Trim();
                };
                _port = new TextBox { Text = c.Port?.ToString() ?? "" };
                AddRow(g, "Port", _port, hint: "Blank = default (SSH 22, RDP 3389)");
                _notes = new TextBox { Text = c.Notes ?? "", AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                AddRow(g, "Notes", _notes);
                _closeTabOnDisconnect = new CheckBox { Content = "Close the tab when this session disconnects", IsChecked = c.CloseTabOnDisconnect };
                AddRow(g, "Disconnect", _closeTabOnDisconnect);
            }
            else
            {
                AddRow(g, "Group color", BuildGroupColorPicker((GroupNode)_node));
                var info = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.DimGray,
                    Text = ((GroupNode)_node).IsRoot
                        ? "Settings here are the defaults for every connection. Groups and connections can override any value."
                        : "Settings here apply to every connection and sub-group inside this group, unless they override them.",
                };
                AddRow(g, "", info);
            }
            return g;
        }

        private UIElement BuildGroupColorPicker(GroupNode group)
        {
            _selectedGroupColor = group.ColorName;
            var root = new StackPanel();
            var swatches = new WrapPanel();
            foreach (var color in GroupColors)
            {
                var button = new Button
                {
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(2),
                    Margin = new Thickness(0, 0, 6, 4),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color.Hex)!),
                    ToolTip = color.Name,
                };
                button.Click += (_, _) =>
                {
                    _selectedGroupColor = color.Value;
                    RefreshGroupColorPicker();
                };
                _groupColorButtons.Add((button, color.Value));
                swatches.Children.Add(button);
            }

            var more = new Button { Content = "More...", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 0, 4) };
            more.Click += (_, _) =>
            {
                var color = ShowCustomColorPanel(_selectedGroupColor);
                if (color == null) return;
                _selectedGroupColor = color;
                RefreshGroupColorPicker();
            };
            swatches.Children.Add(more);
            root.Children.Add(swatches);

            _groupColorValue = new TextBlock { Foreground = Brushes.Gray, FontSize = 11 };
            root.Children.Add(_groupColorValue);
            RefreshGroupColorPicker();
            return root;
        }

        private void RefreshGroupColorPicker()
        {
            foreach (var (button, value) in _groupColorButtons)
            {
                var isSelected = string.Equals(value, _selectedGroupColor, StringComparison.OrdinalIgnoreCase);
                button.BorderBrush = isSelected ? SystemColors.ControlTextBrush : Brushes.Gray;
                button.BorderThickness = new Thickness(isSelected ? 2 : 1);
            }

            if (_groupColorValue != null)
                _groupColorValue.Text = _selectedGroupColor == null
                    ? "Default"
                    : GroupColors.FirstOrDefault(c => string.Equals(c.Value, _selectedGroupColor, StringComparison.OrdinalIgnoreCase)).Name
                        ?? $"Custom {_selectedGroupColor}";
        }

        private string? ShowCustomColorPanel(string? currentColor)
        {
            var window = new Window
            {
                Owner = this,
                Title = "Custom group color",
                Width = 420,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
            };

            var root = new DockPanel { Margin = new Thickness(16) };
            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0),
            };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 76, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 4, 8, 4) };
            var apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 76, Padding = new Thickness(8, 4, 8, 4) };
            footer.Children.Add(cancel);
            footer.Children.Add(apply);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = "Choose a custom group color", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            var canvas = new ColorCanvas
            {
                Width = 370,
                Height = 320,
                SelectedColor = (Color)ColorConverter.ConvertFromString(GetGroupColorHex(currentColor))!,
                UsingAlphaChannel = false,
            };
            body.Children.Add(canvas);
            root.Children.Add(body);
            window.Content = root;

            apply.Click += (_, _) =>
            {
                if (canvas.SelectedColor is not Color color) return;
                window.Tag = ToHex(color);
                window.DialogResult = true;
            };

            return window.ShowDialog() == true ? window.Tag as string : null;
        }

        private static string GetGroupColorHex(string? value)
        {
            foreach (var color in GroupColors)
                if (string.Equals(color.Value, value, StringComparison.OrdinalIgnoreCase)) return color.Hex;
            if (value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit)) return value;
            return GroupColors[0].Hex;
        }

        private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        private UIElement BuildCredentials()
        {
            var g = NewGrid();
            var s = _draft;
            var i = _inherited;

            TextSetting(g, "Username", s.Username, i.Username, From(x => x.Username), v => s.Username = v);
            TextSetting(g, "Domain (RDP)", s.Domain, i.Domain, From(x => x.Domain), v => s.Domain = v);

            // Password: stored encrypted (DPAPI, current Windows user). Blank = keep the saved one.
            var pb = new PasswordBox();
            var hasOwn = !string.IsNullOrEmpty(s.EncryptedPassword);
            var src = From(x => x.EncryptedPassword);
            Inheritable(g, "Password", pb, !hasOwn,
                string.IsNullOrEmpty(i.EncryptedPassword) ? "(none — you'll be asked when connecting)" : $"saved password  (from {src})",
                () => pb.Password = "",
                inherit =>
                {
                    if (inherit) s.EncryptedPassword = null;
                    else if (pb.Password.Length > 0) s.EncryptedPassword = Secrets.Protect(pb.Password);
                    else if (!hasOwn) s.EncryptedPassword = null;
                    return null;
                });
            if (hasOwn) AddRow(g, "", new TextBlock { Text = "A password is saved here. Leave the box blank to keep it, tick Inherit to remove it.", Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            BoolSetting(g, "Prompt for SSH password each time", s.AlwaysPromptForPassword, i.AlwaysPromptForPassword,
                From(x => x.AlwaysPromptForPassword), v => s.AlwaysPromptForPassword = v);

            // Private key (SSH)
            var keyBox = new TextBox { Text = s.PrivateKeyPath ?? "" };
            var browse = new Button { Content = "…", Width = 28, Margin = new Thickness(4, 0, 0, 0) };
            browse.Click += (_, _) =>
            {
                var dlg = new OpenFileDialog { Title = "OpenSSH private key", Filter = "All files|*.*" };
                if (dlg.ShowDialog(this) == true) keyBox.Text = dlg.FileName;
            };
            var keyPanel = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            keyPanel.Children.Add(browse);
            keyPanel.Children.Add(keyBox);
            var keyHost = new ContentControl { Content = keyPanel };
            Inheritable(g, "SSH private key", keyHost, string.IsNullOrEmpty(s.PrivateKeyPath),
                $"{Show(i.PrivateKeyPath)}  (from {From(x => x.PrivateKeyPath)})",
                () => keyBox.Text = i.PrivateKeyPath,
                inherit => { s.PrivateKeyPath = inherit ? null : keyBox.Text.Trim(); return null; });
            AddRow(g, "", new TextBlock { Text = "OpenSSH format (id_ed25519, id_rsa …). Encrypted keys: the saved password is tried as the passphrase, otherwise you're asked.", Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            return g;
        }

        private UIElement BuildTerminal()
        {
            var g = NewGrid();
            var s = _draft;
            var i = _inherited;
            ComboSetting(g, "Font family", s.FontFamily, i.FontFamily, From(x => x.FontFamily),
                new[] { "Cascadia Mono, Consolas, monospace", "Consolas", "Cascadia Code", "Lucida Console", "Courier New" }, true, v => s.FontFamily = v);
            NumberSetting(g, "Font size", s.FontSize, i.FontSize, From(x => x.FontSize), 6, 48, v => s.FontSize = v);
            ComboSetting(g, "Color scheme", s.ColorScheme, i.ColorScheme, From(x => x.ColorScheme), EffectiveSettings.ColorSchemes, false, v => s.ColorScheme = v);
            ComboSetting(g, "Terminal type (TERM)", s.TerminalType, i.TerminalType, From(x => x.TerminalType), EffectiveSettings.TerminalTypes, true, v => s.TerminalType = v);
            NumberSetting(g, "Scrollback lines", s.Scrollback, i.Scrollback, From(x => x.Scrollback), 0, 200000, v => s.Scrollback = v == null ? null : (int)v);
            BoolSetting(g, "Copy on select", s.CopyOnSelect, i.CopyOnSelect, From(x => x.CopyOnSelect), v => s.CopyOnSelect = v);
            AddRow(g, "", new TextBlock { Text = "Right-click pastes. Ctrl+Shift+C / Ctrl+Shift+V also copy and paste. Changes apply to new or reconnected sessions.", Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            return g;
        }

        private UIElement BuildRdp()
        {
            var g = NewGrid();
            var s = _draft;
            var i = _inherited;
            ComboSetting(g, "Resize behaviour", s.ResizeMode?.ToString(), i.ResizeMode.ToString(), From(x => x.ResizeMode),
                Enum.GetNames<RdpResizeMode>(), false, v => s.ResizeMode = v == null ? null : Enum.Parse<RdpResizeMode>(v));
            AddRow(g, "", new TextBlock { Text = "Dynamic: remote resolution follows the tab size, live, without reconnecting.\nSmartSize: scale the picture.  Fixed: use the size below.", Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            NumberSetting(g, "Fixed width", s.FixedWidth, i.FixedWidth, From(x => x.FixedWidth), 200, 8192, v => s.FixedWidth = v == null ? null : (int)v);
            NumberSetting(g, "Fixed height", s.FixedHeight, i.FixedHeight, From(x => x.FixedHeight), 200, 8192, v => s.FixedHeight = v == null ? null : (int)v);
            ComboSetting(g, "Color depth", s.ColorDepth?.ToString(), i.ColorDepth.ToString(), From(x => x.ColorDepth),
                EffectiveSettings.ColorDepths.Select(d => d.ToString()), false, v => s.ColorDepth = v == null ? null : int.Parse(v));
            AddHeader(g, "Redirection");
            BoolSetting(g, "Clipboard", s.RedirectClipboard, i.RedirectClipboard, From(x => x.RedirectClipboard), v => s.RedirectClipboard = v);
            BoolSetting(g, "Local drives", s.RedirectDrives, i.RedirectDrives, From(x => x.RedirectDrives), v => s.RedirectDrives = v);
            BoolSetting(g, "Printers", s.RedirectPrinters, i.RedirectPrinters, From(x => x.RedirectPrinters), v => s.RedirectPrinters = v);
            AddHeader(g, "Session");
            const string localShortcuts = "This PC";
            const string remoteShortcuts = "Remote PC";
            ComboSetting(g, "Windows shortcuts",
                s.SendWindowsShortcutsToRemote is bool sendToRemote ? (sendToRemote ? remoteShortcuts : localShortcuts) : null,
                i.SendWindowsShortcutsToRemote ? remoteShortcuts : localShortcuts, From(x => x.SendWindowsShortcutsToRemote),
                new[] { localShortcuts, remoteShortcuts }, false, v => s.SendWindowsShortcutsToRemote = v == null ? null : v == remoteShortcuts);
            BoolSetting(g, "Admin / console session", s.ConnectToAdminSession, i.ConnectToAdminSession, From(x => x.ConnectToAdminSession), v => s.ConnectToAdminSession = v);
            return g;
        }

        private void UpdateProtocolTabs()
        {
            if (_sshTab == null || _rdpTab == null) return;
            if (_protocol?.SelectedItem is ConnectionProtocol p)
            {
                _sshTab.Visibility = p == ConnectionProtocol.SSH ? Visibility.Visible : Visibility.Collapsed;
                _rdpTab.Visibility = p == ConnectionProtocol.RDP ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // ------------------------------------------------------------- save

        private void Commit()
        {
            var name = _name?.Text.Trim() ?? "";
            if (name.Length == 0) { Error("Name is required."); return; }

            int? port = null;
            if (_node is ConnectionEntry)
            {
                if (string.IsNullOrWhiteSpace(_host!.Text)) { Error("Host name is required."); return; }
                if (_port!.Text.Trim().Length > 0)
                {
                    if (!int.TryParse(_port.Text.Trim(), out var p) || p < 1 || p > 65535) { Error("Port must be 1-65535."); return; }
                    port = p;
                }
            }

            foreach (var commit in _commits)
            {
                var err = commit();
                if (err != null) { Error(err); return; }
            }

            _node.Name = name;
            _node.Settings = _draft;
            if (_node is GroupNode group)
                group.ColorName = _selectedGroupColor;
            if (_node is ConnectionEntry c)
            {
                c.Protocol = (ConnectionProtocol)_protocol!.SelectedItem;
                c.Host = _host!.Text.Trim();
                c.Port = port;
                c.Notes = string.IsNullOrWhiteSpace(_notes!.Text) ? null : _notes.Text;
                c.CloseTabOnDisconnect = _closeTabOnDisconnect?.IsChecked == true;
            }
            _node.NotifyDisplayChanged();
            DialogResult = true;
        }

        private void Error(string msg) => MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
