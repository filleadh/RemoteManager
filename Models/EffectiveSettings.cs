using System;

namespace RemoteManager.Models
{
    /// <summary>
    /// Settings after walking node -> parent -> ... -> root. The first non-null value wins;
    /// if nothing in the chain sets a value, the built-in default here is used.
    /// </summary>
    public sealed class EffectiveSettings
    {
        public string Username { get; init; } = "";
        public string Domain { get; init; } = "";
        public string? EncryptedPassword { get; init; }
        public bool AlwaysPromptForPassword { get; init; }
        public string PrivateKeyPath { get; init; } = "";

        public string FontFamily { get; init; } = "Cascadia Mono, Consolas, monospace";
        public double FontSize { get; init; } = 14;
        public string ColorScheme { get; init; } = "Dark";
        public string TerminalType { get; init; } = "xterm-256color";
        public int Scrollback { get; init; } = 10000;
        public bool CopyOnSelect { get; init; } = true;

        public RdpResizeMode ResizeMode { get; init; } = RdpResizeMode.Dynamic;
        public int ColorDepth { get; init; } = 32;
        public int FixedWidth { get; init; } = 1600;
        public int FixedHeight { get; init; } = 900;
        public bool RedirectClipboard { get; init; } = true;
        public bool RedirectDrives { get; init; }
        public bool RedirectPrinters { get; init; }
        public bool SendWindowsShortcutsToRemote { get; init; }
        public bool ConnectToAdminSession { get; init; }

        public static readonly EffectiveSettings Defaults = new();

        public static readonly string[] ColorSchemes = { "Dark", "Light", "Campbell", "Solarized Dark", "Dracula" };
        public static readonly string[] TerminalTypes = { "xterm-256color", "xterm", "vt220", "vt100", "linux" };
        public static readonly int[] ColorDepths = { 15, 16, 24, 32 };

        /// <summary>Resolve settings for a node (include the node's own settings).</summary>
        public static EffectiveSettings For(TreeNodeBase? node)
        {
            var d = Defaults;
            return new EffectiveSettings
            {
                Username = Pick(node, s => s.Username) ?? d.Username,
                Domain = Pick(node, s => s.Domain) ?? d.Domain,
                EncryptedPassword = Pick(node, s => s.EncryptedPassword),
                AlwaysPromptForPassword = PickV(node, s => s.AlwaysPromptForPassword) ?? d.AlwaysPromptForPassword,
                PrivateKeyPath = Pick(node, s => s.PrivateKeyPath) ?? d.PrivateKeyPath,
                FontFamily = Pick(node, s => s.FontFamily) ?? d.FontFamily,
                FontSize = PickV(node, s => s.FontSize) ?? d.FontSize,
                ColorScheme = Pick(node, s => s.ColorScheme) ?? d.ColorScheme,
                TerminalType = Pick(node, s => s.TerminalType) ?? d.TerminalType,
                Scrollback = PickV(node, s => s.Scrollback) ?? d.Scrollback,
                CopyOnSelect = PickV(node, s => s.CopyOnSelect) ?? d.CopyOnSelect,
                ResizeMode = PickV(node, s => s.ResizeMode) ?? d.ResizeMode,
                ColorDepth = PickV(node, s => s.ColorDepth) ?? d.ColorDepth,
                FixedWidth = PickV(node, s => s.FixedWidth) ?? d.FixedWidth,
                FixedHeight = PickV(node, s => s.FixedHeight) ?? d.FixedHeight,
                RedirectClipboard = PickV(node, s => s.RedirectClipboard) ?? d.RedirectClipboard,
                RedirectDrives = PickV(node, s => s.RedirectDrives) ?? d.RedirectDrives,
                RedirectPrinters = PickV(node, s => s.RedirectPrinters) ?? d.RedirectPrinters,
                SendWindowsShortcutsToRemote = PickV(node, s => s.SendWindowsShortcutsToRemote) ?? d.SendWindowsShortcutsToRemote,
                ConnectToAdminSession = PickV(node, s => s.ConnectToAdminSession) ?? d.ConnectToAdminSession,
            };
        }

        private static string? Pick(TreeNodeBase? node, Func<InheritableSettings, string?> get)
        {
            for (var n = node; n != null; n = n.Parent)
            {
                var v = get(n.Settings);
                if (!string.IsNullOrEmpty(v)) return v;
            }
            return null;
        }

        private static T? PickV<T>(TreeNodeBase? node, Func<InheritableSettings, T?> get) where T : struct
        {
            for (var n = node; n != null; n = n.Parent)
            {
                var v = get(n.Settings);
                if (v.HasValue) return v;
            }
            return null;
        }

        /// <summary>Human-readable description of where a value comes from (for the editor).</summary>
        public static string SourceOf(TreeNodeBase? node, Func<InheritableSettings, object?> get)
        {
            for (var n = node; n != null; n = n.Parent)
            {
                var v = get(n.Settings);
                if (v is string s ? s.Length > 0 : v != null) return n.Name;
            }
            return "default";
        }
    }
}
