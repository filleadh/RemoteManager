using System.Windows;
using System.Windows.Threading;

namespace RemoteManager
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnUnhandled;
        }

        private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.Message, "Remote Manager — unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true; // keep other sessions alive
        }
    }
}
