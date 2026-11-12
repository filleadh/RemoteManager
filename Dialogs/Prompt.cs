using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RemoteManager.Dialogs
{
    /// <summary>Small code-only input dialog (text or password).</summary>
    public static class Prompt
    {
        public static string? Ask(Window? owner, string title, string message, bool isPassword, string initial = "")
        {
            var win = new Window
            {
                Title = title,
                Owner = owner,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
                MinWidth = 380,
            };

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });

            Control input;
            if (isPassword)
                input = new PasswordBox { Password = initial, MinWidth = 340 };
            else
                input = new TextBox { Text = initial, MinWidth = 340 };
            panel.Children.Add(input);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
            ok.Click += (_, _) => win.DialogResult = true;
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);

            win.Content = panel;
            win.Loaded += (_, _) => { input.Focus(); Keyboard.Focus(input); };

            if (win.ShowDialog() != true) return null;
            return input is PasswordBox pb ? pb.Password : ((TextBox)input).Text;
        }
    }
}
