/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;

namespace CrimsonX.Services
{
    public sealed class AppOptimizeResult
    {
        public string Raw { get; set; } = "";
        public string Label { get; set; } = "";
        public string OutboundJson { get; set; } = "";
        public long PingMs { get; set; }
        public int StabilityPercent { get; set; }
        public double JitterMs { get; set; }
    }

    public static class AppOptimizerService
    {
        public const int WorkingGoal = 15;
        public const int MinimumUsable = 4;
        public const int PatientSources = 3;
        public const int ConnectingConcurrency = 5;
        public const int ConnectedConcurrency = 10;

        private const long PingToleranceMs = 20;
        internal const int MinStabilityPercent = 100;
        private const int FallbackStabilityPercent = 80;
        private const int StabilityDurationMs = 10000;
        private const int StabilityIntervalMs = 250;
        private const int FlowIntervalMs = 100;
        private const double MaxJitterMs = 60;
        private const double ExcellentJitterMs = 20;
        private const int StrayLossAllowance = 1;
        private const double UsableLossPercent = 2;
        private const int UsableLossBurst = 1;
        private const long QualityPingAllowanceMs = 80;

        internal const int TierExcellent = 0;
        internal const int TierGood = 1;
        internal const int TierUsable = 2;
        internal const int TierLimited = 3;
        internal const int TierRejected = 4;

        internal const long MaxPingMs = 200;
        internal const int StabilityRejected = 0;
        internal const int StabilityFallback = 1;
        internal const int StabilityPerfect = 2;

        internal static bool TooSlow(ConfigTestResult result) => SortPing(result) >= MaxPingMs;

        public static async Task<AppOptimizeResult> RunAsync(AppConfig cfg, string adapterIp, int concurrency, IProgress<double> progress, CancellationToken ct, bool alternate = false, string region = "")
        {
            int batch = Math.Max(1, concurrency);
            var main = MainWindow.Instance;
            if (main == null || cfg == null) return null;
            if (alternate)
            {
                try
                {
                    await CountryExitFeed.EnsureFreshAsync(cfg, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log($"[Optimize] alternate: the exit node feed could not be refreshed ({ex.Message})");
                }
            }

            var collected = new List<ConfigTestResult>();
            var tried = new HashSet<string>(StringComparer.Ordinal);
            QualityCandidate best = null;
            int sourceCount = Math.Max(1, main.ScanWorkerSourceCount + 1);
            int sourceIndex = -1;
            int sourcesRead = 0;
            bool exhausted = false;
            bool foundEnough = false;
            double last = 0;

            void Report(double value)
            {
                value = Math.Clamp(value, 0.0, 1.0);
                if (value <= last) return;
                last = value;
                try { progress?.Report(value); } catch { }
            }

            string prefix = alternate ? "alt " : "";

            void LogLine(string text) => SimpleLogger.Log($"[Optimize] {prefix}{text}");

            void LogFound()
            {
                if (collected.Count == 0) return;
                var best = collected.OrderBy(SortPing).FirstOrDefault();
                if (best == null) return;
                string place = !string.IsNullOrWhiteSpace(best.CountryCode) ? best.CountryCode
                             : !string.IsNullOrWhiteSpace(best.Country) ? best.Country
                             : "?";
                string count = collected.Count == 1 ? "1 working config found" : $"{collected.Count} working configs found";
                LogLine($"{count} - best {SortPing(best)} ms ({place})");
            }

            AppOptimizeResult TakeFallback()
            {
                if (best == null) return null;
                LogLine($"best of {tried.Count} tested: {best.Ping} ms ({best.Place}) - tier {best.Tier}, " +
                        $"{best.Rate}% ({best.Ok}/{best.Sent}), jitter {Math.Round(best.JitterMs)} ms{LargeDetail(best.LargeOk, best.LargeSent)}");
                Report(1.0);
                return best.Result;
            }

            async Task<bool> FetchFromSourceAsync()
            {
                List<string> configs;
                try
                {
                    configs = await main.FetchScanConfigsAsync(sourceIndex, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    SimpleLogger.LogFirst($"opt-source|{sourceIndex}", $"[Optimize] Source {sourceIndex} failed: {ex.Message}");
                    return false;
                }
                if (configs == null || configs.Count == 0) return false;
                configs = Shuffled(configs.Where(c => !SingboxCannotDial(c)));
                if (configs.Count == 0) return false;

                var queue = new ConcurrentQueue<string>(configs);
                var links = new List<string>(batch);
                int added = 0;
                int slow = 0;
                while (added < WorkingGoal && collected.Count < WorkingGoal)
                {
                    links.Clear();
                    while (links.Count < batch && collected.Count < WorkingGoal && queue.TryDequeue(out string link)) links.Add(link);
                    if (links.Count == 0) break;
                    ct.ThrowIfCancellationRequested();
                    var results = alternate
                        ? await ConfigTester.TestTcpBatchAsync(links, cfg, ct, adapterIp, measureHttpPing: false, warmUpFirst: true)
                        : await ConfigTester.TestUdpBatchAsync(links, cfg, ct, adapterIp, measureHttpPing: false, stun: true, warmUpFirst: true);
                    foreach (var r in results)
                    {
                        if (r == null || !r.Success) continue;
                        if (!alternate && !r.UdpOk) continue;
                        if (string.IsNullOrWhiteSpace(r.OutboundJson)) continue;
                        if (CountryFilter.IsBlocked(r.CountryCode)) continue;
                        if (!string.IsNullOrWhiteSpace(region)
                            && !string.Equals(r.Continent, region, StringComparison.OrdinalIgnoreCase)) continue;
                        if (SingboxCannotDial(r.Link) || SingboxCannotDial(r.OutboundJson)) continue;
                        if (TooSlow(r))
                        {
                            slow++;
                            continue;
                        }
                        if (collected.Any(f => string.Equals(f.OutboundJson, r.OutboundJson, StringComparison.Ordinal))) continue;
                        collected.Add(r);
                        added++;
                        LogFound();
                    }
                    if (slow > 0)
                    {
                        LogLine($"dropped {slow} config(s) at {MaxPingMs} ms or higher");
                        slow = 0;
                    }
                    Report(0.6 * Math.Min(1.0, (sourcesRead + Math.Min(1.0, added / (double)WorkingGoal)) / sourceCount));
                }
                return true;
            }

            while (!ct.IsCancellationRequested)
            {
                bool gathered = false;
                while (!ct.IsCancellationRequested)
                {
                    if (exhausted) break;
                    if (foundEnough && gathered) break;
                    if (!foundEnough && EnoughToTest(collected.Count, sourcesRead))
                    {
                        foundEnough = true;
                        break;
                    }
                    if (await FetchFromSourceAsync())
                    {
                        sourcesRead++;
                        gathered = true;
                    }
                    sourceIndex++;
                    if (sourceIndex >= main.ScanWorkerSourceCount) exhausted = true;
                }

                foreach (var candidate in collected.OrderBy(SortPing).ToList())
                {
                    if (ct.IsCancellationRequested) return null;
                    string key = candidate.OutboundJson;
                    if (string.IsNullOrEmpty(key) || !tried.Add(key)) continue;
                    string testingPlace = !string.IsNullOrWhiteSpace(candidate.CountryCode) ? candidate.CountryCode
                                        : !string.IsNullOrWhiteSpace(candidate.Country) ? candidate.Country
                                        : "?";
                    LogLine($"testing {SortPing(candidate)} ms ({testingPlace})");
                    var stability = alternate
                        ? await ConfigTester.TestTcpStabilityAsync(
                            key, cfg, ct, StabilityDurationMs, StabilityIntervalMs, null, adapterIp)
                        : await ConfigTester.TestUdpStabilityAsync(
                            key, cfg, ct, StabilityDurationMs, FlowIntervalMs, null, adapterIp, stun: true, gameLike: true);
                    Report(Math.Min(0.95, 0.6 + 0.35 * tried.Count / (double)Math.Max(1, collected.Count)));
                    int tier = QualityTier(candidate, stability);
                    if (tier == TierRejected) continue;
                    string raw = string.IsNullOrWhiteSpace(candidate.Link) ? candidate.OutboundJson : candidate.Link;
                    string chained = raw;
                    if (alternate)
                    {
                        string where = string.IsNullOrWhiteSpace(candidate.CountryCode) ? "no country" : candidate.CountryCode;
                        string exitRaw = PickExit(candidate.CountryCode, out bool exactExit, out string exitReason, out string exitCode);
                        if (exitRaw.Length == 0)
                        {
                            LogLine($"{where} -> kept the plain config ({exitReason})");
                        }
                        else
                        {
                            chained = ConfigConverter.BuildChain(raw, exitRaw);
                            LogLine(exactExit
                                ? $"{where} -> exit node {exitCode} (chained)"
                                : $"{where} -> no {where} exit node, nearest is {exitCode} (chained)");
                        }
                    }
                    bool carries = AppRulesCanCarry(cfg, chained);
                    if (!carries && !string.Equals(chained, raw, StringComparison.Ordinal))
                    {
                        LogLine("the chain was refused by sing-box, kept the plain config");
                        chained = raw;
                        carries = AppRulesCanCarry(cfg, raw);
                    }
                    if (!carries) continue;
                    var quality = new QualityCandidate
                    {
                        Tier = tier,
                        Ping = SortPing(candidate),
                        FlowPingMs = stability.AvgPingMs,
                        Rate = (int)Math.Round(stability.SuccessRate * 100),
                        Ok = stability.Ok,
                        Sent = stability.Sent,
                        JitterMs = stability.JitterMs,
                        LargeOk = stability.LargeOk,
                        LargeSent = stability.LargeSent,
                        Place = testingPlace,
                        Result = BuildResult(candidate, stability, chained)
                    };
                    bool wins = IsBetter(quality, best);
                    if (wins) best = quality;
                    if (tier >= TierUsable)
                    {
                        LogLine($"{quality.Ping} ms ({testingPlace}) sits at tier {tier} - " +
                                $"jitter {Math.Round(stability.JitterMs)} ms{LargeDetail(quality.LargeOk, quality.LargeSent)}");
                    }
                    if (tier == TierExcellent && wins)
                    {
                        LogLine($"accepted {quality.Ping} ms ({testingPlace}) - tier 0, {quality.Rate}% ({quality.Ok}/{quality.Sent}), " +
                                $"jitter {Math.Round(stability.JitterMs)} ms{LargeDetail(quality.LargeOk, quality.LargeSent)}");
                        Report(1.0);
                        return quality.Result;
                    }
                }

                if (collected.Count >= WorkingGoal)
                {
                    LogLine($"no tier 0 config in {collected.Count}, using the best tested");
                    return TakeFallback();
                }

                if (exhausted)
                {
                    LogLine(collected.Count == 0
                        ? $"no working config found ({sourcesRead} source(s) read)"
                        : $"no tier 0 config in {collected.Count} found, using the best tested");
                    return TakeFallback();
                }
            }
            return null;
        }

        internal static bool SingboxCannotDial(string config)
        {
            if (string.IsNullOrWhiteSpace(config)) return false;
            if (TransportPolicy.NeedsXray(config)) return true;
            if (!ConfigConverter.TrySingboxOutbound(config, out string json, out _, out _)) return false;
            try
            {
                var transport = (Newtonsoft.Json.Linq.JObject.Parse(json)["transport"] as Newtonsoft.Json.Linq.JObject)?["type"]?.ToString();
                return StreamProfile.FromMethod(transport).Engine == EngineSupport.XrayOnly;
            }
            catch { return false; }
        }

        public static bool EnoughToTest(int collectedCount, int sourcesRead)
            => collectedCount >= WorkingGoal
               || (collectedCount >= MinimumUsable && sourcesRead >= PatientSources);

        internal static List<string> Shuffled(IEnumerable<string> items)
        {
            var list = (items ?? Enumerable.Empty<string>()).ToList();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Shared.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        public static long SortPing(ConfigTestResult result)
            => result == null ? long.MaxValue : (result.UdpPing > 0 ? result.UdpPing : result.Ping);

        public static bool PassesStability(ConfigTestResult candidate, UdpStabilityResult stability)
            => StabilityRank(candidate, stability) == StabilityPerfect;

        public static int StabilityRank(ConfigTestResult candidate, UdpStabilityResult stability)
        {
            int tier = QualityTier(candidate, stability);
            if (tier <= TierGood) return StabilityPerfect;
            return tier == TierRejected ? StabilityRejected : StabilityFallback;
        }

        internal sealed class QualityCandidate
        {
            public int Tier;
            public long Ping;
            public long FlowPingMs;
            public int Rate;
            public int Ok;
            public int Sent;
            public double JitterMs;
            public int LargeOk;
            public int LargeSent;
            public string Place = "?";
            public AppOptimizeResult Result;
        }

        internal static int QualityTier(ConfigTestResult candidate, UdpStabilityResult stability)
        {
            if (candidate == null || stability == null || !stability.HasSamples || stability.Ok == 0) return TierRejected;
            long basePing = candidate.UdpPing > 0 ? candidate.UdpPing : candidate.Ping;
            if (basePing <= 0 || stability.AvgPingMs <= 0) return TierRejected;
            if (stability.AvgPingMs > basePing + PingToleranceMs) return TierRejected;
            int lost = stability.Sent - stability.Ok;
            int rate = (int)Math.Round(stability.SuccessRate * 100);
            bool gameSized = stability.LargeSent == 0 || stability.LargeOk > 0;
            bool noBurst = stability.MaxLossBurst <= UsableLossBurst;
            if (lost == 0 && stability.JitterMs <= ExcellentJitterMs && gameSized) return TierExcellent;
            if (lost <= StrayLossAllowance && noBurst && stability.JitterMs <= MaxJitterMs && gameSized) return TierGood;
            if (gameSized && stability.LossPercent <= UsableLossPercent && noBurst) return TierUsable;
            if (rate >= FallbackStabilityPercent) return TierLimited;
            return TierRejected;
        }

        internal static bool IsBetter(QualityCandidate challenger, QualityCandidate current)
        {
            if (challenger == null) return false;
            if (current == null) return true;
            int gap = challenger.Tier - current.Tier;
            if (gap <= -2) return true;
            if (gap >= 2) return false;
            if (gap < 0) return challenger.Ping <= current.Ping + QualityPingAllowanceMs;
            if (gap > 0) return challenger.Ping + QualityPingAllowanceMs < current.Ping;
            if (challenger.Ping != current.Ping) return challenger.Ping < current.Ping;
            return challenger.FlowPingMs < current.FlowPingMs;
        }

        private static string LargeDetail(int largeOk, int largeSent)
        {
            if (largeSent == 0) return "";
            return largeOk > 0
                ? $", {largeOk}/{largeSent} large datagrams"
                : ", no 1200 byte datagram got through";
        }

        internal static bool AppRulesCanCarry(AppConfig cfg, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            if (SingboxCannotDial(raw)) return false;
            if (!ConfigConverter.TrySingboxChain(raw, out var hops, out _, out _) || hops.Count == 0) return false;
            string head = hops[0].ToString(Newtonsoft.Json.Formatting.None);
            string chain = "";
            if (hops.Count > 1)
            {
                var tail = new Newtonsoft.Json.Linq.JArray();
                for (int i = 1; i < hops.Count; i++) tail.Add(hops[i]);
                chain = tail.ToString(Newtonsoft.Json.Formatting.None);
            }
            return SingboxConfigValidator.CheckChainOutbound(cfg?.SbDir ?? "", head, chain);
        }

        internal static string PickExit(string countryCode, out bool exact, out string reason, out string exitCode)
        {
            exact = false;
            reason = "";
            exitCode = "";
            if (string.IsNullOrWhiteSpace(countryCode))
            {
                reason = "the test reported no country";
                return "";
            }
            var nodes = CountryExitFeed.Nodes;
            if (nodes == null || nodes.Count == 0)
            {
                reason = "no exit nodes loaded";
                return "";
            }
            var match = CountryExitFeed.NodeFor(countryCode);
            if (match != null && !string.IsNullOrWhiteSpace(match.Link))
            {
                exact = true;
                exitCode = match.Code;
                return match.Link;
            }
            var codes = new List<string>();
            foreach (var node in nodes)
            {
                if (node == null || string.IsNullOrWhiteSpace(node.Code) || string.IsNullOrWhiteSpace(node.Link)) continue;
                codes.Add(node.Code);
            }
            string nearest = CrimsonX.Localization.CountryGeo.Nearest(countryCode, codes);
            if (string.IsNullOrWhiteSpace(nearest))
            {
                reason = $"no exit country could be ranked against {countryCode}";
                return "";
            }
            foreach (var node in nodes)
            {
                if (node == null) continue;
                if (!string.Equals(node.Code, nearest, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrWhiteSpace(node.Link)) continue;
                exitCode = node.Code;
                return node.Link;
            }
            reason = "the nearest exit node carried no link";
            return "";
        }

        public static AppOptimizeResult BuildResult(ConfigTestResult candidate, UdpStabilityResult stability, string raw = "")
        {
            if (string.IsNullOrWhiteSpace(raw))
                raw = string.IsNullOrWhiteSpace(candidate.Link) ? candidate.OutboundJson : candidate.Link;
            return new AppOptimizeResult
            {
                Raw = raw,
                Label = AppRulesSingboxBuilder.LabelOf(raw),
                OutboundJson = candidate.OutboundJson,
                PingMs = candidate.UdpPing > 0 ? candidate.UdpPing : candidate.Ping,
                StabilityPercent = (int)Math.Round(stability.SuccessRate * 100),
                JitterMs = Math.Round(stability.JitterMs)
            };
        }
    }
}
