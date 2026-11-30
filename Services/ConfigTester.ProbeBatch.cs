/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using CrimsonX.Models;

namespace CrimsonX.Services
{
    public static partial class ConfigTester
    {
        public const int ProbeBatchSize = 10;

        private const int ProbeFlowBudgetMs = 3000;
        private const int ProbeBatchReadyBudgetMs = BatchReadyBudgetMs;

        internal static readonly string[] ProbeFlowTargets =
        {
            "https://speed.cloudflare.com/__down?bytes=262144",
            "https://www.gstatic.com/images/branding/googlelogo/2x/googlelogo_color_272x92dp.png",
            "https://speedtest.tele2.net/1MB.zip"
        };

        public sealed class ProbeBatchSlot
        {
            public int HttpPort { get; set; }
            public int StunPort { get; set; }
        }

        public sealed class ProbeBatchSession : IDisposable
        {
            public Process Proc { get; set; }
            public string CfgPath { get; set; } = "";
            public List<ProbeBatchSlot> Slots { get; } = new List<ProbeBatchSlot>();
            public int Count => Slots.Count;

            public void Dispose()
            {
                var proc = Proc;
                Proc = null;
                if (proc != null)
                {
                    try { proc.Kill(); } catch { }
                    try { proc.Dispose(); } catch { }
                }
                try { if (File.Exists(CfgPath)) File.Delete(CfgPath); } catch { }
            }
        }

        public sealed class ProbeBatchStart
        {
            public ProbeBatchSession Session { get; set; }
            public string Error { get; set; } = "";
        }

        internal static string BuildProbeBatchConfig(
            IReadOnlyList<string> outboundJsonList, IReadOnlyList<ProbeBatchSlot> slots, bool udp, string adapterIp)
        {
            if (outboundJsonList == null || slots == null) return "";
            if (outboundJsonList.Count == 0 || outboundJsonList.Count != slots.Count) return "";
            var inbounds = new JArray();
            var outbounds = new JArray();
            var rules = new JArray();
            var shared = new Dictionary<string, JObject>(StringComparer.Ordinal);
            for (int i = 0; i < outboundJsonList.Count; i++)
            {
                JArray nodes;
                try { nodes = JObject.Parse(outboundJsonList[i])["outbounds"] as JArray; }
                catch { return ""; }
                if (nodes == null || nodes.Count == 0 || nodes[0] is not JObject primary) return "";
                var node = (JObject)primary.DeepClone();
                if (node["protocol"] == null) return "";
                for (int k = 1; k < nodes.Count; k++)
                {
                    if (nodes[k] is not JObject extra) return "";
                    string extraTag = extra["tag"]?.ToString() ?? "";
                    if (extraTag.Length == 0 || extra["protocol"] == null) return "";
                    if (!shared.ContainsKey(extraTag)) shared[extraTag] = (JObject)extra.DeepClone();
                }

                string tag = "proxy-" + i;
                node["tag"] = tag;
                if (!string.IsNullOrWhiteSpace(adapterIp))
                    AdapterBindings.ApplyXrayBinding(node, AdapterBindings.ResolveFromIp(adapterIp));
                outbounds.Add(node);

                string httpTag = "in-" + i;
                inbounds.Add(new JObject
                {
                    ["port"] = slots[i].HttpPort,
                    ["listen"] = "127.0.0.1",
                    ["protocol"] = "http",
                    ["tag"] = httpTag
                });
                rules.Add(new JObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = new JArray(httpTag),
                    ["outboundTag"] = tag
                });

                if (!udp) continue;
                string udpTag = "udp-in-" + i;
                inbounds.Add(new JObject
                {
                    ["port"] = slots[i].StunPort,
                    ["listen"] = "127.0.0.1",
                    ["protocol"] = "dokodemo-door",
                    ["tag"] = udpTag,
                    ["settings"] = new JObject
                    {
                        ["address"] = StunServerIp.Value,
                        ["port"] = StunPort,
                        ["network"] = "udp"
                    }
                });
                rules.Add(new JObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = new JArray(udpTag),
                    ["outboundTag"] = tag
                });
            }

            foreach (var extra in shared.Values) outbounds.Add(extra);

            return new JObject
            {
                ["log"] = new JObject { ["loglevel"] = "none" },
                ["inbounds"] = inbounds,
                ["outbounds"] = outbounds,
                ["routing"] = new JObject { ["rules"] = rules }
            }.ToString();
        }

        internal static bool TryPrepareBatchOutbound(string link, AppConfig cfg, out string outboundJson, out bool isTunnel)
            => TryPrepareBatchOutbound(link, cfg, null, out outboundJson, out _, out isTunnel);

        internal static bool TryPrepareBatchOutbound(string link, AppConfig cfg, WarpEndpoint warp, out string outboundJson, out bool isTunnel)
            => TryPrepareBatchOutbound(link, cfg, warp, out outboundJson, out _, out isTunnel);

        internal static bool TryPrepareBatchOutbound(
            string link, AppConfig cfg, WarpEndpoint warp, out string probeDoc, out string plainJson, out bool isTunnel)
        {
            probeDoc = "";
            plainJson = "";
            isTunnel = false;
            if (string.IsNullOrWhiteSpace(link)) return false;
            if (ConfigConverter.TryTunnel(link, out _, out _))
            {
                isTunnel = true;
                return false;
            }
            if (!XrayLinkParser.TryParseCustomConfig(link, out string parsed)) return false;
            if (!TryNormalizeBatchOutbound(parsed, cfg, warp, out probeDoc)) return false;
            plainJson = parsed;
            return true;
        }

        internal static bool TryNormalizeBatchOutbound(string outboundJson, AppConfig cfg, out string normalized)
            => TryNormalizeBatchOutbound(outboundJson, cfg, null, out normalized);

        internal static bool TryNormalizeBatchOutbound(string outboundJson, AppConfig cfg, WarpEndpoint warp, out string normalized)
        {
            normalized = "";
            if (string.IsNullOrWhiteSpace(outboundJson)) return false;
            JObject json;
            try { json = JObject.Parse(outboundJson); }
            catch { return false; }
            if (json["outbounds"] is not JArray input || input.Count != 1) return false;
            var hops = BuildSessionOutbounds(json, cfg, warp);
            if (hops.Count == 0) return false;
            var list = new JArray();
            foreach (var hop in hops)
            {
                if (hop is not JObject node) return false;
                if (node["protocol"] == null) return false;
                list.Add(node.DeepClone());
            }
            normalized = new JObject { ["outbounds"] = list }.ToString(Newtonsoft.Json.Formatting.None);
            return true;
        }

        private static WarpEndpoint WarpEndpointOrNull(WarpEndpoint endpoint)
            => endpoint != null && endpoint.SocksPort > 0 ? endpoint : null;

        private static WarpEndpoint CurrentWarpEndpoint()
        {
            var plan = WarpService.CurrentPlan;
            return WarpEndpointOrNull(plan?.Default ?? plan?.Endpoints.FirstOrDefault());
        }

        private static async Task<ProbeBatchStart> StartProbeBatchSessionAsync(
            IReadOnlyList<string> outboundJsonList, AppConfig cfg, bool udp, WarpEndpoint warp, CancellationToken ct)
        {
            var session = new ProbeBatchSession();
            var httpPorts = new List<int>();
            var udpPorts = new List<int>();
            for (int i = 0; i < outboundJsonList.Count; i++)
            {
                int httpPort = UniquePort(httpPorts);
                httpPorts.Add(httpPort);
                int stunPort = UniqueUdpPort(udpPorts);
                udpPorts.Add(stunPort);
                session.Slots.Add(new ProbeBatchSlot { HttpPort = httpPort, StunPort = stunPort });
            }

            string adapterIp = warp != null ? "" : XrayConfigWriter.ProbeSendThrough(cfg);
            if (!string.IsNullOrWhiteSpace(adapterIp) && !IsAvailableAdapterAddress(adapterIp))
            {
                LogBindNotice($"[Batch] Adapter {adapterIp} is not up right now - testing without binding");
                adapterIp = "";
            }

            string config = BuildProbeBatchConfig(outboundJsonList, session.Slots, udp, adapterIp);
            if (config.Length == 0)
                return new ProbeBatchStart { Error = "the batch cannot be expressed as one xray config" };

            session.CfgPath = Path.Combine(cfg.XrayDir, $"test_{Guid.NewGuid().ToString("N")}.json");
            Process proc = null;
            try
            {
                File.WriteAllText(session.CfgPath, config);
                proc = new Process();
                proc.StartInfo.FileName = Path.Combine(cfg.XrayDir, "xray.exe");
                proc.StartInfo.Arguments = $"run -c \"{session.CfgPath}\"";
                proc.StartInfo.UseShellExecute = false;
                proc.StartInfo.CreateNoWindow = true;
                var started = proc;
                await Task.Run(() => { started.Start(); }, ct).ConfigureAwait(false);
                JobManager.AddProcess(proc);
                var watch = Stopwatch.StartNew();
                if (!await WaitForUdpBatchReadyAsync(proc, session.Slots.Select(s => s.HttpPort).ToList(), ct)
                        .ConfigureAwait(false))
                {
                    string reason = proc.HasExited
                        ? "xray exited while the batch was starting"
                        : $"xray did not open the batch inbounds within {ProbeBatchReadyBudgetMs} ms";
                    try { proc.Kill(); } catch { }
                    try { proc.Dispose(); } catch { }
                    try { if (File.Exists(session.CfgPath)) File.Delete(session.CfgPath); } catch { }
                    return new ProbeBatchStart { Error = reason };
                }
                session.Proc = proc;
                if (SimpleLogger.Enabled)
                {
                    string via = adapterIp.Length > 0 ? $" via {adapterIp}" : "";
                    SimpleLogger.Log($"[Batch] {session.Count} configs{via}: one xray instance ready in {watch.ElapsedMilliseconds} ms");
                }
                return new ProbeBatchStart { Session = session };
            }
            catch (OperationCanceledException)
            {
                if (proc != null) { try { proc.Kill(); } catch { } try { proc.Dispose(); } catch { } }
                try { if (File.Exists(session.CfgPath)) File.Delete(session.CfgPath); } catch { }
                throw;
            }
            catch (Exception ex)
            {
                if (proc != null) { try { proc.Kill(); } catch { } try { proc.Dispose(); } catch { } }
                try { if (File.Exists(session.CfgPath)) File.Delete(session.CfgPath); } catch { }
                return new ProbeBatchStart { Error = ex.Message };
            }
        }

        private static async Task<(bool Ok, long RttMs)> ProbeStunAsync(int stunPort, CancellationToken ct)
        {
            try
            {
                return await ProbeUdpAsync(stunPort, ct, TimeoutMs, null, requireNtpReply: false, stun: true)
                    .ConfigureAwait(false);
            }
            catch
            {
                return (false, 0);
            }
        }

        private static async Task<ConfigTestResult> ProbeSlotAsync(
            ConfigTestResult res, ProbeBatchSlot slot, AppConfig cfg, bool fetchGeo, CancellationToken ct)
        {
            var geo = new ConfigTestResult();
            using var sideCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var client = new HttpClient(ProxyHandler(slot.HttpPort))
            {
                Timeout = TimeSpan.FromMilliseconds(ProbeFlowBudgetMs)
            };

            Task<(bool Ok, long RttMs)> stunTask = cfg.EnableUdpCapableNodes
                ? ProbeStunAsync(slot.StunPort, sideCts.Token)
                : Task.FromResult((Ok: true, RttMs: 0L));
            Task geoTask = fetchGeo
                ? FetchProbeGeoAsync(geo, client, res.OutboundJson, sideCts.Token)
                : Task.CompletedTask;

            var flow = await ReadProbeFlowAsync(client, ct).ConfigureAwait(false);
            res.Flowed = flow.Flowed;
            res.Success = flow.Flowed;
            res.Kind = flow.Slow
                ? ConfigPingKind.Slow
                : flow.Flowed ? ConfigPingKind.Ok : ConfigPingKind.NoData;
            res.PingOk = !flow.Slow && flow.Ttfb > 0;
            res.Ping = flow.Ttfb;
            res.FlowBytes = flow.Bytes;
            res.FlowMs = flow.Ms;
            res.FlowTarget = flow.Target;
            res.FlowReason = flow.Error;

            if (!flow.Flowed) sideCts.Cancel();

            var stun = await stunTask.ConfigureAwait(false);
            await geoTask.ConfigureAwait(false);
            res.UdpOk = stun.Ok;
            res.CountryCode = geo.CountryCode;
            res.Country = geo.Country;
            res.Continent = geo.Continent;

            if (SimpleLogger.Enabled && (flow.Flowed || flow.Slow))
            {
                string server = XrayLinkParser.ExtractServerAddress(res.OutboundJson);
                SimpleLogger.Log(flow.Flowed
                    ? $"[Flow] {server}: {flow.Bytes} bytes in {flow.Ms} ms via {flow.Target}"
                    : $"[Flow] {server}: answered in {flow.Ttfb} ms - too slow");
            }
            return res;
        }

        private static async Task<(bool Flowed, bool Slow, long Ttfb, long Bytes, long Ms, string Target, string Error)>
            ReadProbeFlowAsync(HttpClient client, CancellationToken ct)
        {
            string lastError = "no target carried data";
            for (int i = 0; i < ProbeFlowTargets.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                string target = ProbeFlowTargets[i];
                if (i == 0) await WarmUpFlowTargetAsync(client, target, ct).ConfigureAwait(false);
                long gate = i == 0 ? MaxAcceptedPingMs : 0;
                var read = await ReadProbeTargetAsync(client, target, gate, ct).ConfigureAwait(false);
                if (read.Slow) return (false, true, read.Ttfb, 0, read.Ms, target, read.Error);
                if (read.Flowed) return (true, false, read.Ttfb, read.Bytes, read.Ms, target, "");
                lastError = read.Error;
            }
            return (false, false, 0, 0, 0, "", lastError);
        }

        private static async Task<(bool Flowed, bool Slow, long Ttfb, long Bytes, long Ms, string Error)>
            ReadProbeTargetAsync(HttpClient client, string target, long ttfbGateMs, CancellationToken ct)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(ProbeFlowBudgetMs);
            var sw = Stopwatch.StartNew();
            long ttfb = 0;
            long total = 0;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, target);
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0");
                using var resp = await client
                    .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    return (false, false, 0, 0, sw.ElapsedMilliseconds, $"HTTP {(int)resp.StatusCode} from {target}");

                using var stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                byte[] buffer = new byte[FlowSampleBufferSize];
                while (total < FlowMinBytes)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), timeoutCts.Token)
                        .ConfigureAwait(false);
                    if (read <= 0) break;
                    if (ttfb == 0)
                    {
                        ttfb = sw.ElapsedMilliseconds;
                        if (ttfbGateMs > 0 && ttfb > ttfbGateMs)
                        {
                            sw.Stop();
                            return (false, true, ttfb, total, sw.ElapsedMilliseconds,
                                $"answered in {ttfb} ms - too slow");
                        }
                    }
                    total += read;
                }
                sw.Stop();
                if (total >= FlowMinBytes)
                    return (true, false, ttfb, total, sw.ElapsedMilliseconds, "");
                return (false, false, ttfb, total, sw.ElapsedMilliseconds, total <= 0
                    ? $"no payload from {target}"
                    : $"only {total} bytes from {target}");
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return (false, false, ttfb, total, sw.ElapsedMilliseconds, $"timed out on {target}");
            }
            catch (Exception ex)
            {
                return (false, false, ttfb, total, sw.ElapsedMilliseconds, $"{target}: {ex.Message}");
            }
        }

        private static async Task FetchProbeGeoAsync(
            ConfigTestResult geo, HttpClient client, string outboundJson, CancellationToken ct)
        {
            try
            {
                string serverKey = GeoServerKey(outboundJson);
                if (TryApplyCachedGeo(serverKey, geo)) return;
                using var geoReq = new HttpRequestMessage(HttpMethod.Get, "https://get.geojs.io/v1/ip/geo.json");
                geoReq.Headers.ConnectionClose = true;
                geoReq.Headers.UserAgent.ParseAdd("Mozilla/5.0");
                using var geoResp = await client.SendAsync(geoReq, ct).ConfigureAwait(false);
                if (!geoResp.IsSuccessStatusCode) return;
                var geoJson = JObject.Parse(await geoResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                string code = geoJson["country_code"]?.ToString() ?? "";
                string country = geoJson["country"]?.ToString() ?? "";
                string continent = MapContinent(geoJson["continent_code"]?.ToString() ?? "");
                if (code.Length == 0 && country.Length == 0) return;
                geo.CountryCode = code;
                geo.Country = country;
                geo.Continent = continent;
                string exitIp = (geoJson["ip"]?.ToString() ?? "").Trim();
                StoreGeo(serverKey, exitIp.Length > 0 ? "ip|" + exitIp : "", code, country, continent);
            }
            catch
            {
            }
        }

        public static async Task ProbeBatchAsync(
            IReadOnlyList<string> links, AppConfig cfg, CancellationToken ct, bool fetchGeo,
            Action<ConfigTestResult> onResult, Func<bool> shouldKeepScheduling)
        {
            if (links == null || links.Count == 0) return;
            onResult ??= _ => { };
            object emitLock = new object();
            void Emit(ConfigTestResult result)
            {
                if (result == null) return;
                lock (emitLock) onResult(result);
            }

            var batchable = new List<(string Link, string ProbeDoc, string Plain)>();
            var singles = new List<string>();
            var adapter = TestAdapter(cfg);
            var probeWarp = WarpEndpointOrNull(WarpService.ForProbe(adapter.Name, adapter.Ip));
            for (int i = 0; i < links.Count; i++)
            {
                if (TryPrepareBatchOutbound(links[i], cfg, probeWarp, out string probeDoc, out string plain, out _))
                {
                    batchable.Add((links[i], probeDoc, plain));
                    continue;
                }
                singles.Add(links[i]);
            }

            if (batchable.Count < 2)
            {
                var only = new List<string>(singles.Count + batchable.Count);
                only.AddRange(singles);
                foreach (var item in batchable) only.Add(item.Link);
                await RunProbeSinglesAsync(only, cfg, ct, fetchGeo, Emit, shouldKeepScheduling).ConfigureAwait(false);
                return;
            }

            var singleRun = singles.Count > 0
                ? RunProbeSinglesAsync(singles, cfg, ct, fetchGeo, Emit, shouldKeepScheduling)
                : Task.CompletedTask;

            using var batchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var start = await StartProbeBatchSessionAsync(
                    batchable.Select(b => b.ProbeDoc).ToList(), cfg, cfg.EnableUdpCapableNodes, probeWarp, batchCts.Token)
                .ConfigureAwait(false);

            if (start.Session == null)
            {
                if (SimpleLogger.Enabled && !batchCts.IsCancellationRequested)
                {
                    SimpleLogger.Log(
                        $"[Batch] {batchable.Count} configs: the shared instance failed ({start.Error}) - testing one instance per config instead");
                }
                await RunProbeSinglesAsync(batchable.Select(b => b.Link).ToList(), cfg, ct, fetchGeo, Emit, shouldKeepScheduling)
                    .ConfigureAwait(false);
                await singleRun.ConfigureAwait(false);
                return;
            }

            try
            {
                var running = new List<Task<ConfigTestResult>>();
                for (int i = 0; i < start.Session.Count && i < batchable.Count; i++)
                {
                    var slot = start.Session.Slots[i];
                    var item = batchable[i];
                    var res = new ConfigTestResult { Link = item.Link, OutboundJson = item.Plain };
                    running.Add(Task.Run(() => ProbeSlotAsync(res, slot, cfg, fetchGeo, batchCts.Token), batchCts.Token));
                }

                bool stopping = false;
                while (running.Count > 0)
                {
                    var done = await Task.WhenAny(running).ConfigureAwait(false);
                    running.Remove(done);
                    ConfigTestResult result = null;
                    try
                    {
                        result = await done.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        SimpleLogger.LogOnce("probe-batch-slot", $"[Batch] a config probe failed: {ex.Message}");
                    }

                    if (stopping) continue;
                    Emit(result);
                    if (shouldKeepScheduling != null && !shouldKeepScheduling())
                    {
                        stopping = true;
                        batchCts.Cancel();
                    }
                }
            }
            finally
            {
                start.Session.Dispose();
            }

            await singleRun.ConfigureAwait(false);
        }

        private static Task RunProbeSinglesAsync(
            IReadOnlyList<string> links, AppConfig cfg, CancellationToken ct, bool fetchGeo,
            Action<ConfigTestResult> onResult, Func<bool> shouldKeepScheduling)
        {
            var queue = new Queue<string>(links);
            return ConfigProbeRunner.RunAsync(
                queue,
                5,
                (link, token) => TestConfigAsync(link, cfg, token, fetchGeo: fetchGeo, verifyFlow: true),
                onResult,
                shouldKeepScheduling,
                ct);
        }

        public static async Task<SpeedStabilityResult[]> SpeedBatchAsync(
            IReadOnlyList<string> outboundJsonList, AppConfig cfg, CancellationToken ct,
            IReadOnlyList<string> preferredTargets = null, Action<int> onSlotDone = null, bool verifyFlow = true)
        {
            if (outboundJsonList == null || outboundJsonList.Count == 0)
                return Array.Empty<SpeedStabilityResult>();

            int count = outboundJsonList.Count;
            var results = new SpeedStabilityResult[count];
            for (int i = 0; i < count; i++) results[i] = new SpeedStabilityResult();

            string Preferred(int index)
                => preferredTargets != null && index < preferredTargets.Count ? preferredTargets[index] : null;

            int completed = 0;
            void NoteDone()
            {
                int done = Interlocked.Increment(ref completed);
                if (onSlotDone == null) return;
                try { onSlotDone(done); } catch { }
            }

            var singles = new List<Task>();
            async Task SampleSingleAsync(int index)
            {
                results[index] = await TestSpeedStabilityAsync(
                    outboundJsonList[index], cfg, ct, Preferred(index), verifyFlow).ConfigureAwait(false);
                NoteDone();
            }

            var batchable = new List<int>();
            var normalized = new string[count];
            var speedWarp = CurrentWarpEndpoint();
            for (int i = 0; i < count; i++)
            {
                if (!TryNormalizeBatchOutbound(outboundJsonList[i], cfg, speedWarp, out string single)) continue;
                normalized[i] = single;
                batchable.Add(i);
            }

            if (batchable.Count < 2)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = i;
                    singles.Add(Task.Run(() => SampleSingleAsync(index), ct));
                }
                await AwaitSpeedRunAsync(singles).ConfigureAwait(false);
                return results;
            }

            using var batchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var start = await StartProbeBatchSessionAsync(
                    batchable.Select(i => normalized[i]).ToList(), cfg, udp: false, speedWarp, batchCts.Token)
                .ConfigureAwait(false);

            if (start.Session == null)
            {
                if (SimpleLogger.Enabled && !batchCts.IsCancellationRequested)
                {
                    SimpleLogger.Log(
                        $"[Batch] {batchable.Count} speed tests: the shared instance failed ({start.Error}) - testing one instance per config instead");
                }
                for (int i = 0; i < count; i++) singles.Add(Task.Run(() => SampleSingleAsync(i), ct));
                await AwaitSpeedRunAsync(singles).ConfigureAwait(false);
                return results;
            }

            try
            {
                var running = new List<Task>();
                for (int slot = 0; slot < start.Session.Count; slot++)
                {
                    int index = batchable[slot];
                    int httpPort = start.Session.Slots[slot].HttpPort;
                    string preferred = Preferred(index);
                    running.Add(Task.Run(async () =>
                    {
                        results[index] = await SampleSpeedSlotAsync(httpPort, preferred, verifyFlow, batchCts.Token)
                            .ConfigureAwait(false);
                        NoteDone();
                    }, batchCts.Token));
                }
                for (int i = 0; i < count; i++)
                {
                    if (batchable.Contains(i)) continue;
                    int index = i;
                    singles.Add(Task.Run(() => SampleSingleAsync(index), ct));
                }
                await AwaitSpeedRunAsync(running).ConfigureAwait(false);
            }
            finally
            {
                start.Session.Dispose();
            }

            await AwaitSpeedRunAsync(singles).ConfigureAwait(false);
            return results;
        }

        private static async Task AwaitSpeedRunAsync(List<Task> running)
        {
            if (running.Count == 0) return;
            try
            {
                await Task.WhenAll(running).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SimpleLogger.LogOnce("speed-batch-slot", $"[Batch] a speed test failed: {ex.Message}");
            }
        }

        private static async Task<SpeedStabilityResult> SampleSpeedSlotAsync(
            int httpPort, string? preferredTarget, bool verifyFlow, CancellationToken ct)
        {
            var res = new SpeedStabilityResult();
            using var client = new HttpClient(ProxyHandler(httpPort))
            {
                Timeout = TimeSpan.FromMilliseconds(10000)
            };
            ct.ThrowIfCancellationRequested();

            if (!verifyFlow)
            {
                var legacy = await SampleSpeedWindowsAsync(client, SpeedTestUrl, ct, 0, 0).ConfigureAwait(false);
                res.Target = SpeedTestUrl;
                FillSpeedResult(legacy, res);
                return res;
            }

            var targets = new List<string>();
            if (!string.IsNullOrWhiteSpace(preferredTarget) && SpeedTestTargets.Contains(preferredTarget!))
                targets.Add(preferredTarget!);
            foreach (string speedTarget in SpeedTestTargets)
                if (!targets.Contains(speedTarget)) targets.Add(speedTarget);
            if (!string.IsNullOrWhiteSpace(preferredTarget)
                && !targets.Contains(preferredTarget!)
                && FlowProbeTargets.Contains(preferredTarget!))
                targets.Add(preferredTarget!);
            foreach (string flowTarget in FlowProbeTargets)
                if (!targets.Contains(flowTarget)) targets.Add(flowTarget);
            if (!string.IsNullOrWhiteSpace(preferredTarget) && !targets.Contains(preferredTarget!))
                targets.Add(preferredTarget!);

            string lastError = "no target carried data";
            foreach (string target in targets)
            {
                ct.ThrowIfCancellationRequested();
                await WarmUpFlowTargetAsync(client, target, ct).ConfigureAwait(false);
                var samples = await SampleSpeedWindowsAsync(client, target, ct, FlowReadBudgetMs, FlowMinBytes)
                    .ConfigureAwait(false);
                if (!samples.Flowed)
                {
                    lastError = $"{samples.FailureReason} on {target}";
                    continue;
                }
                res.Target = target;
                FillSpeedResult(samples, res);
                return res;
            }
            res.FailureReason = lastError;
            return res;
        }
    }
}
