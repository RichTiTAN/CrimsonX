/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace CrimsonX.Services
{
    public static class ConfigCache
    {
        public const int WorkingLimit = 50;

        private static readonly object Sync = new();

        private sealed class Lru<TValue>
        {
            private sealed class Entry
            {
                public DateTime StampUtc;
                public long Length;
                public TValue Value = default!;
            }

            private readonly Dictionary<string, Entry> _map = new(StringComparer.OrdinalIgnoreCase);
            private readonly Queue<string> _order = new();
            private readonly int _limit;
            private readonly Func<TValue, TValue> _store;
            private readonly Func<TValue, TValue> _read;

            public Lru(int limit, Func<TValue, TValue> store, Func<TValue, TValue> read)
            {
                _limit = limit;
                _store = store;
                _read = read;
            }

            public bool TryTake(string path, FileInfo info, out TValue value)
            {
                value = default!;
                if (!_map.TryGetValue(path, out Entry? entry)) return false;
                if (!info.Exists || info.LastWriteTimeUtc != entry.StampUtc || info.Length != entry.Length) return false;
                value = _read(entry.Value);
                return true;
            }

            public void Remember(string path, FileInfo info, TValue value)
            {
                var entry = new Entry { StampUtc = info.LastWriteTimeUtc, Length = info.Length, Value = _store(value) };
                if (_map.ContainsKey(path))
                {
                    _map[path] = entry;
                    return;
                }
                _map[path] = entry;
                _order.Enqueue(path);
                while (_map.Count > _limit && _order.Count > 0)
                    _map.Remove(_order.Dequeue());
            }

            public void Forget(string path)
            {
                _map.Remove(path);
                if (_order.Count > _limit * 4)
                {
                    _order.Clear();
                    foreach (string key in _map.Keys) _order.Enqueue(key);
                }
            }
        }

        private static readonly Lru<string> TextCache = new(32, value => value, value => value);
        private static readonly Lru<List<string>> ListCache = new(8, value => new List<string>(value), value => new List<string>(value));

        public static void Forget(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (Sync)
            {
                TextCache.Forget(path);
                ListCache.Forget(path);
            }
        }

        private static byte[] Encrypt(byte[] plainBytes)
        {
            using var aes = Aes.Create();
            aes.Key = SecureDataKey.Current();
            aes.GenerateIV();
            using var ms = new MemoryStream();
            ms.Write(aes.IV, 0, aes.IV.Length); 
            using (var encryptor = aes.CreateEncryptor(aes.Key, aes.IV))
            using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
            {
                cs.Write(plainBytes, 0, plainBytes.Length);
                cs.FlushFinalBlock();
            }
            return ms.ToArray();
        }

        private static string? TryDecrypt(byte[] data, byte[] key, bool perFileIv)
        {
            try
            {
                int offset = 0;
                byte[] iv = SecureDataKey.LegacyIv;
                if (perFileIv)
                {
                    if (data.Length <= 16) return null;
                    iv = new byte[16];
                    Array.Copy(data, 0, iv, 0, iv.Length);
                    offset = 16;
                }
                using var aes = Aes.Create();
                aes.Key = key;
                aes.IV = iv;
                using var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
                using var ms = new MemoryStream(data, offset, data.Length - offset, false);
                using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
                using var sr = new StreamReader(cs);
                string json = sr.ReadToEnd();
                return string.IsNullOrEmpty(json) ? null : json;
            }
            catch
            {
                return null;
            }
        }

        private static string? DecryptBytes(string path, byte[] data)
        {
            string? json = TryDecrypt(data, SecureDataKey.Current(), true);
            if (json != null) return json;
            json = TryDecrypt(data, SecureDataKey.LegacyKey, true);
            if (json == null) json = TryDecrypt(data, SecureDataKey.LegacyKey, false);
            if (json != null) UpgradeFile(path, json);
            return json;
        }

        private static void UpgradeFile(string path, string json)
        {
            if (string.IsNullOrEmpty(path) || SecureDataKey.UsingLegacy()) return;
            try
            {
                WriteAtomic(path, Encrypt(Encoding.UTF8.GetBytes(json)));
                SimpleLogger.Log($"[Cache] {Path.GetFileName(path)} moved to the machine key.");
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static void WriteAtomic(string path, byte[] data)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                throw;
            }
        }

        public static List<string> LoadCache(string path)
        {
            lock (Sync)
            {
                if (!File.Exists(path))
                {
                    ListCache.Forget(path);
                    TextCache.Forget(path);
                    return new List<string>();
                }
                try
                {
                    var info = new FileInfo(path);
                    if (ListCache.TryTake(path, info, out List<string> cached))
                    {
                        return cached;
                    }

                    string? json = LoadString(path);
                    if (string.IsNullOrEmpty(json)) return new List<string>();
                    var list = JsonConvert.DeserializeObject<List<string>>(json);
                    var result = list ?? new List<string>();
                    ListCache.Remember(path, new FileInfo(path), result);
                    return new List<string>(result);
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log($"Failed to load config cache: {ex.Message}");
                    return new List<string>();
                }
            }
        }

        public static int Count(string path)
        {
            lock (Sync)
            {
                return LoadCache(path).Count;
            }
        }

        public static void SaveCache(string path, List<string> newConfigs, bool overwrite = false)
        {
            lock (Sync)
            {
                try
                {
                    var finalConfigs = newConfigs;
                    if (!overwrite)
                    {
                        var existing = LoadCache(path);
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        var merged = new List<string>(newConfigs.Count + existing.Count);
                        foreach (var item in newConfigs)
                        {
                            if (seen.Add(item)) merged.Add(item);
                        }
                        foreach (var old in existing)
                        {
                            if (seen.Add(old)) merged.Add(old);
                        }
                        finalConfigs = merged.Take(WorkingLimit).ToList();
                    }
                    string json = JsonConvert.SerializeObject(finalConfigs);
                    byte[] plainBytes = Encoding.UTF8.GetBytes(json);
                    WriteAtomic(path, Encrypt(plainBytes));
                    var info = new FileInfo(path);
                    TextCache.Remember(path, info, json);
                    ListCache.Remember(path, info, finalConfigs);
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log($"Failed to save config cache: {ex.Message}");
                }
            }
        }

        public static void RemoveFromCache(string path, string configJson)
        {
            lock (Sync)
            {
                try
                {
                    var existing = LoadCache(path);
                    if (existing.Remove(configJson))
                    {
                        SaveCache(path, existing, true);
                    }
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log($"Failed to remove from config cache: {ex.Message}");
                }
            }
        }

        public static string? LoadString(string path)
        {
            lock (Sync)
            {
                if (!File.Exists(path))
                {
                    TextCache.Forget(path);
                    return null;
                }
                try
                {
                    var info = new FileInfo(path);
                    if (TextCache.TryTake(path, info, out string cachedText)) return cachedText;
                    string? json = DecryptBytes(path, File.ReadAllBytes(path));
                    if (!string.IsNullOrEmpty(json))
                        TextCache.Remember(path, new FileInfo(path), json);
                    return json;
                }
                catch { return null; }
            }
        }

        public static bool SaveString(string path, string content) => SaveString(path, content, cache: true);

        private static bool SaveString(string path, string content, bool cache)
        {
            lock (Sync)
            {
                try
                {
                    byte[] plainBytes = Encoding.UTF8.GetBytes(content ?? "");
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    WriteAtomic(path, Encrypt(plainBytes));
                    if (cache && !string.IsNullOrEmpty(content))
                        TextCache.Remember(path, new FileInfo(path), content);
                    else
                        TextCache.Forget(path);
                    ListCache.Forget(path);
                    return true;
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log(ex);
                    return false;
                }
            }
        }

        public static string? LoadStringUncached(string path)
        {
            try
            {
                lock (Sync)
                {
                    if (!File.Exists(path)) return null;
                    return DecryptBytes(path, File.ReadAllBytes(path));
                }
            }
            catch { return null; }
        }

        public static bool SaveStringUncached(string path, string content) => SaveString(path, content, cache: false);
        
        public static Dictionary<string, string> LoadIconCache(string path)
        {
            string? json = LoadString(path);
            if (string.IsNullOrEmpty(json)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var loaded = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
            return loaded == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(loaded, StringComparer.OrdinalIgnoreCase);
        }

        public static void SaveIconCache(string path, Dictionary<string, string> cache)
        {
            SaveString(path, JsonConvert.SerializeObject(cache));
        }
    }
}
