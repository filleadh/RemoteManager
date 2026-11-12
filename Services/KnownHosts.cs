using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace RemoteManager.Services
{
    /// <summary>
    /// Trust-on-first-use store for SSH host keys (like PuTTY's registry cache / OpenSSH known_hosts).
    /// Key: "host:port". Value: "algorithm SHA256:fingerprint".
    /// </summary>
    public static class KnownHosts
    {
        private static readonly object Gate = new();
        private static string FilePath => Path.Combine(ConnectionStore.AppDataDir, "known_hosts.json");
        private static Dictionary<string, string>? _cache;

        public enum Result { Match, Unknown, Changed }

        public static Result Check(string host, int port, string fingerprint, out string? stored)
        {
            lock (Gate)
            {
                var map = LoadMap();
                if (!map.TryGetValue(Key(host, port), out stored)) return Result.Unknown;
                return string.Equals(stored, fingerprint, StringComparison.Ordinal) ? Result.Match : Result.Changed;
            }
        }

        public static void Trust(string host, int port, string fingerprint)
        {
            lock (Gate)
            {
                var map = LoadMap();
                map[Key(host, port)] = fingerprint;
                Directory.CreateDirectory(ConnectionStore.AppDataDir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }));
            }
        }

        private static string Key(string host, int port) => $"{host.Trim().ToLowerInvariant()}:{port}";

        private static Dictionary<string, string> LoadMap()
        {
            if (_cache != null) return _cache;
            try
            {
                _cache = File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new()
                    : new();
            }
            catch
            {
                _cache = new();
            }
            return _cache;
        }
    }
}
