using System.Windows;
using RemoteManager.Models;

namespace RemoteManager.Sessions
{
    /// <summary>Tab-strip item (kept separate from the UIElement so the ListBox templates it).</summary>
    public sealed class SessionTab : ObservableObject
    {
        public SessionTab(SessionView view)
        {
            View = view;
            view.StateChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(StateColor));
                OnPropertyChanged(nameof(ToolTip));
                OnPropertyChanged(nameof(TitleFontStyle));
                OnPropertyChanged(nameof(TitleFontWeight));
                OnPropertyChanged(nameof(TitleOpacity));
            };
            view.TitleChanged += (_, _) => { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(ToolTip)); };
        }

        public SessionView View { get; }
        public ConnectionEntry Entry => View.Entry;

        public string Title
        {
            get
            {
                var index = Entry.Sessions.IndexOf(this);
                return Entry.Sessions.Count > 1 ? $"{Entry.Name} ({index + 1})" : Entry.Name;
            }
        }

        public string ProtocolBadge => Entry.ProtocolBadge;
        public string IconColor => Entry.IconColor;

        public string StateColor => View.State switch
        {
            SessionState.Connected => "#2EA043",
            SessionState.Connecting => "#D29922",
            _ => "#D1242F",
        };

        public FontStyle TitleFontStyle => View.State == SessionState.Connected
            ? FontStyles.Normal
            : FontStyles.Italic;

        public FontWeight TitleFontWeight => View.State == SessionState.Connected
            ? FontWeights.Normal
            : FontWeights.SemiBold;

        public double TitleOpacity => View.State == SessionState.Connected ? 1.0 : 0.72;

        public string ToolTip =>
            $"{Entry.Protocol} {Entry.Host}:{Entry.EffectivePort} — {View.State}" +
            (string.IsNullOrEmpty(View.RemoteTitle) ? "" : $"\n{View.RemoteTitle}");

        public void Refresh()
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(ProtocolBadge));
            OnPropertyChanged(nameof(IconColor));
            OnPropertyChanged(nameof(ToolTip));
            OnPropertyChanged(nameof(TitleFontStyle));
            OnPropertyChanged(nameof(TitleFontWeight));
            OnPropertyChanged(nameof(TitleOpacity));
        }
    }
}
