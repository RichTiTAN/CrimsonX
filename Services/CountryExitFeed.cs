/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;

namespace CrimsonX.Services
{
    public sealed class CountryNode
    {
        public string Code { get; set; } = "";

        public string Link { get; set; } = "";
    }

    public static class CountryExitFeed
    {
        public const int SourceIndex = 8;

        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        private static readonly TimeSpan StaleAfter = TimeSpan.FromHours(1);

        private static readonly TimeSpan FetchBudget = TimeSpan.FromSeconds(8);

        private static readonly StringComparer PersianNames =
            StringComparer.Create(CultureInfo.GetCultureInfo("fa-IR"), ignoreCase: true);

        private static List<CountryNode> _nodes = new List<CountryNode>();

        public static IReadOnlyList<CountryNode> Nodes => _nodes;

        public static bool Loaded { get; private set; }

        public static string LastError { get; private set; } = "";

        public static DateTime LastFetchUtc { get; private set; } = DateTime.MinValue;

        public static event Action? Changed;

        public static CountryNode? NodeFor(string? code)
        {
            string wanted = (code ?? "").Trim();
            if (wanted.Length == 0) return null;
            return _nodes.FirstOrDefault(n => string.Equals(n.Code, wanted, StringComparison.OrdinalIgnoreCase));
        }

        internal static void SeedForTests(IEnumerable<CountryNode> nodes)
        {
            _nodes = nodes?.ToList() ?? new List<CountryNode>();
            Loaded = true;
            LastError = "";
            LastFetchUtc = DateTime.UtcNow;
        }

        internal static void ResetForTests()
        {
            _nodes = new List<CountryNode>();
            Loaded = false;
            LastFetchUtc = DateTime.MinValue;
        }

        public static string DisplayName(CountryNode? node)
            => node == null ? "" : CrimsonX.Localization.GeoTranslation.GetCountryEn(node.Code, node.Code);

        public static string DisplayName(CountryNode? node, bool persian)
        {
            if (node == null) return "";
            string english = DisplayName(node);
            return persian
                ? CrimsonX.Localization.GeoTranslation.GetCountryFa(node.Code, english)
                : english;
        }

        public static IEnumerable<CountryNode> DisplayOrder(IEnumerable<CountryNode> nodes, bool persian)
            => persian
                ? nodes.OrderBy(n => DisplayName(n, true), PersianNames)
                : nodes;

        public static HashSet<string>? AllowedContinents(AppConfig? cfg)
        {
            if (cfg == null || !cfg.EnableExcludedContinents) return null;
            var excluded = cfg.ExcludedContinents ?? new List<string>();
            string[] names = CrimsonX.Localization.CountryContinents.Names;
            var keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in names)
                if (!excluded.Contains(name)) keep.Add(name);
            if (keep.Count == 0 || keep.Count == names.Length) return null;
            return keep;
        }

        public static bool IsVisible(string? code, HashSet<string>? allowed)
        {
            if (allowed == null) return true;
            string normalized = (code ?? "").Trim().ToUpperInvariant();
            if (!CrimsonX.Localization.CountryContinents.Map.TryGetValue(normalized, out string? continent)) return true;
            return allowed.Contains(continent);
        }

        public static bool IsVisible(CountryNode? node, HashSet<string>? allowed)
            => allowed == null || node == null || IsVisible(node.Code, allowed);

        public static IEnumerable<string> FilterCodes(IEnumerable<string> codes, HashSet<string>? allowed, string keep = "")
        {
            if (allowed == null) return codes;
            string kept = (keep ?? "").Trim().ToUpperInvariant();
            return codes.Where(code => IsVisible(code, allowed)
                || (kept.Length > 0 && string.Equals(code, kept, StringComparison.OrdinalIgnoreCase)));
        }

        public static List<CountryNode> Parse(string? content)
        {
            var byCode = new Dictionary<string, CountryNode>(StringComparer.OrdinalIgnoreCase);
            foreach (string link in XrayLinkParser.ExtractConfigs(content ?? ""))
            {
                string fragment = XrayLinkParser.LinkFragment(link);
                string code = CountryCodeFrom(fragment);
                if (code.Length != 2) continue;
                byCode[code] = new CountryNode { Code = code.ToUpperInvariant(), Link = link };
            }
            return byCode.Values
                .OrderBy(n => DisplayName(n), StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => n.Code, StringComparer.Ordinal)
                .ToList();
        }

        public static string CountryCodeFrom(string? fragment)
        {
            if (string.IsNullOrWhiteSpace(fragment)) return "";
            int bar = fragment.IndexOf('|');
            string head = (bar >= 0 ? fragment.Substring(0, bar) : fragment).Trim();
            if (head.Length != 2) return "";
            char a = head[0], b = head[1];
            if (!char.IsLetter(a) || !char.IsLetter(b)) return "";
            return new string(new[] { char.ToUpperInvariant(a), char.ToUpperInvariant(b) });
        }

        public static async Task<bool> RefreshAsync(AppConfig? cfg, CancellationToken ct = default)
        {
            var nodes = await FetchFromWorkersAsync(cfg, ct).ConfigureAwait(false);
            if (nodes == null || nodes.Count == 0)
            {
                LastError = CrimsonX.Localization.AppStrings.ExitNodeSourceUnavailable;
                return false;
            }
            _nodes = nodes;
            Loaded = true;
            LastError = "";
            LastFetchUtc = DateTime.UtcNow;
            SimpleLogger.Log($"[ExitFeed] {nodes.Count} countries offered by source {SourceIndex}.");
            Changed?.Invoke();
            return true;
        }

        public static async Task<bool> EnsureFreshAsync(AppConfig? cfg, CancellationToken ct = default)
        {
            if (Loaded && DateTime.UtcNow - LastFetchUtc < StaleAfter) return true;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(FetchBudget);
            try
            {
                return await RefreshAsync(cfg, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return Loaded; }
        }

        public static bool SelectCountry(AppConfig? cfg, CountryNode? node)
        {
            if (cfg == null || node == null) return false;
            if (!string.Equals(cfg.ExitNodeSource, "DEFAULT", StringComparison.OrdinalIgnoreCase))
            {
                cfg.ExitNodeCustomJson = cfg.V2rayChainJson ?? "";
                cfg.ExitNodeCustomEnabled = cfg.EnableV2rayChain;
            }
            cfg.ExitNodeSource = "DEFAULT";
            cfg.ExitNodeCountry = node.Code;
            cfg.V2rayChainJson = node.Link;
            cfg.EnableV2rayChain = true;
            cfg.ExitNodeSuspended = false;
            cfg.ExitNodeAuto = false;
            return true;
        }

        public static bool SelectCustom(AppConfig? cfg, bool arm = false)
        {
            if (cfg == null) return false;
            string restored = cfg.ExitNodeCustomJson ?? "";
            bool armed = arm ? !string.IsNullOrWhiteSpace(restored) : cfg.ExitNodeCustomEnabled && !string.IsNullOrWhiteSpace(restored);
            bool changed = !string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase)
                           || !string.Equals(cfg.V2rayChainJson ?? "", restored, StringComparison.Ordinal)
                           || cfg.EnableV2rayChain != armed
                           || cfg.ExitNodeAuto;
            cfg.ExitNodeSource = "CUSTOM";
            cfg.ExitNodeSuspended = false;
            cfg.ExitNodeAuto = false;
            cfg.V2rayChainJson = restored;
            cfg.EnableV2rayChain = armed;
            if (arm) cfg.ExitNodeCustomEnabled = armed;
            return changed;
        }

        public static bool ClearCustom(AppConfig? cfg)
        {
            if (cfg == null) return false;
            bool changed = !string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase)
                           || !string.IsNullOrWhiteSpace(cfg.V2rayChainJson)
                           || !string.IsNullOrWhiteSpace(cfg.ExitNodeCustomJson)
                           || cfg.ExitNodeCustomEnabled
                           || cfg.EnableV2rayChain
                           || cfg.ExitNodeSuspended
                           || cfg.ExitNodeAuto;
            cfg.ExitNodeSource = "CUSTOM";
            cfg.V2rayChainJson = "";
            cfg.ExitNodeCustomJson = "";
            cfg.ExitNodeCustomEnabled = false;
            cfg.EnableV2rayChain = false;
            cfg.ExitNodeSuspended = false;
            cfg.ExitNodeAuto = false;
            return changed;
        }

        public static bool SelectAuto(AppConfig? cfg)
        {
            if (cfg == null) return false;
            bool changed = !cfg.ExitNodeAuto || cfg.EnableV2rayChain || cfg.ExitNodeSuspended;
            cfg.ExitNodeAuto = true;
            cfg.EnableV2rayChain = false;
            cfg.ExitNodeSuspended = false;
            return changed;
        }

        public static bool CustomExitAvailable(AppConfig? cfg)
        {
            if (cfg == null) return false;
            string json = string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase)
                ? cfg.V2rayChainJson
                : cfg.ExitNodeCustomJson;
            return !string.IsNullOrWhiteSpace(json);
        }

        public static bool Reconcile(AppConfig? cfg)
        {
            if (cfg == null) return false;
            if (cfg.ExitNodeAuto) return false;
            if (!string.Equals(cfg.ExitNodeSource, "DEFAULT", StringComparison.OrdinalIgnoreCase)) return false;
            if (!Loaded) return false;
            string code = (cfg.ExitNodeCountry ?? "").Trim().ToUpperInvariant();
            if (code.Length == 0) return false;
            var node = NodeFor(code);
            if (node == null)
            {
                if (!cfg.EnableV2rayChain && !cfg.ExitNodeSuspended) return false;
                cfg.EnableV2rayChain = false;
                cfg.ExitNodeSuspended = true;
                return true;
            }
            string want = (node.Link ?? "").Trim();
            bool changed = false;
            if (!string.Equals((cfg.V2rayChainJson ?? "").Trim(), want, StringComparison.Ordinal))
            {
                cfg.V2rayChainJson = want;
                changed = true;
            }
            if (cfg.ExitNodeSuspended || !cfg.EnableV2rayChain)
            {
                cfg.EnableV2rayChain = true;
                cfg.ExitNodeSuspended = false;
                changed = true;
            }
            return changed;
        }

        private static async Task<List<CountryNode>?> FetchFromWorkersAsync(AppConfig? cfg, CancellationToken ct)
        {
            string[] workers = AppSecrets.WorkerUrls;
            foreach (string worker in workers)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string sha = await FetchShaAsync(worker, ct).ConfigureAwait(false);
                    string shaPath = CachePath(cfg, $"worker_sha_{SourceIndex}.bin");
                    string dataPath = CachePath(cfg, $"worker_data_{SourceIndex}.bin");
                    string? content = null;
                    if (sha.Length > 0 && string.Equals(ConfigCache.LoadString(shaPath), sha, StringComparison.Ordinal))
                        content = ConfigCache.LoadString(dataPath);
                    if (string.IsNullOrEmpty(content))
                    {
                        content = await FetchDataAsync(worker, ct).ConfigureAwait(false);
                        if (string.IsNullOrEmpty(content)) continue;
                        if (sha.Length > 0)
                        {
                            ConfigCache.SaveString(shaPath, sha);
                            ConfigCache.SaveString(dataPath, content);
                        }
                    }
                    var nodes = Parse(content);
                    if (nodes.Count > 0) return nodes;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log($"[ExitFeed] source {SourceIndex} on {worker} failed: {ex.Message}");
                }
            }
            return null;
        }

        private static async Task<string> FetchShaAsync(string worker, CancellationToken ct)
        {
            string url = $"{worker}/api/{SourceIndex}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("CrimsonX-App/1.0");
            using var resp = await Client.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "";
            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            try { return Newtonsoft.Json.Linq.JObject.Parse(json)["sha"]?.ToString() ?? ""; }
            catch { return ""; }
        }

        private static async Task<string> FetchDataAsync(string worker, CancellationToken ct)
        {
            string url = $"{worker}/{SourceIndex}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("CrimsonX-App/1.0");
            using var resp = await Client.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "";
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }

        private static string CachePath(AppConfig? cfg, string file)
        {
            string baseDir = cfg?.BaseDir ?? "";
            if (baseDir.Length == 0) baseDir = AppContext.BaseDirectory;
            return Path.Combine(baseDir, "Data", "cache", file);
        }
    }
}
