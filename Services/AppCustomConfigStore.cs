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
using CrimsonX.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public sealed class AppCustomConfigEntry
    {
        public string Key { get; set; } = "";
        public string Raw { get; set; } = "";
        public string Label { get; set; } = "";
        public bool LabelEdited { get; set; }
        public DateTime SavedUtc { get; set; }
        public string Preview { get; set; } = "";
    }

    public enum CustomConfigSaveResult
    {
        Saved,
        Updated,
        Invalid,
        PoolFull
    }

    public static class AppCustomConfigStore
    {
        public const int MaxEntries = 30;

        private sealed class CustomConfigIndex
        {
            public int Version { get; set; } = 2;
            public List<CustomConfigMeta> Entries { get; set; } = new();
        }

        private sealed class CustomConfigMeta
        {
            public string Key { get; set; } = "";
            public string Label { get; set; } = "";
            public bool LabelEdited { get; set; }
            public DateTime SavedUtc { get; set; }
            public string Preview { get; set; } = "";
        }

        private sealed class CustomConfigPayload
        {
            public string Key { get; set; } = "";
            public string Raw { get; set; } = "";
        }

        private static readonly object _lock = new object();
        private static List<CustomConfigMeta>? _cache;
        private static DateTime _cacheStampUtc;
        private static long _cacheLength;

        private static string StorePath()
        {
            return SecureJsonStore.PathFor("app_custom_configs.bin");
        }

        private static string LegacyStorePath()
        {
            var baseDir = MainWindow.Instance?.GetAppPath("Data\\Apps") ?? "Data\\Apps";
            return Path.Combine(baseDir, "custom_configs.json");
        }
        public static List<AppCustomConfigEntry> Load(AppConfig cfg)
        {
            var list = LoadIndex(cfg);
            foreach (var entry in list)
            {
                entry.Raw = LoadRawByKey(cfg, entry.Key);
            }
            return list;
        }

        public static List<AppCustomConfigEntry> LoadIndex(AppConfig cfg)
        {
            lock (_lock)
            {
                return ToEntries(LoadIndexCore(cfg));
            }
        }

        public static string LoadRawByKey(AppConfig cfg, string key)
        {
            string text = (key ?? "").Trim();
            if (text.Length == 0) return "";
            try
            {
                string path = PayloadPath(text);
                if (!File.Exists(path)) return "";
                string? json = ConfigCache.LoadStringUncached(path);
                if (string.IsNullOrEmpty(json)) return "";
                var payload = JsonConvert.DeserializeObject<CustomConfigPayload>(json);
                return (payload?.Raw ?? "").Trim();
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return "";
            }
        }

        public static void ReleaseCache()
        {
            lock (_lock)
            {
                string path = StorePath();
                _cache = null;
                _cacheStampUtc = default;
                _cacheLength = 0;
                ConfigCache.Forget(path);
            }
        }

        private static string PayloadDir() => StorePath() + ".d";

        private static string FileKey(string key)
        {
            string text = (key ?? "").Trim();
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string PayloadPath(string key)
            => Path.Combine(PayloadDir(), FileKey(key) + ".bin");

        private static void SavePayload(string key, string raw)
        {
            try
            {
                string path = PayloadPath(key);
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var payload = new CustomConfigPayload { Key = key, Raw = (raw ?? "").Trim() };
                ConfigCache.SaveStringUncached(path, JsonConvert.SerializeObject(payload));
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static void DeletePayload(string key)
        {
            try
            {
                string path = PayloadPath(key);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private static string PreviewOf(string raw)
        {
            string text = (raw ?? "").Trim();
            return text.Length > 300 ? text.Substring(0, 300) + "..." : text;
        }

        private static AppCustomConfigEntry ToEntry(CustomConfigMeta meta)
            => new AppCustomConfigEntry
            {
                Key = meta.Key,
                Label = meta.Label,
                LabelEdited = meta.LabelEdited,
                SavedUtc = meta.SavedUtc,
                Preview = meta.Preview
            };

        private static List<AppCustomConfigEntry> ToEntries(List<CustomConfigMeta> metas)
        {
            var list = new List<AppCustomConfigEntry>(metas.Count);
            foreach (var meta in metas) list.Add(ToEntry(meta));
            return list;
        }

        private static List<CustomConfigMeta> LoadIndexCore(AppConfig? cfg, bool seed = true)
        {
            var path = StorePath();
            SecureJsonStore.AdoptPlaintextFile(LegacyStorePath(), path);
            if (!File.Exists(path))
            {
                InvalidateCache();
                if (!seed) return new List<CustomConfigMeta>();
                var seeded = SeedFromSettings(cfg);
                if (seeded.Count == 0) return new List<CustomConfigMeta>();
                var seededMetas = new List<CustomConfigMeta>(seeded.Count);
                foreach (var entry in seeded)
                {
                    var meta = MetaFromEntry(entry);
                    if (seededMetas.Any(m => m.Key == meta.Key)) continue;
                    SavePayload(meta.Key, entry.Raw);
                    seededMetas.Add(meta);
                }
                SaveIndexCore(seededMetas);
                return CloneMetas(seededMetas);
            }
            try
            {
                var info = new FileInfo(path);
                if (_cache != null && info.LastWriteTimeUtc == _cacheStampUtc && info.Length == _cacheLength)
                    return CloneMetas(_cache);
                var json = ConfigCache.LoadString(path);
                if (string.IsNullOrEmpty(json))
                    throw new InvalidDataException($"The encrypted config pool at {Path.GetFileName(path)} could not be read.");
                JToken token;
                try { token = JToken.Parse(json); }
                catch (JsonException) { throw new InvalidDataException($"The encrypted config pool at {Path.GetFileName(path)} could not be read."); }
                if (token is JArray)
                {
                    var legacy = token.ToObject<List<AppCustomConfigEntry>>() ?? new List<AppCustomConfigEntry>();
                    var list = legacy.Where(e => e != null && !string.IsNullOrWhiteSpace(e.Raw))
                                     .OrderByDescending(e => e.SavedUtc)
                                     .ToList();
                    NormalizeLabels(list);
                    var metas = new List<CustomConfigMeta>(list.Count);
                    foreach (var entry in list)
                    {
                        string raw = entry.Raw.Trim();
                        string key = NormalizeKey(raw);
                        if (metas.Any(m => m.Key == key)) continue;
                        SavePayload(key, raw);
                        metas.Add(new CustomConfigMeta
                        {
                            Key = key,
                            Label = entry.Label ?? "",
                            LabelEdited = entry.LabelEdited,
                            SavedUtc = entry.SavedUtc,
                            Preview = PreviewOf(raw)
                        });
                    }
                    SaveIndexCore(metas);
                    return CloneMetas(metas);
                }
                var index = token.ToObject<CustomConfigIndex>() ?? new CustomConfigIndex();
                var loaded = NormalizeMeta(index.Entries, out bool changed);
                if (changed) SaveIndexCore(loaded);
                else RefreshCache(loaded, path);
                return CloneMetas(loaded);
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
                BackupCorruptStore(path);
                InvalidateCache();
                return new List<CustomConfigMeta>();
            }
        }

        private static List<CustomConfigMeta> NormalizeMeta(IEnumerable<CustomConfigMeta> stored, out bool changed)
        {
            changed = false;
            var source = (stored ?? Enumerable.Empty<CustomConfigMeta>()).ToList();
            var list = new List<CustomConfigMeta>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var meta in source)
            {
                if (meta == null || string.IsNullOrWhiteSpace(meta.Key))
                {
                    changed = true;
                    continue;
                }
                string key = meta.Key.Trim();
                if (!keys.Add(key))
                {
                    changed = true;
                    continue;
                }
                string label = (meta.Label ?? "").Trim();
                if (!string.Equals(label, meta.Label ?? "", StringComparison.Ordinal)) changed = true;
                list.Add(new CustomConfigMeta
                {
                    Key = key,
                    Label = label,
                    LabelEdited = meta.LabelEdited,
                    SavedUtc = meta.SavedUtc,
                    Preview = meta.Preview ?? ""
                });
                if (list.Count >= MaxEntries)
                {
                    if (list.Count < source.Count) changed = true;
                    break;
                }
            }
            return list;
        }

        private static bool NormalizeLabels(List<AppCustomConfigEntry> entries)
        {
            bool changed = false;
            foreach (var entry in entries)
            {
                if (entry == null || entry.LabelEdited) continue;
                string raw = entry.Raw ?? "";
                if (!LooksGeneratedLabel(entry.Label, raw))
                {
                    entry.LabelEdited = true;
                    changed = true;
                    continue;
                }
                string fresh = ConfigConverter.LabelFor(raw);
                if (fresh.Length == 0 || string.Equals(fresh, entry.Label, StringComparison.Ordinal)) continue;
                entry.Label = fresh;
                changed = true;
            }
            return changed;
        }

        private static bool LooksGeneratedLabel(string label, string raw)
        {
            if (string.IsNullOrWhiteSpace(label)) return true;
            if (string.Equals(label, SingboxLinkParser.LabelOf(raw), StringComparison.Ordinal)) return true;
            if (string.Equals(label, TunnelConfigParser.LabelOf(raw), StringComparison.Ordinal)) return true;
            if (label.StartsWith("xray", StringComparison.OrdinalIgnoreCase)) return true;
            return string.Equals(label, "vless", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "vmess", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "trojan", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "shadowsocks", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "hysteria2", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "tuic", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "wireguard", StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, "openvpn", StringComparison.OrdinalIgnoreCase);
        }

        internal static List<AppCustomConfigEntry> Snapshot(AppConfig cfg)
        {
            lock (_lock)
            {
                var list = ToEntries(LoadIndexCore(cfg, seed: false));
                foreach (var entry in list)
                {
                    entry.Raw = LoadRawByKey(cfg, entry.Key);
                }
                return list;
            }
        }

        public static void Save(List<AppCustomConfigEntry> entries)
        {
            lock (_lock)
            {
                var list = entries ?? new List<AppCustomConfigEntry>();
                var metas = new List<CustomConfigMeta>();
                foreach (var entry in list.Where(e => e != null && !string.IsNullOrWhiteSpace(e.Raw)).OrderByDescending(e => e.SavedUtc))
                {
                    var meta = MetaFromEntry(entry);
                    if (metas.Any(m => m.Key == meta.Key)) continue;
                    SavePayload(meta.Key, entry.Raw);
                    metas.Add(meta);
                    if (metas.Count >= MaxEntries) break;
                }
                SaveIndexCore(metas);
            }
        }

        private static CustomConfigMeta MetaFromEntry(AppCustomConfigEntry entry)
        {
            string raw = (entry.Raw ?? "").Trim();
            return new CustomConfigMeta
            {
                Key = NormalizeKey(raw),
                Label = string.IsNullOrWhiteSpace(entry.Label) ? ConfigConverter.LabelFor(raw) : entry.Label,
                LabelEdited = entry.LabelEdited,
                SavedUtc = entry.SavedUtc,
                Preview = PreviewOf(raw)
            };
        }

        private static List<CustomConfigMeta> CloneMetas(List<CustomConfigMeta> metas)
        {
            var copy = new List<CustomConfigMeta>(metas.Count);
            foreach (var meta in metas)
            {
                copy.Add(new CustomConfigMeta
                {
                    Key = meta.Key,
                    Label = meta.Label,
                    LabelEdited = meta.LabelEdited,
                    SavedUtc = meta.SavedUtc,
                    Preview = meta.Preview
                });
            }
            return copy;
        }

        private static void SaveIndexCore(List<CustomConfigMeta> metas)
        {
            try
            {
                var path = StorePath();
                if (!SecureJsonStore.Save(path, new CustomConfigIndex { Entries = metas })) throw new IOException($"Could not write {Path.GetFileName(path)}");
                RefreshCache(metas, path);
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
                InvalidateCache();
            }
        }

        private static void RefreshCache(List<CustomConfigMeta> metas, string path)
        {
            try
            {
                var info = new FileInfo(path);
                _cache = CloneMetas(metas);
                _cacheStampUtc = info.LastWriteTimeUtc;
                _cacheLength = info.Length;
            }
            catch
            {
                InvalidateCache();
            }
        }

        public static bool CanStore(string raw)
            => !string.IsNullOrWhiteSpace(raw)
               && TunnelConfigParser.TryParse(raw.Trim(), out var tunnel) && tunnel.Success;

        public static CustomConfigSaveResult Store(AppConfig cfg, string raw, out string label)
            => Store(cfg, raw, out label, out _);

        public static CustomConfigSaveResult Store(AppConfig cfg, string raw, out string label, out string reason)
        {
            label  = "";
            reason = "";
            if (string.IsNullOrWhiteSpace(raw))
            {
                reason = "empty config";
                return CustomConfigSaveResult.Invalid;
            }
            raw = raw.Trim();
            bool usable = TunnelConfigParser.TryParse(raw, out var tunnel) && tunnel.Success;
            string xrayError = "";
            if (!usable)
            {
                usable = SingboxLinkParser.TryParseLink(raw, out _, out _);
                if (!usable) usable = ConfigConverter.TryDetectChain(raw, out _, out var chainHops, out _, out _) && chainHops.Count > 0;
                if (!usable) usable = ConfigConverter.TryXrayOutbound(raw, out _, out _, out xrayError);
            }
            if (!usable)
            {
                label  = "";
                reason = xrayError.Length > 0 ? xrayError : "this config is neither an xray outbound, a share link nor a tunnel";
                SimpleLogger.Log($"[Store] Refused a config: {reason}");
                return CustomConfigSaveResult.Invalid;
            }
            label = ConfigConverter.LabelFor(raw);
            CustomConfigSaveResult result;
            lock (_lock)
            {
                var metas = LoadIndexCore(cfg);
                string key = NormalizeKey(raw);
                var existing = metas.FirstOrDefault(m => m.Key == key);
                if (existing != null)
                {
                    SavePayload(key, raw);
                    if (!existing.LabelEdited) existing.Label = label;
                    existing.SavedUtc = DateTime.UtcNow;
                    existing.Preview = PreviewOf(raw);
                    SaveIndexCore(metas.OrderByDescending(m => m.SavedUtc).ToList());
                    result = CustomConfigSaveResult.Updated;
                }
                else if (metas.Count >= MaxEntries)
                {
                    result = CustomConfigSaveResult.PoolFull;
                }
                else
                {
                    SavePayload(key, raw);
                    metas.Insert(0, new CustomConfigMeta
                    {
                        Key = key,
                        Label = label,
                        SavedUtc = DateTime.UtcNow,
                        Preview = PreviewOf(raw)
                    });
                    SaveIndexCore(metas);
                    result = CustomConfigSaveResult.Saved;
                }
            }
            if (result != CustomConfigSaveResult.PoolFull)
            {
                TunnelCredentialPruner.Sweep(cfg, AppRulesService.Load());
                TunnelHostPruner.Sweep(cfg, AppRulesService.Load(), force: true);
            }
            return result;
        }

        internal static bool IsUsableConfig(string raw, out string error)
        {
            error = "";
            if (TunnelConfigParser.TryParse(raw, out var tunnel) && tunnel != null && tunnel.Success) return true;
            if (SingboxLinkParser.TryParseLink(raw, out _, out _)) return true;
            if (ConfigConverter.TryDetectChain(raw, out _, out var hops, out _, out _) && hops.Count > 0) return true;
            if (ConfigConverter.TryXrayOutbound(raw, out _, out _, out error)) return true;
            if (XrayLinkParser.LinkHasNoPort(raw)) error = "this link has no port";
            else if (error.Length == 0)
                error = tunnel?.Error is { Length: > 0 } tunnelError
                    ? tunnelError
                    : "this config is neither an xray outbound, a share link nor a tunnel";
            return false;
        }

        private static CustomConfigMeta FindMeta(AppConfig cfg, List<CustomConfigMeta> metas, string raw)
        {
            string key = NormalizeKey(raw);
            var existing = metas.FirstOrDefault(m => m.Key == key);
            if (existing != null) return existing;
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0) return null;
            foreach (var meta in metas)
            {
                string stored = LoadRawByKey(cfg, meta.Key);
                if (stored.Length > 0 && string.Equals(stored, trimmed, StringComparison.Ordinal)) return meta;
            }
            return null;
        }

        public static bool Replace(AppConfig cfg, string oldRaw, string newRaw, out string reason)
        {
            reason = "";
            if (string.IsNullOrWhiteSpace(oldRaw) || string.IsNullOrWhiteSpace(newRaw))
            {
                reason = "empty config";
                return false;
            }
            newRaw = newRaw.Trim();
            if (!IsUsableConfig(newRaw, out reason)) return false;
            lock (_lock)
            {
                var metas = LoadIndexCore(cfg);
                var existing = FindMeta(cfg, metas, oldRaw);
                if (existing == null)
                {
                    reason = "the saved config was not found";
                    return false;
                }
                string oldKey = existing.Key;
                string newKey = NormalizeKey(newRaw);
                if (metas.Any(m => !ReferenceEquals(m, existing) && m.Key == newKey))
                {
                    reason = "another saved config already holds this profile";
                    return false;
                }
                if (newKey != oldKey) DeletePayload(oldKey);
                SavePayload(newKey, newRaw);
                existing.Key = newKey;
                existing.Label = LabelAfterEdit(existing.Label, oldRaw, newRaw);
                if (ConfigConverter.ExplicitLabelFor(newRaw).Length > 0) existing.LabelEdited = true;
                existing.SavedUtc = DateTime.UtcNow;
                existing.Preview = PreviewOf(newRaw);
                SaveIndexCore(metas);
            }
            TunnelCredentialPruner.Sweep(cfg, AppRulesService.Load());
            TunnelHostPruner.Sweep(cfg, AppRulesService.Load(), force: true);
            return true;
        }

        internal static string LabelAfterEdit(string currentLabel, string oldRaw, string newRaw)
        {
            string oldLabel = ConfigConverter.ExplicitLabelFor(oldRaw);
            string newLabel = ConfigConverter.ExplicitLabelFor(newRaw);
            if (newLabel.Length > 0 && !string.Equals(newLabel, oldLabel, StringComparison.Ordinal)) return newLabel;
            return string.IsNullOrWhiteSpace(currentLabel) ? ConfigConverter.LabelFor(newRaw) : currentLabel;
        }

        public static bool Rename(AppConfig cfg, string raw, string label, out string updatedRaw, out string reason)
        {
            reason = "";
            updatedRaw = (raw ?? "").Trim();
            string name = (label ?? "").Trim();
            if (updatedRaw.Length == 0 || name.Length == 0)
            {
                reason = "empty config name";
                return false;
            }
            lock (_lock)
            {
                var metas = LoadIndexCore(cfg);
                var existing = FindMeta(cfg, metas, updatedRaw);
                if (existing == null)
                {
                    reason = "the saved config was not found";
                    return false;
                }
                string oldKey = existing.Key;
                string newRaw = updatedRaw;
                if (ConfigConverter.TryWithLabel(updatedRaw, name, out string relabelled)) newRaw = relabelled;
                string newKey = NormalizeKey(newRaw);
                if (metas.Any(m => !ReferenceEquals(m, existing) && m.Key == newKey))
                {
                    reason = "another saved config already holds this profile";
                    return false;
                }
                if (newKey != oldKey) DeletePayload(oldKey);
                SavePayload(newKey, newRaw);
                existing.Key = newKey;
                existing.Label = name;
                existing.LabelEdited = true;
                existing.Preview = PreviewOf(newRaw);
                SaveIndexCore(metas);
                updatedRaw = newRaw;
                return true;
            }
        }

        internal static string LabelAfterEdit(string currentLabel, string newRaw)
            => LabelAfterEdit(currentLabel, "", newRaw);

        public static int Delete(AppConfig cfg, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0;
            string text = raw.Trim();
            string key = NormalizeKey(text);
            lock (_lock)
            {
                var meta = FindMeta(cfg, LoadIndexCore(cfg), text);
                if (meta != null) key = meta.Key;
            }
            return DeleteByKey(cfg, key);
        }

        public static int DeleteByKey(AppConfig cfg, string key)
        {
            string wanted = (key ?? "").Trim();
            if (wanted.Length == 0) return 0;
            int removed;
            lock (_lock)
            {
                var metas = LoadIndexCore(cfg);
                removed = metas.RemoveAll(m => m.Key == wanted);
                if (removed > 0)
                {
                    DeletePayload(wanted);
                    SaveIndexCore(metas);
                }
            }
            if (removed > 0)
            {
                TunnelCredentialPruner.Sweep(cfg, AppRulesService.Load());
                TunnelHostPruner.Sweep(cfg, AppRulesService.Load(), force: true);
            }
            return removed;
        }

        public static bool SameConfig(string first, string second)
            => !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second)
            && NormalizeKey(first.Trim()) == NormalizeKey(second.Trim());

        private static string NormalizeKey(string raw)
        {
            return ConfigConverter.KeyFor(raw, "");
        }

        public static string LabelFor(AppConfig cfg, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim();
            try
            {
                var entries = LoadIndex(cfg);
                string key = NormalizeKey(trimmed);
                var existing = entries.FirstOrDefault(e => e != null && e.Key == key);
                if (existing != null && !string.IsNullOrWhiteSpace(existing.Label)) return existing.Label;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
            string label = ConfigConverter.LabelFor(trimmed);
            return label.Length > 0 ? label : (trimmed.Length <= 40 ? trimmed : trimmed.Substring(0, 40) + "…");
        }

        public static string EditableLabelFor(AppConfig cfg, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim();
            try
            {
                var entries = LoadIndex(cfg);
                string key = NormalizeKey(trimmed);
                var existing = entries.FirstOrDefault(e => e != null && e.LabelEdited
                    && e.Key == key);
                return existing?.Label?.Trim() ?? "";
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return "";
            }
        }
        public static List<string> DisplayOptions(IReadOnlyList<AppCustomConfigEntry> entries)
        {
            var items = new List<string> { CrimsonX.Localization.AppStrings.CustomProxyNone };
            if (entries == null) return items;
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                string text = entry == null ? "" : (string.IsNullOrWhiteSpace(entry.Label) ? ConfigConverter.LabelFor(entry.Raw ?? "") : entry.Label);
                if (text.Length == 0 && !string.IsNullOrWhiteSpace(entry?.Preview)) text = entry!.Preview ?? "";
                if (seen.TryGetValue(text, out int count))
                {
                    count++;
                    seen[text] = count;
                    text = text + " (#" + count + ")";
                }
                else
                {
                    seen[text] = 1;
                }
                items.Add(text);
            }
            return items;
        }

        public static List<string> CustomConfigDisplayOptions(IReadOnlyList<AppCustomConfigEntry> entries, bool includeAuto)
        {
            var items = DisplayOptions(entries);
            if (includeAuto) items.Insert(1, CrimsonX.Localization.AppStrings.CustomProxyAuto);
            return items;
        }

        public static (bool None, bool Auto, int EntryIndex) ResolveCustomConfigOption(IReadOnlyList<string>? options, int index)
        {
            if (options == null || index < 0 || index >= options.Count) return (false, false, -1);
            if (index == 0) return (true, false, -1);
            bool autoRow = options.Count > 1
                && string.Equals((options[1] ?? "").Trim(), CrimsonX.Localization.AppStrings.CustomProxyAuto, StringComparison.Ordinal);
            if (autoRow && index == 1) return (false, true, -1);
            int entryIndex = index - (autoRow ? 2 : 1);
            return (false, false, entryIndex >= 0 ? entryIndex : -1);
        }

        private static void InvalidateCache()
        {
            _cache         = null;
            _cacheStampUtc = default;
            _cacheLength   = 0;
        }
        private static void BackupCorruptStore(string path)
        {
            try
            {
                string backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
                File.Move(path, backup, overwrite: true);
                PruneBackups(path, "corrupt");
                CrimsonX.Services.SimpleLogger.Log(
                    $"[CustomConfigs] Unreadable saved-config pool moved to {Path.GetFileName(backup)}.");
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        private static void PruneBackups(string path, string marker)
        {
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                foreach (string old in Directory
                             .GetFiles(dir, Path.GetFileName(path) + "." + marker + "-*.bak")
                             .OrderByDescending(File.GetLastWriteTimeUtc)
                             .Skip(2))
                {
                    try { File.Delete(old); } catch { }
                }
            }
            catch { }
        }

        private static List<AppCustomConfigEntry> SeedFromSettings(AppConfig cfg)
        {
            var list = new List<AppCustomConfigEntry>();
            if (cfg == null) return list;
            foreach (var candidate in new[] { cfg.CustomConfig1, cfg.CustomConfig2 })
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                string label;
                if (!SingboxLinkParser.TryParseLink(candidate.Trim(), out _, out label))
                {
                    if (!TunnelConfigParser.TryParse(candidate.Trim(), out var tunnel) || !tunnel.Success) continue;
                    label = tunnel.Label;
                }
                if (list.Any(e => NormalizeKey(e.Raw) == NormalizeKey(candidate))) continue;
                list.Add(new AppCustomConfigEntry { Raw = candidate.Trim(), Label = label, SavedUtc = DateTime.UtcNow });
            }
            return list;
        }
    }
}
