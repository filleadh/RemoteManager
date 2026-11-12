using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RemoteManager.Models;
using RemoteManager.Services;

namespace RemoteManager.Dialogs
{
    public sealed class ApplicationPropertiesWindow : Window
    {
        private readonly ListBox _keys = new();

        public ApplicationPropertiesWindow(Window owner, GroupNode root)
        {
            Owner = owner;
            Title = "Application properties";
            Width = 760;
            Height = 560;
            MinWidth = 600;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var content = new StackPanel { Margin = new Thickness(14) };
            content.Children.Add(new TextBlock { Text = "Application data", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            AddPathRow(content, "Settings folder", ConnectionStore.AppDataDir, ConnectionStore.AppDataDir);
            AddPathRow(content, "Connections", ConnectionStore.FilePath, ConnectionStore.AppDataDir);
            AddPathRow(content, "SSH known hosts", Path.Combine(ConnectionStore.AppDataDir, "known_hosts.json"), ConnectionStore.AppDataDir);
            var terminalProfile = Path.Combine(ConnectionStore.LocalDataDir, "WebView2");
            AddPathRow(content, "Terminal profile", terminalProfile, terminalProfile);

            content.Children.Add(new TextBlock { Text = "SSH private keys", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) });
            content.Children.Add(new TextBlock
            {
                Text = "Key paths are configured per connection or inherited from a group. Keys are not copied into the application data folder.",
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
            });

            foreach (var key in FindKeys(root)) _keys.Items.Add(key);
            _keys.DisplayMemberPath = nameof(KeyLocation.Display);
            _keys.MinHeight = 100;
            content.Children.Add(_keys);

            var showKey = new Button { Content = "Show selected key in Explorer", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
            showKey.Click += (_, _) =>
            {
                if (_keys.SelectedItem is KeyLocation key) ShowFile(key.Path);
            };
            content.Children.Add(showKey);

            var close = new Button { Content = "Close", IsCancel = true, Width = 90, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            content.Children.Add(close);

            Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private static void AddPathRow(Panel parent, string label, string value, string folder)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var path = new TextBox { Text = value, IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center };
            var open = new Button { Content = "Open", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
            open.Click += (_, _) => OpenFolder(folder);
            Grid.SetColumn(path, 1);
            Grid.SetColumn(open, 2);
            row.Children.Add(name);
            row.Children.Add(path);
            row.Children.Add(open);
            parent.Children.Add(row);
        }

        private static IEnumerable<KeyLocation> FindKeys(GroupNode root)
        {
            return AllConnections(root)
                .Select(connection => new KeyLocation(connection.Name, EffectiveSettings.For(connection).PrivateKeyPath))
                .Where(key => !string.IsNullOrWhiteSpace(key.Path))
                .GroupBy(key => key.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First());
        }

        private static IEnumerable<ConnectionEntry> AllConnections(GroupNode group)
        {
            foreach (var node in group.Children)
            {
                if (node is ConnectionEntry connection) yield return connection;
                else if (node is GroupNode child)
                    foreach (var nested in AllConnections(child)) yield return nested;
            }
        }

        private static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open folder:\n{ex.Message}", "Application properties", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static void ShowFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                else
                    OpenFolder(Path.GetDirectoryName(path) ?? ConnectionStore.AppDataDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not show key file:\n{ex.Message}", "Application properties", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private sealed record KeyLocation(string Name, string Path)
        {
            public string Display => $"{Name}    {Path}";
        }
    }
}