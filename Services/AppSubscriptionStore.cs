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
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public enum SubscriptionKind
    {
        Online = 0,
        Local = 1
    }

    public sealed class AppSubscriptionEntry
    {
        public string Id { get; set; } = "";
        public SubscriptionKind Kind { get; set; } = SubscriptionKind.Online;
        public string Url { get; set; } = "";
        public string Name { get; set; } = "";
        public bool AddToPool { get; set; }
        public DateTime AddedUtc { get; set; }
        public DateTime FetchedUtc { get; set; }
        public int ConfigCount { get; set; }
        public List<string> Configs { get; set; } = new();
    }

    public enum SubscriptionAddResult
    {
        Added,
        DuplicateName,
        DuplicateUrl,
        Full,
        Invalid
    }

    public enum SubscriptionUpdateResult
    {
        Updated,
        Unchanged,
        NotFound,
        Invalid,
        DuplicateName,
        DuplicateUrl
    }

    public static class AppSubscriptionStore
    {
        public const int MaxSubscriptions = 10;
        public const int MaxConfigsPerSubscription = 1000;

        internal static string PathOverride = "";

        private sealed class SubscriptionIndex
        {
            public int Version { get; set; } = 2;
            public List<AppSubscriptionEntry> Entries { get; set; } = new();
        }

        private sealed class SubscriptionPayload
        {
            public string Id { get; set; } = "";
            public List<string> Configs { get; set; } = new();
        }

        private static readonly object _lock = new object();

        private static List<AppSubscriptionEntry>? _cache;
        private static string _cachePath = "";
        private static DateTime _cacheStampUtc;
        private static long _cacheLength = -1;

        private static string StorePath()
            => PathOverride.Length > 0 ? PathOverride : SecureJsonStore.PathFor("app_subscriptions.bin");

        public static List<AppSubscriptionEntry> LoadIndex()
        {
            lock (_lock)
            {
                return LoadMetaCore();
            }
        }

        public static List<AppSubscriptionEntry> Load()
        {
            var list = LoadIndex();
            foreach (var entry in list)
            {
                entry.Configs = LoadConfigs(entry.Id);
                entry.ConfigCount = entry.Configs.Count;
            }
            return list;
        }

        public static List<string> LoadConfigs(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return new List<string>();
            try
            {
                string path = PayloadPath(id);
                if (!File.Exists(path)) return new List<string>();
                string? json = ConfigCache.LoadStringUncached(path);
                if (string.IsNullOrEmpty(json)) return new List<string>();
                var payload = JsonConvert.DeserializeObject<SubscriptionPayload>(json);
                return CleanConfigs(payload?.Configs);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return new List<string>();
            }
        }

        private static string PayloadDir() => StorePath() + ".d";

        private static string FileKey(string id)
        {
            string text = (id ?? "").Trim();
            bool safe = text.Length > 0 && text.Length <= 64;
            if (safe)
            {
                foreach (char c in text)
                {
                    if (char.IsLetterOrDigit(c) || c == '-' || c == '_') continue;
                    safe = false;
                    break;
                }
            }
            if (safe) return text;
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string PayloadPath(string id)
            => Path.Combine(PayloadDir(), FileKey(id) + ".bin");

        private static void SavePayload(string id, IReadOnlyList<string> configs)
        {
            try
            {
                string path = PayloadPath(id);
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var payload = new SubscriptionPayload
                {
                    Id = id,
                    Configs = configs is List<string> list ? list : new List<string>(configs ?? Array.Empty<string>())
                };
                ConfigCache.SaveStringUncached(path, JsonConvert.SerializeObject(payload));
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static void DeletePayload(string id)
        {
            try
            {
                string path = PayloadPath(id);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static bool CacheCurrent(string path, FileInfo info)
            => _cache != null
               && _cachePath == path
               && info.Exists
               && info.LastWriteTimeUtc == _cacheStampUtc
               && info.Length == _cacheLength;

        private static void Remember(string path, List<AppSubscriptionEntry> entries)
        {
            try
            {
                var info = new FileInfo(path);
                _cache = entries;
                _cachePath = path;
                _cacheStampUtc = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
                _cacheLength = info.Exists ? info.Length : -1;
            }
            catch
            {
                _cache = null;
                _cachePath = "";
                _cacheLength = -1;
            }
        }

        private static void Forget(string path)
        {
            if (_cachePath != path) return;
            _cache = null;
            _cachePath = "";
            _cacheStampUtc = default;
            _cacheLength = -1;
        }

        private static List<AppSubscriptionEntry> LoadMetaCore()
        {
            try
            {
                string path = StorePath();
                if (CacheCurrent(path, new FileInfo(path))) return Clone(_cache!);
                if (!File.Exists(path))
                {
                    Forget(path);
                    return new List<AppSubscriptionEntry>();
                }
                string json = ConfigCache.LoadString(path);
                if (string.IsNullOrEmpty(json))
                {
                    BackupUnreadable(path);
                    Forget(path);
                    return new List<AppSubscriptionEntry>();
                }
                JToken token;
                try { token = JToken.Parse(json); }
                catch
                {
                    BackupUnreadable(path);
                    Forget(path);
                    return new List<AppSubscriptionEntry>();
                }
                if (token is JArray array)
                {
                    var legacy = array.ToObject<List<AppSubscriptionEntry>>() ?? new List<AppSubscriptionEntry>();
                    return MigrateLegacy(legacy);
                }
                var index = token.ToObject<SubscriptionIndex>() ?? new SubscriptionIndex();
                var entries = NormalizeMeta(index.Entries, out bool changed);
                if (changed) SaveIndexCore(entries);
                else Remember(path, entries);
                return Clone(entries);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return new List<AppSubscriptionEntry>();
            }
        }

        private static List<AppSubscriptionEntry> NormalizeMeta(IEnumerable<AppSubscriptionEntry> stored, out bool changed)
        {
            changed = false;
            var source = (stored ?? Enumerable.Empty<AppSubscriptionEntry>()).ToList();
            var entries = new List<AppSubscriptionEntry>();
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in source)
            {
                if (entry == null)
                {
                    changed = true;
                    continue;
                }
                string id = (entry.Id ?? "").Trim();
                if (id.Length == 0 || !usedIds.Add(id))
                {
                    id = Guid.NewGuid().ToString("N");
                    usedIds.Add(id);
                    changed = true;
                }
                string url = (entry.Url ?? "").Trim();
                var kind = IsHttpUrl(url) ? SubscriptionKind.Online : SubscriptionKind.Local;
                if (kind == SubscriptionKind.Local && url.Length > 0)
                {
                    url = "";
                    changed = true;
                }
                if (kind != entry.Kind) changed = true;
                if (!string.Equals(url, entry.Url ?? "", StringComparison.Ordinal)) changed = true;
                string name = (entry.Name ?? "").Trim();
                if (!string.Equals(name, entry.Name ?? "", StringComparison.Ordinal)) changed = true;
                int count = entry.Configs != null && entry.Configs.Count > 0
                    ? Math.Min(entry.Configs.Count, MaxConfigsPerSubscription)
                    : Math.Max(0, entry.ConfigCount);
                if (count != entry.ConfigCount) changed = true;
                entries.Add(new AppSubscriptionEntry
                {
                    Id = id,
                    Kind = kind,
                    Url = url,
                    Name = name,
                    AddToPool = entry.AddToPool,
                    AddedUtc = entry.AddedUtc,
                    FetchedUtc = entry.FetchedUtc,
                    ConfigCount = count
                });
                if (entries.Count >= MaxSubscriptions)
                {
                    if (entries.Count < source.Count) changed = true;
                    break;
                }
            }
            return entries;
        }

        private static List<AppSubscriptionEntry> MigrateLegacy(List<AppSubscriptionEntry> stored)
        {
            var entries = new List<AppSubscriptionEntry>();
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in stored)
            {
                if (entry == null) continue;
                string id = (entry.Id ?? "").Trim();
                if (id.Length == 0 || !usedIds.Add(id))
                {
                    id = Guid.NewGuid().ToString("N");
                    usedIds.Add(id);
                }
                string url = (entry.Url ?? "").Trim();
                var kind = IsHttpUrl(url) ? SubscriptionKind.Online : SubscriptionKind.Local;
                if (kind == SubscriptionKind.Local) url = "";
                var configs = CleanConfigs(entry.Configs);
                SavePayload(id, configs);
                entries.Add(new AppSubscriptionEntry
                {
                    Id = id,
                    Kind = kind,
                    Url = url,
                    Name = (entry.Name ?? "").Trim(),
                    AddToPool = entry.AddToPool,
                    AddedUtc = entry.AddedUtc,
                    FetchedUtc = entry.FetchedUtc,
                    ConfigCount = configs.Count
                });
                if (entries.Count >= MaxSubscriptions) break;
            }
            SaveIndexCore(entries);
            return Clone(entries);
        }

        public static SubscriptionAddResult Add(
            SubscriptionKind kind, string name, string url, IReadOnlyList<string> configs, out string id)
        {
            id = "";
            string trimmedName = (name ?? "").Trim();
            if (trimmedName.Length == 0) return SubscriptionAddResult.Invalid;
            string trimmedUrl = kind == SubscriptionKind.Online ? (url ?? "").Trim() : "";
            if (kind == SubscriptionKind.Online && !IsHttpUrl(trimmedUrl)) return SubscriptionAddResult.Invalid;
            var normalized = NormalizeConfigs(configs);
            if (kind == SubscriptionKind.Online && normalized.Count == 0) return SubscriptionAddResult.Invalid;
            if (kind != SubscriptionKind.Online && kind != SubscriptionKind.Local) kind = SubscriptionKind.Local;
            lock (_lock)
            {
                var entries = LoadMetaCore();
                if (entries.Any(e => NameEquals(e.Name, trimmedName))) return SubscriptionAddResult.DuplicateName;
                if (kind == SubscriptionKind.Online
                    && entries.Any(e => e.Kind == SubscriptionKind.Online && SameUrl(e.Url, trimmedUrl)))
                {
                    return SubscriptionAddResult.DuplicateUrl;
                }
                if (entries.Count >= MaxSubscriptions) return SubscriptionAddResult.Full;
                id = Guid.NewGuid().ToString("N");
                SavePayload(id, normalized);
                entries.Add(new AppSubscriptionEntry
                {
                    Id = id,
                    Kind = kind,
                    Url = trimmedUrl,
                    Name = trimmedName,
                    AddedUtc = DateTime.UtcNow,
                    FetchedUtc = DateTime.UtcNow,
                    ConfigCount = normalized.Count
                });
                SaveIndexCore(entries);
                return SubscriptionAddResult.Added;
            }
        }

        public static SubscriptionUpdateResult Update(
            string id, string name, string url, IReadOnlyList<string> configs, out bool changed)
        {
            changed = false;
            string trimmedName = (name ?? "").Trim();
            var normalized = NormalizeConfigs(configs);
            if (trimmedName.Length == 0) return SubscriptionUpdateResult.Invalid;
            string trimmedUrl = (url ?? "").Trim();
            SubscriptionKind newKind;
            if (trimmedUrl.Length == 0)
            {
                newKind = SubscriptionKind.Local;
            }
            else if (IsHttpUrl(trimmedUrl))
            {
                newKind = SubscriptionKind.Online;
            }
            else
            {
                return SubscriptionUpdateResult.Invalid;
            }
            lock (_lock)
            {
                var entries = LoadMetaCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return SubscriptionUpdateResult.NotFound;
                if (entries.Any(e => !SameId(e.Id, id) && NameEquals(e.Name, trimmedName)))
                    return SubscriptionUpdateResult.DuplicateName;
                if (newKind == SubscriptionKind.Online
                    && entries.Any(e => !SameId(e.Id, id)
                                     && e.Kind == SubscriptionKind.Online
                                     && SameUrl(e.Url, trimmedUrl)))
                {
                    return SubscriptionUpdateResult.DuplicateUrl;
                }

                bool nameChanged = !string.Equals(trimmedName, entry.Name, StringComparison.Ordinal);
                bool kindChanged = entry.Kind != newKind;
                bool urlChanged = kindChanged || !SameUrl(trimmedUrl, entry.Url);
                var current = LoadConfigs(entry.Id);
                bool configsChanged = !SameConfigs(current, normalized);
                if (!nameChanged && !urlChanged && !configsChanged) return SubscriptionUpdateResult.Unchanged;

                entry.Name = trimmedName;
                entry.Kind = newKind;
                entry.Url = newKind == SubscriptionKind.Online ? trimmedUrl : "";
                if (configsChanged)
                {
                    SavePayload(entry.Id, normalized);
                    entry.ConfigCount = normalized.Count;
                }
                if (configsChanged || urlChanged) entry.FetchedUtc = DateTime.UtcNow;
                SaveIndexCore(entries);
                changed = true;
                return SubscriptionUpdateResult.Updated;
            }
        }

        public static SubscriptionUpdateResult RenameConfig(string id, string oldRaw, string newRaw)
        {
            string oldText = (oldRaw ?? "").Trim();
            string newText = (newRaw ?? "").Trim();
            if (oldText.Length == 0 || newText.Length == 0) return SubscriptionUpdateResult.Invalid;
            lock (_lock)
            {
                var entries = LoadMetaCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return SubscriptionUpdateResult.NotFound;
                var configs = LoadConfigs(entry.Id);
                string oldKey = ConfigKey(oldText);
                int index = configs.FindIndex(config =>
                    string.Equals(config, oldText, StringComparison.Ordinal)
                    || string.Equals(ConfigKey(config), oldKey, StringComparison.Ordinal));
                if (index < 0) return SubscriptionUpdateResult.NotFound;
                if (string.Equals(configs[index], newText, StringComparison.Ordinal))
                    return SubscriptionUpdateResult.Unchanged;
                var updated = new List<string>(configs);
                updated[index] = newText;
                var normalized = NormalizeConfigs(updated);
                SavePayload(entry.Id, normalized);
                entry.ConfigCount = normalized.Count;
                entry.FetchedUtc = DateTime.UtcNow;
                SaveIndexCore(entries);
                return SubscriptionUpdateResult.Updated;
            }
        }

        public static SubscriptionUpdateResult ReplaceConfig(string id, string oldRaw, string newRaw)
        {
            string oldText = (oldRaw ?? "").Trim();
            string newText = (newRaw ?? "").Trim();
            if (oldText.Length == 0 || newText.Length == 0) return SubscriptionUpdateResult.Invalid;
            lock (_lock)
            {
                var entries = LoadMetaCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return SubscriptionUpdateResult.NotFound;
                var configs = LoadConfigs(entry.Id);
                string oldKey = ConfigKey(oldText);
                int index = configs.FindIndex(config =>
                    string.Equals(config, oldText, StringComparison.Ordinal)
                    || string.Equals(ConfigKey(config), oldKey, StringComparison.Ordinal));
                if (index < 0) return SubscriptionUpdateResult.NotFound;
                if (string.Equals(configs[index], newText, StringComparison.Ordinal))
                    return SubscriptionUpdateResult.Unchanged;
                string newKey = ConfigKey(newText);
                for (int i = 0; i < configs.Count; i++)
                {
                    if (i == index) continue;
                    if (string.Equals(ConfigKey(configs[i]), newKey, StringComparison.Ordinal))
                        return SubscriptionUpdateResult.Invalid;
                }
                configs[index] = newText;
                SavePayload(entry.Id, configs);
                entry.ConfigCount = configs.Count;
                entry.FetchedUtc = DateTime.UtcNow;
                SaveIndexCore(entries);
                return SubscriptionUpdateResult.Updated;
            }
        }

        public static bool Remove(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (_lock)
            {
                var entries = LoadMetaCore();
                int removed = entries.RemoveAll(e => SameId(e.Id, id));
                if (removed == 0) return false;
                DeletePayload(id);
                SaveIndexCore(entries);
                return true;
            }
        }

        public static bool Move(string id, int newIndex)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (_lock)
            {
                var entries = LoadMetaCore();
                int from = entries.FindIndex(e => SameId(e.Id, id));
                if (from < 0) return false;
                if (entries.Count <= 1) return true;
                int target = Math.Max(0, Math.Min(entries.Count - 1, newIndex));
                if (target == from) return true;
                var entry = entries[from];
                entries.RemoveAt(from);
                entries.Insert(target, entry);
                SaveIndexCore(entries);
                return true;
            }
        }

        public static bool SetAddToPool(string id, bool addToPool)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (_lock)
            {
                var entries = LoadMetaCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return false;
                if (entry.AddToPool == addToPool) return true;
                entry.AddToPool = addToPool;
                SaveIndexCore(entries);
                return true;
            }
        }

        public static AppSubscriptionEntry? FindMeta(string id)
            => LoadIndex().FirstOrDefault(e => SameId(e.Id, id));

        public static AppSubscriptionEntry? Find(string id)
        {
            var entry = FindMeta(id);
            if (entry == null) return null;
            entry.Configs = LoadConfigs(entry.Id);
            entry.ConfigCount = entry.Configs.Count;
            return entry;
        }

        public static List<AppSubscriptionEntry> PoolEntries()
            => LoadIndex().Where(e => e.AddToPool && e.ConfigCount > 0).ToList();

        public static List<AppSubscriptionEntry> PoolSubscriptions()
            => Load().Where(e => e.AddToPool && e.Configs.Count > 0).ToList();

        public static void ReleaseCache()
        {
            lock (_lock)
            {
                string path = _cachePath;
                _cache = null;
                _cachePath = "";
                _cacheStampUtc = default;
                _cacheLength = -1;
                if (path.Length > 0) ConfigCache.Forget(path);
            }
        }

        public static bool NameExists(string name, string excludeId = "")
        {
            string wanted = (name ?? "").Trim();
            if (wanted.Length == 0) return false;
            return LoadIndex().Any(e => !SameId(e.Id, excludeId) && NameEquals(e.Name, wanted));
        }

        public static bool UrlExists(string url, string excludeId = "")
        {
            if (!IsHttpUrl(url)) return false;
            return LoadIndex().Any(e => e.Kind == SubscriptionKind.Online
                                && !SameId(e.Id, excludeId)
                                && SameUrl(e.Url, url));
        }

        public static bool SameId(string first, string second)
            => string.Equals((first ?? "").Trim(), (second ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        private static bool NameEquals(string first, string second)
            => string.Equals((first ?? "").Trim(), (second ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        public static bool IsHttpUrl(string url)
        {
            if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var uri)) return false;
            return uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        public static bool SameUrl(string first, string second)
            => string.Equals((first ?? "").Trim(), (second ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        internal static List<string> NormalizeConfigs(IEnumerable<string> configs)
            => NormalizeConfigs(configs, MaxConfigsPerSubscription);

        private static List<string> CleanConfigs(IEnumerable<string> configs)
        {
            var list = new List<string>();
            if (configs == null) return list;
            foreach (var item in configs)
            {
                string text = (item ?? "").Trim();
                if (text.Length == 0) continue;
                list.Add(text);
                if (list.Count >= MaxConfigsPerSubscription) break;
            }
            return list;
        }

        internal static List<string> NormalizeConfigs(IEnumerable<string> configs, int max)
        {
            var list = new List<string>();
            if (configs == null || max <= 0) return list;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in configs)
            {
                string text = (item ?? "").Trim();
                if (text.Length == 0) continue;
                string key = ConfigKey(text);
                if (!seen.Add(key)) continue;
                list.Add(text);
                if (list.Count >= max) break;
            }
            return list;
        }

        private static bool SameConfigs(IReadOnlyList<string> first, IReadOnlyList<string> second)
        {
            if (first == null || second == null || first.Count != second.Count) return false;
            var keys = new HashSet<string>(first.Select(ConfigKey), StringComparer.Ordinal);
            foreach (var item in second)
            {
                if (!keys.Contains(ConfigKey(item))) return false;
            }
            return true;
        }

        private static string ConfigKey(string raw)
        {
            string text = (raw ?? "").Trim();
            string key = XrayLinkParser.ConfigIdentity(text);
            return key.Length > 0 ? key : text;
        }

        private static void SaveIndexCore(List<AppSubscriptionEntry> entries)
        {
            try
            {
                string path = StorePath();
                foreach (var entry in entries)
                {
                    entry.Configs = new List<string>();
                    if (entry.ConfigCount < 0) entry.ConfigCount = 0;
                }
                SecureJsonStore.Save(path, new SubscriptionIndex { Entries = entries });
                Remember(path, entries);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static void BackupUnreadable(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
                File.Move(path, backup, overwrite: true);
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    foreach (string old in Directory.GetFiles(dir, Path.GetFileName(path) + ".corrupt-*.bak")
                                                   .OrderByDescending(File.GetLastWriteTimeUtc)
                                                   .Skip(2))
                    {
                        try { File.Delete(old); } catch { }
                    }
                }
                SimpleLogger.Log($"[Subscriptions] Unreadable store moved to {Path.GetFileName(backup)}.");
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static List<AppSubscriptionEntry> Clone(List<AppSubscriptionEntry> entries)
        {
            var copy = new List<AppSubscriptionEntry>(entries.Count);
            foreach (var entry in entries)
            {
                copy.Add(new AppSubscriptionEntry
                {
                    Id = entry.Id,
                    Kind = entry.Kind,
                    Url = entry.Url,
                    Name = entry.Name,
                    AddToPool = entry.AddToPool,
                    AddedUtc = entry.AddedUtc,
                    FetchedUtc = entry.FetchedUtc,
                    ConfigCount = entry.ConfigCount,
                    Configs = new List<string>(entry.Configs ?? new List<string>())
                });
            }
            return copy;
        }
    }
}
