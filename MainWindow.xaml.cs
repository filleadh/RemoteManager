using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RemoteManager.Dialogs;
using RemoteManager.Models;
using RemoteManager.Services;
using RemoteManager.Sessions;

namespace RemoteManager
{
    public partial class MainWindow : Window
    {
        private readonly GroupNode _root;
        private readonly ObservableCollection<SessionTab> _tabs = new();
        private Point _dragStart;
        private TreeNodeBase? _dragNode;

        public MainWindow()
        {
            InitializeComponent();
            _root = ConnectionStore.Load();
            _root.IsExpanded = true;
            Tree.ItemsSource = new[] { _root };
            TabStrip.ItemsSource = _tabs;
            Closing += OnClosing;
        }

        // ================================================================== tree helpers

        private TreeNodeBase? Selected => Tree.SelectedItem as TreeNodeBase;

        /// <summary>The group new items go into: the selected group, or the selected connection's group.</summary>
        private GroupNode TargetGroup => Selected switch
        {
            GroupNode g => g,
            ConnectionEntry c => c.Parent ?? _root,
            _ => _root,
        };

        private void Save()
        {
            try { ConnectionStore.Save(_root); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save connections: " + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Status(string text) => StatusText.Text = text;

        private void Select(TreeNodeBase node)
        {
            for (var p = node.Parent; p != null; p = p.Parent) p.IsExpanded = true;
            node.IsSelected = true;
        }

        // ================================================================== tree commands

        private void NewConnection_Click(object sender, RoutedEventArgs e)
        {
            ClearFilter();
            var group = TargetGroup;
            var entry = new ConnectionEntry { Name = "New connection", Parent = group };
            if (new NodeEditorWindow(this, entry).ShowDialog() != true) return;
            group.Add(entry);
            group.IsExpanded = true;
            Select(entry);
            Save();
        }

        private void NewGroup_Click(object sender, RoutedEventArgs e)
        {
            ClearFilter();
            var parent = TargetGroup;
            var group = new GroupNode { Name = "New group", Parent = parent };
            if (new NodeEditorWindow(this, group).ShowDialog() != true) return;
            parent.Add(group);
            parent.IsExpanded = true;
            Select(group);
            Save();
        }

        private void Edit_Click(object sender, RoutedEventArgs e)
        {
            var node = Selected;
            if (node == null) return;
            if (new NodeEditorWindow(this, node).ShowDialog() != true) return;
            foreach (var t in _tabs.Where(t => ReferenceEquals(t.Entry, node))) t.Refresh();
            Save();
            Status("Saved. Open sessions pick up changed settings on reconnect.");
        }

        private void ApplicationProperties_Click(object sender, RoutedEventArgs e)
        {
            new ApplicationPropertiesWindow(this, _root).ShowDialog();
        }

        private void Duplicate_Click(object sender, RoutedEventArgs e)
        {
            if (Selected is not ConnectionEntry c || c.Parent == null) return;
            var copy = new ConnectionEntry
            {
                Name = c.Name + " (copy)",
                Protocol = c.Protocol,
                Host = c.Host,
                Port = c.Port,
                Notes = c.Notes,
                Settings = c.Settings.Clone(),
            };
            var parent = c.Parent;
            copy.Parent = parent;
            parent.Children.Insert(parent.Children.IndexOf(c) + 1, copy);
            Select(copy);
            Save();
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var node = Selected;
            if (node == null) return;
            if (node is GroupNode { IsRoot: true })
            {
                MessageBox.Show(this, "The top-level folder holds the global defaults and can't be deleted.", Title);
                return;
            }
            var what = node is GroupNode g
                ? $"group \"{node.Name}\" and everything in it ({CountConnections(g)} connection(s))"
                : $"connection \"{node.Name}\"";
            if (MessageBox.Show(this, $"Delete {what}?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                != MessageBoxResult.Yes) return;
            node.Parent!.Children.Remove(node);
            Save();
        }

        private static int CountConnections(GroupNode g) =>
            g.Children.Sum(c => c is GroupNode sub ? CountConnections(sub) : 1);

        private void Connect_Click(object sender, RoutedEventArgs e)
        {
            if (Selected is ConnectionEntry c) OpenSession(c);
        }

        private void Tree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject) == null) return;
            if (Selected is ConnectionEntry c)
            {
                OpenSession(c);
                e.Handled = true;
            }
        }

        private void Tree_KeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter: Connect_Click(sender, e); e.Handled = true; break;
                case Key.F2: Edit_Click(sender, e); e.Handled = true; break;
                case Key.Delete: Delete_Click(sender, e); e.Handled = true; break;
            }
        }

        private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            switch (e.NewValue)
            {
                case SessionTab session:
                    Status($"{session.Entry.Name}: {session.View.State}");
                    if (_tabs.Contains(session)) TabStrip.SelectedItem = session;
                    break;
                case ConnectionEntry connection:
                    Status(connection.Subtitle);
                    var target = connection.Sessions.FirstOrDefault(t => ReferenceEquals(t, TabStrip.SelectedItem)) ??
                        connection.Sessions.LastOrDefault(t => t.View.State is SessionState.Connected or SessionState.Connecting) ??
                        connection.Sessions.LastOrDefault();
                    if (target != null) TabStrip.SelectedItem = target;
                    break;
                default:
                    Status("Ready");
                    break;
            }
        }

        private void Tree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Select the item under the cursor so the context menu acts on it.
            var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
            if (item != null) { item.IsSelected = true; item.Focus(); }
        }

        // ------------------------------------------------------------------ filter

        private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            var q = FilterBox.Text.Trim();
            if (q.Length == 0)
            {
                Tree.ItemsSource = new[] { _root };
                return;
            }
            Tree.ItemsSource = AllConnections(_root)
                .Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            c.Host.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private void ClearFilter()
        {
            if (FilterBox.Text.Length > 0) FilterBox.Text = "";
        }

        private static IEnumerable<ConnectionEntry> AllConnections(GroupNode g)
        {
            foreach (var n in g.Children)
            {
                if (n is ConnectionEntry c) yield return c;
                else if (n is GroupNode sub) foreach (var x in AllConnections(sub)) yield return x;
            }
        }

        // ------------------------------------------------------------------ drag & drop (move into groups)

        private void Tree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStart = e.GetPosition(Tree);
            var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
            _dragNode = item?.DataContext as TreeNodeBase;
        }

        private void Tree_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragNode == null || FilterBox.Text.Length > 0) return;
            if (_dragNode is GroupNode { IsRoot: true }) return;
            var d = e.GetPosition(Tree) - _dragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var node = _dragNode;
            _dragNode = null;
            DragDrop.DoDragDrop(Tree, new DataObject(typeof(TreeNodeBase), node), DragDropEffects.Move);
        }

        private GroupNode? DropTarget(DragEventArgs e, out TreeNodeBase? dragged)
        {
            dragged = e.Data.GetData(typeof(TreeNodeBase)) as TreeNodeBase;
            if (dragged == null) return null;
            var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
            var over = item?.DataContext as TreeNodeBase;
            var target = over as GroupNode ?? over?.Parent;
            if (target == null || ReferenceEquals(target, dragged)) return null;
            if (dragged is GroupNode g && target.IsDescendantOf(g)) return null;
            return target;
        }

        private void Tree_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DropTarget(e, out _) != null ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }

        private void Tree_Drop(object sender, DragEventArgs e)
        {
            var target = DropTarget(e, out var node);
            if (target == null || node?.Parent == null || ReferenceEquals(node.Parent, target)) return;
            node.Parent.Children.Remove(node);
            target.Add(node);
            target.IsExpanded = true;
            Select(node);
            Save();
            Status($"Moved \"{node.Name}\" to \"{target.Name}\" — it now inherits that group's settings.");
        }

        // ================================================================== quick connect

        private void QuickHost_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            var text = QuickHost.Text.Trim();
            if (text.Length == 0) return;

            var entry = new ConnectionEntry
            {
                Protocol = QuickProtocol.SelectedIndex == 1 ? ConnectionProtocol.RDP : ConnectionProtocol.SSH,
                Parent = _root, // inherits global defaults, but isn't saved
            };
            var at = text.LastIndexOf('@');
            if (at > 0) { entry.Settings.Username = text[..at]; text = text[(at + 1)..]; }
            var colon = text.LastIndexOf(':');
            if (colon > 0 && int.TryParse(text[(colon + 1)..], out var port)) { entry.Port = port; text = text[..colon]; }
            entry.Host = text;
            entry.Name = text;
            OpenSession(entry);
            e.Handled = true;
        }

        // ================================================================== sessions / tabs

        private void OpenSession(ConnectionEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Host))
            {
                MessageBox.Show(this, "This connection has no host name.", Title);
                return;
            }

            SessionView view = entry.Protocol == ConnectionProtocol.SSH
                ? new SshSessionView(entry)
                : new RdpSessionView(entry);

            var tab = new SessionTab(view);
            view.StateChanged += (_, _) =>
            {
                entry.NotifySessionSummary();
                Status($"{entry.Name}: {view.State}");
                if (view.State == SessionState.Disconnected && entry.CloseTabOnDisconnect && _tabs.Contains(tab))
                    CloseTab(tab);
            };
            SessionHost.Children.Add(view);
            _tabs.Add(tab);
            entry.Sessions.Add(tab);
            entry.IsExpanded = true;
            TabStrip.SelectedItem = tab; // makes it visible before it connects, so it gets a real size
            view.Start();
            EmptyHint.Visibility = Visibility.Collapsed;
        }

        private void TabStrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var selected = TabStrip.SelectedItem as SessionTab;
            // Hide, don't remove: removing a view from the visual tree would tear down its HWND (and the session).
            foreach (var t in _tabs)
                t.View.Visibility = ReferenceEquals(t, selected) ? Visibility.Visible : Visibility.Collapsed;
            if (selected != null)
            {
                Title = $"{selected.Entry.Name} — Remote Manager";
                SelectSessionInTree(selected);
                Dispatcher.BeginInvoke(new Action(() => selected.View.FocusSession()), System.Windows.Threading.DispatcherPriority.Input);
            }
            else Title = "Remote Manager";
        }

        private void CloseTab(SessionTab tab)
        {
            var index = _tabs.IndexOf(tab);
            tab.View.Dispose();
            SessionHost.Children.Remove(tab.View);
            _tabs.Remove(tab);
            tab.Entry.Sessions.Remove(tab);
            if (_tabs.Count > 0) TabStrip.SelectedIndex = Math.Min(index, _tabs.Count - 1);
            else EmptyHint.Visibility = Visibility.Visible;
        }

        private void TabCloseButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is SessionTab tab) CloseTab(tab);
            e.Handled = true;
        }

        private void TabStrip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (item?.DataContext is not SessionTab tab) return;
            if (e.ChangedButton == MouseButton.Middle) { CloseTab(tab); e.Handled = true; }
            else if (e.ChangedButton == MouseButton.Right) TabStrip.SelectedItem = tab;
        }

        private void TabReconnect_Click(object sender, RoutedEventArgs e) => (TabStrip.SelectedItem as SessionTab)?.View.Reconnect();
        private void TabDisconnect_Click(object sender, RoutedEventArgs e) => (TabStrip.SelectedItem as SessionTab)?.View.Disconnect();

        private void TabDuplicate_Click(object sender, RoutedEventArgs e)
        {
            if (TabStrip.SelectedItem is SessionTab t) OpenSession(t.Entry);
        }

        private void TabClose_Click(object sender, RoutedEventArgs e)
        {
            if (TabStrip.SelectedItem is SessionTab t) CloseTab(t);
        }

        private void TabCloseOthers_Click(object sender, RoutedEventArgs e)
        {
            if (TabStrip.SelectedItem is not SessionTab keep) return;
            foreach (var t in _tabs.Where(t => !ReferenceEquals(t, keep)).ToList()) CloseTab(t);
        }

        private void SelectSessionInTree(SessionTab session)
        {
            if (FilterBox.Text.Length == 0)
            {
                for (var group = session.Entry.Parent; group != null; group = group.Parent) group.IsExpanded = true;
                session.Entry.IsExpanded = true;
            }
            Tree.UpdateLayout();
            var item = FindTreeItem(Tree, session);
            if (item != null)
            {
                item.IsSelected = true;
                item.Focus();
            }
        }

        private static TreeViewItem? FindTreeItem(ItemsControl parent, object target)
        {
            parent.UpdateLayout();
            foreach (var item in parent.Items)
            {
                var container = parent.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
                if (ReferenceEquals(item, target)) return container;
                if (container != null)
                {
                    var match = FindTreeItem(container, target);
                    if (match != null) return match;
                }
            }
            return null;
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            var live = _tabs.Count(t => t.View.State is SessionState.Connected or SessionState.Connecting);
            if (live > 0 && MessageBox.Show(this, $"Close {live} open session(s) and exit?", "Remote Manager",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            {
                e.Cancel = true;
                return;
            }
            Save();
            foreach (var t in _tabs.ToList()) t.View.Dispose();
        }

        // ================================================================== util

        private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
        {
            while (d != null && d is not T)
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }
    }
}
