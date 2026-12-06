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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CrimsonX.Services
{
    public static class TunnelHealthMonitor
    {
        internal const int HopTimeoutMs = 1500;

        internal const int LoadedHopTimeoutMs = 4000;

        internal const int HeavyHopTimeoutMs = 6000;

        internal const int WarmupRounds = 2;

        internal const int WarmupIntervalMs = 10000;

        internal const int SteadyIntervalMs = 30000;

        internal const int ConfirmAttempts = 6;

        internal const int ConfirmWindowMs = 30000;

        internal const int ConfirmTimeoutMs = 3000;

        internal const int RecoveringIntervalMs = 10000;

        internal const int TrafficVetoWindowMs = 30000;

        internal const int IpsecSilentRoundsBeforeRestart = 2;

        internal static int ConfirmGapMs => ConfirmWindowMs / ConfirmAttempts;

        internal enum HopKind
        {
            Stock,

            Awg,

            Ipsec
        }

        internal enum Verdict
        {
            Keep,

            Suspect,

            Down
        }

        internal sealed class Hop
        {
            public string Group = "";

            public string Key = "";

            public string Tag = "";

            public string Label = "";

            public int Port;

            public HopKind Kind = HopKind.Stock;

            public string Id => Group + "|" + Key + "|" + Port;
        }

        internal sealed class ProbeHit
        {
            public Hop Hop;

            public TunnelHopProbe.TResult Probe;
        }

        internal static int DelayFor(int warmupRoundsDone, bool recovering)
            => recovering                      ? RecoveringIntervalMs
             : warmupRoundsDone < WarmupRounds ? WarmupIntervalMs
                                               : SteadyIntervalMs;

        internal static int ProbeTimeoutFor(double bytesPerSec)
            => bytesPerSec >= 2000000 ? HeavyHopTimeoutMs
             : bytesPerSec >= 512000  ? LoadedHopTimeoutMs
                                      : HopTimeoutMs;

        internal static List<Hop> Hops()
        {
            var hops = new List<Hop>();
            foreach (string group in new[] { TunnelEngine.GroupCustom, TunnelEngine.GroupRules })
            {
                foreach (var target in TunnelEngine.PlannedTargets(group))
                {
                    if (target == null || target.Port <= 0) continue;
                    string key = target.Key ?? "";
                    if (hops.Any(h => h.Group == group && h.Key == key && h.Port == target.Port)) continue;
                    hops.Add(new Hop
                    {
                        Group = group,
                        Key = key,
                        Tag = target.Tag ?? "",
                        Label = target.Parsed?.Label ?? key,
                        Port = target.Port,
                        Kind = target.Parsed?.RequiresIpsec == true ? HopKind.Ipsec
                             : target.Parsed?.RequiresAwg == true   ? HopKind.Awg
                                                                    : HopKind.Stock
                    });
                }
            }
            return hops;
        }

        internal static async Task<bool> ProbeHopAsync(Hop hop, int timeoutMs, CancellationToken token)
        {
            if (hop == null || hop.Port <= 0) return false;
            var probe = await TunnelHopProbe.ProbeAsync(hop.Port, timeoutMs, token).ConfigureAwait(false);
            return probe.Ok;
        }

        internal static Verdict Decide(HopKind kind, bool definitive, bool trafficFlowing, int silentRounds)
        {
            if (definitive) return Verdict.Down;
            if (trafficFlowing) return Verdict.Keep;
            int needed = kind == HopKind.Ipsec ? IpsecSilentRoundsBeforeRestart : 1;
            return silentRounds >= needed ? Verdict.Down : Verdict.Suspect;
        }

        internal static async Task<List<ProbeHit>> ProbeDetailedAsync(IEnumerable<Hop> hops, int timeoutMs,
            CancellationToken token, bool firstTargetOnly = false)
        {
            var list = (hops ?? Enumerable.Empty<Hop>()).ToList();
            if (list.Count == 0) return new List<ProbeHit>();
            var results = await Task
                .WhenAll(list.Select(hop => ProbeDetailedHopAsync(hop, timeoutMs, token, firstTargetOnly)))
                .ConfigureAwait(false);
            return results.ToList();
        }

        private static async Task<ProbeHit> ProbeDetailedHopAsync(Hop hop, int timeoutMs, CancellationToken token,
            bool firstTargetOnly)
        {
            var hit = new ProbeHit { Hop = hop, Probe = new TunnelHopProbe.TResult { Error = "no socks port" } };
            if (hop == null || hop.Port <= 0) return hit;
            hit.Probe = await TunnelHopProbe
                .ProbeAsync(hop.Port, timeoutMs, token, firstTargetOnly: firstTargetOnly).ConfigureAwait(false);
            return hit;
        }


        internal static async Task<List<Hop>> ProbeAsync(IEnumerable<Hop> hops, CancellationToken token)
        {
            var list = (hops ?? Enumerable.Empty<Hop>()).ToList();
            if (list.Count == 0) return new List<Hop>();
            var results = await Task.WhenAll(list.Select(hop => ProbeHopAsync(hop, HopTimeoutMs, token))).ConfigureAwait(false);
            var failed = new List<Hop>();
            for (int i = 0; i < list.Count; i++)
            {
                if (!results[i]) failed.Add(list[i]);
            }
            return failed;
        }

        internal static async Task<bool> ConfirmAsync(
            Func<CancellationToken, Task<bool>> probe, CancellationToken token,
            int attempts = ConfirmAttempts, int gapMs = -1, int windowMs = ConfirmWindowMs)
        {
            if (probe == null) return false;
            if (gapMs < 0) gapMs = ConfirmGapMs;
            int count = Math.Max(1, attempts);
            var clock = Stopwatch.StartNew();
            for (int attempt = 0; attempt < count; attempt++)
            {
                if (token.IsCancellationRequested) return false;
                if (attempt > 0)
                {
                    int untilNext = attempt * gapMs - (int)clock.ElapsedMilliseconds;
                    if (untilNext > 0 && !await WaitAsync(untilNext, token).ConfigureAwait(false)) return false;
                }
                bool answered;
                try { answered = await probe(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
                if (answered) return true;
                if (clock.ElapsedMilliseconds >= windowMs) break;
            }
            return false;
        }

        internal static async Task RunAsync(Func<bool> isConnected, Func<bool> isBusy,
            Func<bool> trafficFlowing, Func<double> bytesPerSec,
            Action<Hop> onHopSuspect, Action<Hop> onHopLost, Action onTunnelsAnswered,
            CancellationToken token)
        {
            var down = new Dictionary<string, Hop>(StringComparer.Ordinal);
            var silent = new Dictionary<string, int>(StringComparer.Ordinal);
            bool busyLinkLogged = false;
            bool suspectRaised = false;
            int warmupRounds = 0;
            bool recovering = false;
            while (!token.IsCancellationRequested)
            {
                if (!await WaitAsync(DelayFor(warmupRounds, recovering), token).ConfigureAwait(false)) return;
                if (!isConnected())
                {
                    down.Clear();
                    silent.Clear();
                    busyLinkLogged = false;
                    suspectRaised = false;
                    recovering = false;
                    warmupRounds = 0;
                    continue;
                }
                if (isBusy != null && isBusy()) continue;
                var hops = Hops();
                if (hops.Count == 0)
                {
                    if (down.Count == 0) continue;
                    down.Clear();
                    silent.Clear();
                    busyLinkLogged = false;
                    suspectRaised = false;
                    recovering = false;
                    onTunnelsAnswered?.Invoke();
                    continue;
                }
                if (!recovering) warmupRounds++;
                foreach (var hop in hops)
                {
                    if (hop.Kind != HopKind.Ipsec) continue;
                    TunnelTrafficWatch.SampleInterface(hop.Id, IpsecTunnelEngine.LocalIpFor(hop.Group, hop.Tag));
                }
                double rate = bytesPerSec != null ? bytesPerSec() : 0;
                var hits = await ProbeDetailedAsync(hops, ProbeTimeoutFor(rate), token).ConfigureAwait(false);
                if (token.IsCancellationRequested) return;

                if (recovering)
                {
                    var failedIds = new HashSet<string>(
                        hits.Where(hit => hit.Probe == null || !hit.Probe.Ok).Select(hit => hit.Hop.Id),
                        StringComparer.Ordinal);
                    foreach (var hop in hops)
                    {
                        if (!failedIds.Contains(hop.Id))
                        {
                            down.Remove(hop.Id);
                            silent.Remove(hop.Id);
                            continue;
                        }
                        if (down.ContainsKey(hop.Id)) continue;
                        down[hop.Id] = hop;
                        SimpleLogger.Log(
                            $"[Tunnel] ({hop.Group}) the hop '{hop.Label}' on 127.0.0.1:{hop.Port} is silent as well.");
                        onHopLost?.Invoke(hop);
                    }
                    if (down.Count > 0) continue;
                    suspectRaised = false;
                    recovering = false;
                    warmupRounds = WarmupRounds;
                    busyLinkLogged = false;
                    onTunnelsAnswered?.Invoke();
                    continue;
                }

                var failed = hits.Where(hit => hit.Probe == null || !hit.Probe.Ok).ToList();
                if (failed.Count == 0)
                {
                    silent.Clear();
                    busyLinkLogged = false;
                    if (suspectRaised)
                    {
                        suspectRaised = false;
                        onTunnelsAnswered?.Invoke();
                    }
                    continue;
                }

                if (trafficFlowing != null && trafficFlowing())
                {
                    if (!busyLinkLogged)
                    {
                        busyLinkLogged = true;
                        SimpleLogger.Log(
                            $"[Tunnel] ({failed[0].Hop.Group}) the probes stayed silent but traffic moved through " +
                            "the tunnel; the session is kept.");
                    }
                    if (suspectRaised)
                    {
                        suspectRaised = false;
                        onTunnelsAnswered?.Invoke();
                    }
                    continue;
                }
                busyLinkLogged = false;

                var stillFailing = new HashSet<string>(failed.Select(hit => hit.Hop.Id), StringComparer.Ordinal);
                foreach (var hop in hops)
                {
                    if (!stillFailing.Contains(hop.Id)) silent.Remove(hop.Id);
                }

                var confirmed = new List<ProbeHit>();
                foreach (var hit in failed)
                {
                    if (hit.Probe != null && hit.Probe.Definitive)
                    {
                        confirmed.Add(hit);
                        continue;
                    }
                    bool answered = await ConfirmAsync(async ct =>
                    {
                        var attempt = await TunnelHopProbe
                            .ProbeAsync(hit.Hop.Port, ConfirmTimeoutMs, ct, firstTargetOnly: true).ConfigureAwait(false);
                        return attempt.Ok;
                    }, token).ConfigureAwait(false);
                    if (answered) continue;
                    confirmed.Add(hit);
                }
                if (confirmed.Count == 0)
                {
                    SimpleLogger.Log(
                        $"[Tunnel] ({failed[0].Hop.Group}) a probe round came back empty but the confirm window " +
                        "answered; the session is kept.");
                    continue;
                }
                bool anyDown = false;
                foreach (var hit in confirmed)
                {
                    var hop = hit.Hop;
                    silent.TryGetValue(hop.Id, out int rounds);
                    rounds++;
                    silent[hop.Id] = rounds;
                    if (Decide(hop.Kind, hit.Probe != null && hit.Probe.Definitive, false, rounds) == Verdict.Suspect)
                    {
                        if (rounds == 1)
                        {
                            SimpleLogger.Log(
                                $"[Tunnel] ({hop.Group}) the hop '{hop.Label}' on 127.0.0.1:{hop.Port} stayed silent " +
                                "through the confirm window; it is watched before any restart.");
                            suspectRaised = true;
                            onHopSuspect?.Invoke(hop);
                        }
                        continue;
                    }
                    down[hop.Id] = hop;
                    SimpleLogger.Log(
                        $"[Tunnel] ({hop.Group}) the hop '{hop.Label}' on 127.0.0.1:{hop.Port} stayed silent through " +
                        $"{rounds} confirm window(s).");
                    onHopLost?.Invoke(hop);
                    anyDown = true;
                }
                if (anyDown) recovering = true;
            }
        }

        private static async Task<bool> WaitAsync(int milliseconds, CancellationToken token)
        {
            if (milliseconds <= 0) return !token.IsCancellationRequested;
            try { await Task.Delay(milliseconds, token).ConfigureAwait(false); }
            catch { return false; }
            return !token.IsCancellationRequested;
        }
    }
}