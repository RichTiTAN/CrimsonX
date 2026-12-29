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
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;

namespace CrimsonX.Services.Proton
{
    public static class ProtonAutoPicker
    {
        public const int ProbePort = 443;

        public const int TunnelProbeTimeoutMs = 2500;

        public const int DirectProbeTimeoutMs = 3000;

        public const int TunnelBudgetMs = 8000;

        public const int DirectBudgetMs = 6000;

        public const int TunnelParallel = 12;

        public const int DirectParallel = 16;

        public const int PerCountry = 6;

        private const int TunnelWaitMs = 3000;

        private static readonly byte[] ProbePayload = Encoding.ASCII.GetBytes("HEAD / HTTP/1.0\r\n\r\n");

        public sealed class Sample
        {
            public string Country { get; init; } = "";

            public string Endpoint { get; init; } = "";

            public bool Ok { get; init; }

            public long Ms { get; init; } = -1;

            public bool TimedOut { get; init; }

            public string Error { get; init; } = "";
        }

        public sealed class Pick
        {
            public string Country { get; init; } = "";

            public string Endpoint { get; init; } = "";

            public long Ms { get; init; } = -1;

            public string Route { get; init; } = "";

            public string Ranking { get; init; } = "";

            public int Probed { get; init; }

            public int Answered { get; init; }
        }

        public static bool IsAuto(string? country)
            => string.Equals((country ?? "").Trim(), ProfilePaths.AutoLocation, StringComparison.OrdinalIgnoreCase);

        public static string SeedCountry(AppConfig? config)
        {
            var nodes = ProtonExitCache.LoadNodes(config);
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node == null) continue;
                string country = (node.Country ?? "").Trim().ToUpperInvariant();
                if (country.Length == 2) return country;
            }
            var codes = ProtonLocations.Codes;
            return codes.Count > 0 ? codes[0] : "";
        }

        public static Task<string> SeedCountryAsync(AppConfig? config, CancellationToken ct = default)
            => Task.Run(() => SeedCountry(config), ct);

        public static Sample? ChooseBest(IEnumerable<Sample>? samples)
        {
            if (samples == null) return null;
            Sample? best = null;
            foreach (var sample in samples)
            {
                if (sample == null || !sample.Ok || sample.Ms < 0) continue;
                if (best == null || sample.Ms < best.Ms) best = sample;
            }
            return best;
        }

        public static Task<Pick?> PickAsync(AppConfig? config, bool throughTunnel, CancellationToken ct)
            => Task.Run(() => PickCoreAsync(config, throughTunnel, ct), ct);

        private static async Task<Pick?> PickCoreAsync(AppConfig? config, bool throughTunnel, CancellationToken ct)
        {
            var targets = SelectTargets(ProtonExitCache.LoadNodes(config));
            if (targets.Count == 0)
            {
                SimpleLogger.Log("[Proton] auto pick: the cached directory has no Proton endpoint to probe");
                return null;
            }
            int socksPort = 0;
            string route = "direct";
            if (throughTunnel)
            {
                socksPort = await ListeningSocksAsync(ct).ConfigureAwait(false);
                if (socksPort <= 0)
                {
                    SimpleLogger.Log($"[Proton] auto pick: the entry tunnel 127.0.0.1:{ExitNodeChain.XrayProxyPort} was not listening after {TunnelWaitMs} ms; the Proton exit probe has to use it, so no direct probe is taken");
                    return null;
                }
                route = $"entry tunnel 127.0.0.1:{socksPort} ({(WarpService.Active ? "warp entry" : "pool entry")})";
            }
            string user = "";
            string password = "";
            if (socksPort > 0 && config != null && config.AllowLanConnections && config.EnableLanAuth)
            {
                user = config.LanAuthUsername ?? "";
                password = config.LanAuthPassword ?? "";
            }
            int timeoutMs = socksPort > 0 ? TunnelProbeTimeoutMs : DirectProbeTimeoutMs;
            int budgetMs = socksPort > 0 ? TunnelBudgetMs : DirectBudgetMs;
            int parallel = socksPort > 0 ? TunnelParallel : DirectParallel;
            SimpleLogger.Log($"[Proton] auto pick: probing {targets.Count} endpoint(s) on {ProbePort} via {route}");
            await ProbeAsync(targets[0], socksPort, user, password, Math.Min(timeoutMs, 1200), ct).ConfigureAwait(false);
            var samples = await RunAsync(targets, socksPort, user, password, timeoutMs, parallel, budgetMs, ct).ConfigureAwait(false);
            var best = ChooseBest(samples);
            int answered = 0;
            int timedOut = 0;
            int failed = 0;
            string firstError = "";
            for (int i = 0; i < samples.Length; i++)
            {
                var sample = samples[i];
                if (sample == null)
                {
                    failed++;
                    if (firstError.Length == 0) firstError = "the probe budget ran out before this endpoint was tried";
                    continue;
                }
                if (sample.Ok)
                {
                    answered++;
                    continue;
                }
                if (sample.TimedOut) timedOut++;
                else failed++;
                if (firstError.Length == 0 && sample.Error.Length > 0) firstError = sample.Error;
            }
            if (best == null)
            {
                SimpleLogger.Log($"[Proton] auto pick: no endpoint answered on {ProbePort} via {route} ({targets.Count} probed, {answered} answered, {timedOut} timed out, {failed} failed, first: {firstError})");
                return null;
            }
            string ranking = Ranking(samples);
            SimpleLogger.Log($"[Proton] auto pick: fastest {best.Country} {best.Endpoint}:{ProbePort} {best.Ms} ms via {route}; per country: {ranking}; {answered}/{targets.Count} answered");
            return new Pick
            {
                Country = best.Country,
                Endpoint = best.Endpoint,
                Ms = best.Ms,
                Route = route,
                Ranking = ranking,
                Probed = targets.Count,
                Answered = answered
            };
        }

        private static List<ProtonNode> SelectTargets(List<ProtonNode> nodes)
        {
            var targets = new List<ProtonNode>();
            if (nodes.Count == 0) return targets;
            var perCountry = new Dictionary<string, int>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node == null) continue;
                string country = (node.Country ?? "").Trim().ToUpperInvariant();
                string endpoint = (node.Endpoint ?? "").Trim();
                if (country.Length != 2) continue;
                if (!IPAddress.TryParse(endpoint, out _)) continue;
                if (!seen.Add(endpoint)) continue;
                perCountry.TryGetValue(country, out int taken);
                if (taken >= PerCountry) continue;
                perCountry[country] = taken + 1;
                targets.Add(node);
            }
            return targets;
        }

        private static string Ranking(Sample?[] samples)
        {
            var best = new Dictionary<string, long>(StringComparer.Ordinal);
            for (int i = 0; i < samples.Length; i++)
            {
                var sample = samples[i];
                if (sample == null || !sample.Ok || sample.Ms < 0) continue;
                if (!best.TryGetValue(sample.Country, out long ms) || sample.Ms < ms) best[sample.Country] = sample.Ms;
            }
            var parts = new List<string>(best.Count);
            foreach (var pair in best.OrderBy(item => item.Value)) parts.Add($"{pair.Key} {pair.Value}");
            return string.Join(", ", parts);
        }

        private static async Task<Sample?[]> RunAsync(List<ProtonNode> targets, int socksPort, string user, string password,
            int timeoutMs, int parallel, int budgetMs, CancellationToken ct)
        {
            var samples = new Sample?[targets.Count];
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(budgetMs);
            int next = -1;
            int workers = Math.Min(parallel, targets.Count);
            var running = new Task[workers];
            for (int i = 0; i < workers; i++)
            {
                running[i] = Task.Run(async () =>
                {
                    while (true)
                    {
                        int index = Interlocked.Increment(ref next);
                        if (index >= targets.Count || budget.IsCancellationRequested) return;
                        ct.ThrowIfCancellationRequested();
                        samples[index] = await ProbeAsync(targets[index], socksPort, user, password, timeoutMs, budget.Token).ConfigureAwait(false);
                    }
                }, ct);
            }
            try
            {
                await Task.WhenAll(running).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
            }
            return samples;
        }

        private static async Task<int> ListeningSocksAsync(CancellationToken ct)
        {
            int port = ExitNodeChain.XrayProxyPort;
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TunnelWaitMs);
            try
            {
                return await ProtonTransport.WaitListeningAsync(port, TimeSpan.FromMilliseconds(TunnelWaitMs), wait.Token).ConfigureAwait(false)
                    ? port
                    : 0;
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return 0;
            }
        }

        private static async Task<Sample> ProbeAsync(ProtonNode node, int socksPort, string user, string password, int timeoutMs, CancellationToken ct)
        {
            string country = (node.Country ?? "").Trim().ToUpperInvariant();
            string endpoint = (node.Endpoint ?? "").Trim();
            if (socksPort > 0)
            {
                var result = await TunnelHopProbe.ProbeEndpointAsync(socksPort, endpoint, ProbePort, timeoutMs, ct, user, password).ConfigureAwait(false);
                return new Sample
                {
                    Country = country,
                    Endpoint = endpoint,
                    Ok = result.Ok,
                    Ms = result.Ms,
                    TimedOut = result.TimedOut,
                    Error = result.Error
                };
            }
            return await DirectSampleAsync(country, endpoint, ProbePort, timeoutMs, ct).ConfigureAwait(false);
        }

        private static async Task<Sample> DirectSampleAsync(string country, string endpoint, int port, int timeoutMs, CancellationToken ct)
        {
            if (!IPAddress.TryParse(endpoint, out var address))
                return new Sample { Country = country, Endpoint = endpoint, Error = $"{endpoint} is not an address" };
            try
            {
                using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeoutMs);
                await socket.ConnectAsync(address, port, cts.Token).ConfigureAwait(false);
                var watch = Stopwatch.StartNew();
                await socket.SendAsync(ProbePayload, SocketFlags.None, cts.Token).ConfigureAwait(false);
                try
                {
                    var answer = new byte[1];
                    await socket.ReceiveAsync(answer, SocketFlags.None, cts.Token).ConfigureAwait(false);
                }
                catch (SocketException) { }
                watch.Stop();
                return new Sample { Country = country, Endpoint = endpoint, Ok = true, Ms = watch.ElapsedMilliseconds };
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return new Sample
                {
                    Country = country,
                    Endpoint = endpoint,
                    TimedOut = true,
                    Error = $"{endpoint}:{port} timed out after {timeoutMs} ms"
                };
            }
            catch (SocketException ex)
            {
                return new Sample
                {
                    Country = country,
                    Endpoint = endpoint,
                    Error = $"{endpoint}:{port} {ex.SocketErrorCode}"
                };
            }
        }
    }
}
