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
using Newtonsoft.Json;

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

        private static readonly object _lock = new object();

        private static string StorePath()
            => PathOverride.Length > 0 ? PathOverride : SecureJsonStore.PathFor("app_subscriptions.bin");

        public static List<AppSubscriptionEntry> Load()
        {
            lock (_lock)
            {
                return LoadCore();
            }
        }

        private static List<AppSubscriptionEntry> LoadCore()
        {
            try
            {
                string path = StorePath();
                string json = ConfigCache.LoadString(path);
                if (string.IsNullOrEmpty(json))
                {
                    BackupUnreadable(path);
                    return new List<AppSubscriptionEntry>();
                }
                var stored = JsonConvert.DeserializeObject<List<AppSubscriptionEntry>>(json) ?? new List<AppSubscriptionEntry>();
                var entries = new List<AppSubscriptionEntry>();
                var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool changed = false;
                foreach (var entry in stored)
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
                    var configs = LoadConfigs(entry.Configs);
                    if (configs.Count != (entry.Configs?.Count ?? 0)) changed = true;
                    if (!string.Equals(url, entry.Url ?? "", StringComparison.Ordinal)) changed = true;
                    string name = (entry.Name ?? "").Trim();
                    if (!string.Equals(name, entry.Name ?? "", StringComparison.Ordinal)) changed = true;
                    entries.Add(new AppSubscriptionEntry
                    {
                        Id = id,
                        Kind = kind,
                        Url = url,
                        Name = name,
                        AddToPool = entry.AddToPool,
                        AddedUtc = entry.AddedUtc,
                        FetchedUtc = entry.FetchedUtc,
                        Configs = configs
                    });
                    if (entries.Count >= MaxSubscriptions)
                    {
                        if (entries.Count < stored.Count) changed = true;
                        break;
                    }
                }
                if (changed) SaveCore(entries);
                return Clone(entries);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return new List<AppSubscriptionEntry>();
            }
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
                var entries = LoadCore();
                if (entries.Any(e => NameEquals(e.Name, trimmedName))) return SubscriptionAddResult.DuplicateName;
                if (kind == SubscriptionKind.Online
                    && entries.Any(e => e.Kind == SubscriptionKind.Online && SameUrl(e.Url, trimmedUrl)))
                {
                    return SubscriptionAddResult.DuplicateUrl;
                }
                if (entries.Count >= MaxSubscriptions) return SubscriptionAddResult.Full;
                id = Guid.NewGuid().ToString("N");
                entries.Add(new AppSubscriptionEntry
                {
                    Id = id,
                    Kind = kind,
                    Url = trimmedUrl,
                    Name = trimmedName,
                    AddedUtc = DateTime.UtcNow,
                    FetchedUtc = DateTime.UtcNow,
                    Configs = normalized
                });
                SaveCore(entries);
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
                var entries = LoadCore();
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
                bool configsChanged = !SameConfigs(entry.Configs, normalized);
                if (!nameChanged && !urlChanged && !configsChanged) return SubscriptionUpdateResult.Unchanged;

                entry.Name = trimmedName;
                entry.Kind = newKind;
                entry.Url = newKind == SubscriptionKind.Online ? trimmedUrl : "";
                if (configsChanged) entry.Configs = normalized;
                if (configsChanged || urlChanged) entry.FetchedUtc = DateTime.UtcNow;
                SaveCore(entries);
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
                var entries = LoadCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return SubscriptionUpdateResult.NotFound;
                string oldKey = ConfigKey(oldText);
                int index = entry.Configs.FindIndex(config =>
                    string.Equals(config, oldText, StringComparison.Ordinal)
                    || string.Equals(ConfigKey(config), oldKey, StringComparison.Ordinal));
                if (index < 0) return SubscriptionUpdateResult.NotFound;
                if (string.Equals(entry.Configs[index], newText, StringComparison.Ordinal))
                    return SubscriptionUpdateResult.Unchanged;
                var updated = new List<string>(entry.Configs);
                updated[index] = newText;
                entry.Configs = NormalizeConfigs(updated);
                entry.FetchedUtc = DateTime.UtcNow;
                SaveCore(entries);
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
                var entries = LoadCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return SubscriptionUpdateResult.NotFound;
                string oldKey = ConfigKey(oldText);
                int index = entry.Configs.FindIndex(config =>
                    string.Equals(config, oldText, StringComparison.Ordinal)
                    || string.Equals(ConfigKey(config), oldKey, StringComparison.Ordinal));
                if (index < 0) return SubscriptionUpdateResult.NotFound;
                if (string.Equals(entry.Configs[index], newText, StringComparison.Ordinal))
                    return SubscriptionUpdateResult.Unchanged;
                string newKey = ConfigKey(newText);
                for (int i = 0; i < entry.Configs.Count; i++)
                {
                    if (i == index) continue;
                    if (string.Equals(ConfigKey(entry.Configs[i]), newKey, StringComparison.Ordinal))
                        return SubscriptionUpdateResult.Invalid;
                }
                entry.Configs[index] = newText;
                entry.FetchedUtc = DateTime.UtcNow;
                SaveCore(entries);
                return SubscriptionUpdateResult.Updated;
            }
        }

        public static bool Remove(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (_lock)
            {
                var entries = LoadCore();
                int removed = entries.RemoveAll(e => SameId(e.Id, id));
                if (removed == 0) return false;
                SaveCore(entries);
                return true;
            }
        }

        public static bool Move(string id, int newIndex)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (_lock)
            {
                var entries = LoadCore();
                int from = entries.FindIndex(e => SameId(e.Id, id));
                if (from < 0) return false;
                if (entries.Count <= 1) return true;
                int target = Math.Max(0, Math.Min(entries.Count - 1, newIndex));
                if (target == from) return true;
                var entry = entries[from];
                entries.RemoveAt(from);
                entries.Insert(target, entry);
                SaveCore(entries);
                return true;
            }
        }

        public static bool SetAddToPool(string id, bool addToPool)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (_lock)
            {
                var entries = LoadCore();
                var entry = entries.FirstOrDefault(e => SameId(e.Id, id));
                if (entry == null) return false;
                if (entry.AddToPool == addToPool) return true;
                entry.AddToPool = addToPool;
                SaveCore(entries);
                return true;
            }
        }

        public static AppSubscriptionEntry? Find(string id)
            => Load().FirstOrDefault(e => SameId(e.Id, id));

        public static List<AppSubscriptionEntry> PoolSubscriptions()
            => Load().Where(e => e.AddToPool && e.Configs.Count > 0).ToList();

        public static bool NameExists(string name, string excludeId = "")
        {
            string wanted = (name ?? "").Trim();
            if (wanted.Length == 0) return false;
            return Load().Any(e => !SameId(e.Id, excludeId) && NameEquals(e.Name, wanted));
        }

        public static bool UrlExists(string url, string excludeId = "")
        {
            if (!IsHttpUrl(url)) return false;
            return Load().Any(e => e.Kind == SubscriptionKind.Online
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

        private static List<string> LoadConfigs(IEnumerable<string> configs)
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

        private static void SaveCore(List<AppSubscriptionEntry> entries)
        {
            try
            {
                SecureJsonStore.Save(StorePath(), entries);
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
                    Configs = new List<string>(entry.Configs ?? new List<string>())
                });
            }
            return copy;
        }
    }
}
