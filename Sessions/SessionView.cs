using System;
using System.Windows.Controls;
using RemoteManager.Models;

namespace RemoteManager.Sessions
{
    public enum SessionState { Connecting, Connected, Disconnected, Failed }

    /// <summary>
    /// Base for one live session. All session views stay alive in the main window
    /// (hidden when not selected) so switching tabs never disconnects anything.
    /// </summary>
    public abstract class SessionView : UserControl, IDisposable
    {
        protected SessionView(ConnectionEntry entry)
        {
            Entry = entry;
            Settings = EffectiveSettings.For(entry);
            Focusable = false;
        }

        public ConnectionEntry Entry { get; }
        protected EffectiveSettings Settings { get; private set; }

        public SessionState State { get; private set; } = SessionState.Connecting;
        public string RemoteTitle { get; private set; } = "";

        public event EventHandler? StateChanged;
        public event EventHandler? TitleChanged;

        protected void SetState(SessionState state)
        {
            if (State == state) return;
            State = state;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        protected void SetRemoteTitle(string title)
        {
            RemoteTitle = title;
            TitleChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Re-read settings (they may have been edited) before a reconnect.</summary>
        protected void RefreshSettings() => Settings = EffectiveSettings.For(Entry);

        public abstract void Start();
        public abstract void Reconnect();
        public abstract void Disconnect();
        public abstract void FocusSession();
        public abstract void Dispose();
    }
}
