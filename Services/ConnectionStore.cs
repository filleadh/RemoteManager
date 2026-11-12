using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteManager.Models;

namespace RemoteManager.Services
{
    /// <summary>Loads/saves the connection tree to %APPDATA%\RemoteManager\connections.json.</summary>
    public static class ConnectionStore
    {
        public static string AppDataDir { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RemoteManager");

        public static string LocalDataDir { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteManager");

        public static string FilePath => Path.Combine(AppDataDir, "connections.json");

        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter() },
        };

        public static GroupNode Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var root = JsonSerializer.Deserialize<TreeNodeBase>(File.ReadAllText(FilePath), Json) as GroupNode;
                    if (root != null)
                    {
                        root.Parent = null;
                        root.FixParents();
                        return root;
                    }
                }
            }
            catch (Exception ex)
            {
                // Keep the unreadable file for inspection instead of overwriting it.
                var bad = FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                try { File.Copy(FilePath, bad, true); } catch { /* ignore */ }
                System.Windows.MessageBox.Show(
                    $"Could not read connections.json ({ex.Message}).\nA copy was saved as:\n{bad}",
                    "Remote Manager", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            }
            return CreateSample();
        }

        public static void Save(GroupNode root)
        {
            Directory.CreateDirectory(AppDataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize<TreeNodeBase>(root, Json));
            if (File.Exists(FilePath))
                File.Replace(tmp, FilePath, FilePath + ".bak");
            else
                File.Move(tmp, FilePath);
        }

        private static GroupNode CreateSample()
        {
            var root = new GroupNode { Name = "Connections" };
            var linux = new GroupNode { Name = "Linux Servers" };
            linux.Settings.Username = "admin";
            var windows = new GroupNode { Name = "Windows Servers" };
            windows.Settings.ResizeMode = RdpResizeMode.Dynamic;
            root.Add(linux);
            root.Add(windows);
            linux.Add(new ConnectionEntry { Name = "example-linux", Host = "linux01.example.local", Protocol = ConnectionProtocol.SSH });
            windows.Add(new ConnectionEntry { Name = "example-windows", Host = "win01.example.local", Protocol = ConnectionProtocol.RDP });
            return root;
        }
    }
}
