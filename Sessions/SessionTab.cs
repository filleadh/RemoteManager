using RemoteManager.Models;

namespace RemoteManager.Sessions
{
    /// <summary>Tab-strip item (kept separate from the UIElement so the ListBox templates it).</summary>
    public sealed class SessionTab : ObservableObject
    {
        public SessionTab(SessionView view)
        {
            View = view;
            view.StateChanged += (_, _) => { OnPropertyChanged(nameof(StateColor)); OnPropertyChanged(nameof(ToolTip)); };
            view.TitleChanged += (_, _) => { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(ToolTip)); };
        }

        public SessionView View { get; }
        public ConnectionEntry Entry => View.Entry;

        public string Title => Entry.Name;
        public string IconGlyph => Entry.IconGlyph;
        public string IconColor => Entry.IconColor;

        public string StateColor => View.State switch
        {
            SessionState.Connected => "#2EA043",
            SessionState.Connecting => "#D29922",
            _ => "#D1242F",
        };

        public string ToolTip =>
            $"{Entry.Protocol} {Entry.Host}:{Entry.EffectivePort} — {View.State}" +
            (string.IsNullOrEmpty(View.RemoteTitle) ? "" : $"\n{View.RemoteTitle}");

        public void Refresh()
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(IconGlyph));
            OnPropertyChanged(nameof(IconColor));
            OnPropertyChanged(nameof(ToolTip));
        }
    }
}
