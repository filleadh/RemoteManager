using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using RemoteManager.Sessions;

namespace RemoteManager.Models
{
    public enum ConnectionProtocol { SSH, RDP }

    /// <summary>How an RDP session reacts when its tab is resized.</summary>
    public enum RdpResizeMode
    {
        /// <summary>Send the new resolution to the live session (no reconnect). Host must be Win 8.1 / 2012 R2+.</summary>
        Dynamic,
        /// <summary>Keep the remote resolution, scale the picture to fit.</summary>
        SmartSize,
        /// <summary>Fixed resolution with scrollbars.</summary>
        Fixed
    }

    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(name);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// Every value is nullable: null = "inherit from parent group".
    /// Root group is the last fallback, then built-in defaults (see EffectiveSettings).
    /// </summary>
    public sealed class InheritableSettings
    {
        // Credentials
        public string? Username { get; set; }
        public string? Domain { get; set; }
        /// <summary>DPAPI-encrypted (current Windows user) password, base64.</summary>
        public string? EncryptedPassword { get; set; }
        public bool? AlwaysPromptForPassword { get; set; }
        public string? PrivateKeyPath { get; set; }

        // SSH terminal display
        public string? FontFamily { get; set; }
        public double? FontSize { get; set; }
        public string? ColorScheme { get; set; }
        public string? TerminalType { get; set; }
        public int? Scrollback { get; set; }
        public bool? CopyOnSelect { get; set; }

        // RDP display / redirection
        public RdpResizeMode? ResizeMode { get; set; }
        public int? ColorDepth { get; set; }
        public int? FixedWidth { get; set; }
        public int? FixedHeight { get; set; }
        public bool? RedirectClipboard { get; set; }
        public bool? RedirectDrives { get; set; }
        public bool? RedirectPrinters { get; set; }
        public bool? SendWindowsShortcutsToRemote { get; set; }
        public bool? ConnectToAdminSession { get; set; }

        public InheritableSettings Clone() => (InheritableSettings)MemberwiseClone();
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
    [JsonDerivedType(typeof(GroupNode), "group")]
    [JsonDerivedType(typeof(ConnectionEntry), "connection")]
    public abstract class TreeNodeBase : ObservableObject
    {
        private string _name = "";
        private bool _isExpanded = true;
        private bool _isSelected;

        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get => _name; set => Set(ref _name, value); }
        public InheritableSettings Settings { get; set; } = new();
        public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }

        [JsonIgnore] public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
        [JsonIgnore] public GroupNode? Parent { get; set; }

        /// <summary>Tree display token: a glyph for groups and a protocol label for connections.</summary>
        [JsonIgnore] public abstract string IconGlyph { get; }
        [JsonIgnore] public abstract string IconColor { get; }
        [JsonIgnore] public virtual string Subtitle => "";

        public void NotifyDisplayChanged()
        {
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(IconGlyph));
            OnPropertyChanged(nameof(IconColor));
            OnPropertyChanged(nameof(Subtitle));
        }

        public bool IsDescendantOf(GroupNode group)
        {
            for (var p = Parent; p != null; p = p.Parent)
                if (ReferenceEquals(p, group)) return true;
            return false;
        }
    }

    public sealed class GroupNode : TreeNodeBase
    {
        private string? _colorName;

        public ObservableCollection<TreeNodeBase> Children { get; set; } = new();
        public string? ColorName
        {
            get => _colorName;
            set { if (Set(ref _colorName, value)) OnPropertyChanged(nameof(IconColor)); }
        }

        [JsonIgnore] public bool IsRoot => Parent == null;
        public override string IconGlyph => IsRoot ? "\uE8F1" : "\uE8B7";   // Library / Folder
        public override string IconColor => ColorName switch
        {
            "Blue" => "#3794FF",
            "Green" => "#2EA043",
            "Orange" => "#E3A21A",
            "Red" => "#F14C4C",
            "Teal" => "#00A6A6",
            _ when IsHexColor(ColorName) => ColorName!,
            _ => "#E3A21A",
        };

        private static bool IsHexColor(string? value)
        {
            if (value is not { Length: 7 } || value[0] != '#') return false;
            for (var index = 1; index < value.Length; index++)
                if (!Uri.IsHexDigit(value[index])) return false;
            return true;
        }

        public void Add(TreeNodeBase node)
        {
            node.Parent = this;
            Children.Add(node);
        }

        public void FixParents()
        {
            foreach (var c in Children)
            {
                c.Parent = this;
                if (c is GroupNode g) g.FixParents();
            }
        }
    }

    public sealed class ConnectionEntry : TreeNodeBase
    {
        private ConnectionProtocol _protocol = ConnectionProtocol.SSH;
        private string _host = "";
        private int? _port;

        public ConnectionEntry()
        {
            Sessions.CollectionChanged += (_, _) =>
            {
                foreach (var session in Sessions) session.Refresh();
                NotifySessionSummary();
            };
        }

        public ConnectionProtocol Protocol
        {
            get => _protocol;
            set { if (Set(ref _protocol, value)) NotifyDisplayChanged(); }
        }

        public string Host { get => _host; set { if (Set(ref _host, value)) OnPropertyChanged(nameof(Subtitle)); } }

        /// <summary>Null = protocol default (22 / 3389).</summary>
        public int? Port { get => _port; set { if (Set(ref _port, value)) OnPropertyChanged(nameof(Subtitle)); } }

        public string? Notes { get; set; }
        public bool CloseTabOnDisconnect { get; set; }

        [JsonIgnore] public ObservableCollection<SessionTab> Sessions { get; } = new();
        [JsonIgnore] public int ActiveSessionCount => Sessions.Count(s => s.View.State == SessionState.Connected);
        [JsonIgnore] public int ConnectingSessionCount => Sessions.Count(s => s.View.State == SessionState.Connecting);
        [JsonIgnore] public string SessionCountLabel => Sessions.Count == 0 ? "" : Sessions.Count.ToString();
        [JsonIgnore] public string SessionIndicatorColor => ActiveSessionCount > 0 ? "#2EA043" :
            ConnectingSessionCount > 0 ? "#D29922" : Sessions.Count > 0 ? "#D1242F" : "Transparent";
        [JsonIgnore] public string SessionSummary =>
            $"{Sessions.Count} session(s), {ActiveSessionCount} connected, {ConnectingSessionCount} connecting";

        [JsonIgnore] public int EffectivePort => Port ?? (Protocol == ConnectionProtocol.SSH ? 22 : 3389);

        public void NotifySessionSummary()
        {
            OnPropertyChanged(nameof(ActiveSessionCount));
            OnPropertyChanged(nameof(ConnectingSessionCount));
            OnPropertyChanged(nameof(SessionCountLabel));
            OnPropertyChanged(nameof(SessionIndicatorColor));
            OnPropertyChanged(nameof(SessionSummary));
        }

        public string ProtocolBadge => Protocol.ToString();
        public override string IconGlyph => ProtocolBadge;
        public override string IconColor => Protocol == ConnectionProtocol.SSH ? "#2EA043" : "#3B82F6";
        public override string Subtitle => $"{Protocol}  {Host}:{EffectivePort}";
    }
}
