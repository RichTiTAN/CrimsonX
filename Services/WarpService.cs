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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using CrimsonX.Localization;

namespace CrimsonX.Services
{
    public sealed class WarpStartException : Exception
    {
        public WarpStartException(string message) : base(message) { }

        public WarpStartException(string message, Exception inner) : base(message, inner) { }

        public string Detail { get; init; } = "";

        public bool Retryable { get; init; } = true;
    }

    public static class WarpService
    {
        private const int MasqueMtu = 1280;

        private const int ReadyTimeoutMs = 90000;

        private const int ProbeAttempts = 3;

        internal const int ProbePasses = 2;

        internal const int ProbeGapMs = 1000;

        private const int StartRetries = 3;

        private const int RestartAttempts = 3;

        private const string TraceUrl = "https://www.cloudflare.com/cdn-cgi/trace";

        private static readonly object Sync = new();

        private static readonly List<AetherRuntime> Runtimes = new();

        private static readonly Dictionary<string, Task> Verifications = new(StringComparer.Ordinal);

        private static readonly HashSet<AetherRuntime> Stopped = new();

        private static readonly HashSet<string> Restarting = new(StringComparer.Ordinal);

        private static readonly HashSet<string> RestartGaveUp = new(StringComparer.Ordinal);

        private static readonly Dictionary<string, LogDedupe.WindowCounter> WarpLogCounters = new(StringComparer.Ordinal);

        private static Process? _shimProcess;

        private static readonly ConcurrentQueue<string> ShimTail = new();

        private static readonly object StreamSync = new();

        private static WarpPlan? _currentPlan;

        private static bool _stopping;

        private static volatile bool _verbose;

        private static int _generation;

        private static string _engine = WarpEngines.Usque;

        private static readonly Dictionary<WarpEndpoint, EndpointPorts> EndpointRelays = new();

        private static volatile bool _dpiBypass;

        private static string _dpiPreset = DpiBypass.Balanced;

        private static void WarpDetail(string message)
        {
            if (_verbose) SimpleLogger.Log(message);
        }

        private sealed class AetherRuntime
        {
            public WarpEndpoint Endpoint = null!;

            public Process Process = null!;

            public int Generation;

            public readonly ConcurrentQueue<string> Tail = new();

            public string AetherPath = "";

            public volatile bool Ready;

            public StreamWriter? Log;
        }

        private sealed class EndpointPorts
        {
            public WarpEndpoint Endpoint = null!;

            public TunnelObfuscator? Udp;

            public void Dispose()
            {
                if (Endpoint != null) Endpoint.ObfuscationPort = 0;
                if (Udp != null)
                {
                    try { Udp.Dispose(); } catch { }
                    Udp = null;
                }
            }
        }

        public static WarpPlan? CurrentPlan
        {
            get { lock (Sync) return _currentPlan; }
        }

        public static bool Active => CurrentPlan?.Active == true;

        public static WarpEndpoint? ForProbe(string? adapterName, string? adapterIp)
        {
            var plan = CurrentPlan;
            if (plan == null || !plan.Active) return null;
            var endpoint = plan.ForAdapter(adapterName, adapterIp)
                ?? plan.Default
                ?? plan.Endpoints.FirstOrDefault();
            return endpoint != null && endpoint.SocksPort > 0 ? endpoint : null;
        }

        public static async Task<WarpPlan> StartAsync(AppConfig? config, CancellationToken ct = default)
        {
            _verbose = config?.DebugMode == true;
            _dpiBypass = config?.EnableDpiBypass == true;
            _dpiPreset = DpiBypass.Preset(config);
            config = await ApplyIpv6PreflightAsync(config, ct).ConfigureAwait(false);
            var plan = WarpPlanBuilder.Build(config);
            _engine = plan.Engine;
            foreach (var endpoint in plan.Endpoints)
                endpoint.AetherOpener = WarpObfuscation.OpenerFor(plan.Protocol, plan.Engine, _dpiBypass, _dpiPreset);
            if (!plan.Active)
            {
                StopAll();
                return plan;
            }

            if (plan.FallbackReason == "family")
                SimpleLogger.Log("[WARP] IPv6 was asked for, but the picked adapter has no IPv6 address; both stacks are scanned over its IPv4 address instead.");

            StopAll();
            string aether = EngineBinary();
            if (!File.Exists(aether))
                throw new WarpStartException(EngineMissingMessage()) { Retryable = false };

            string xray = AppPath(@"Data\Xray\xray.exe");
            WarpPorts.Assign(plan);
            foreach (var endpoint in plan.Endpoints)
            {
                endpoint.InstanceDir = AppPath(Path.Combine(InstanceRoot(), endpoint.InstanceKey));
            }

            DescribePlan(plan);

            WarpStartException? last = null;
            for (int attempt = 0; attempt <= StartRetries; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    foreach (var endpoint in plan.Endpoints) endpoint.Started = false;
                    ClearVerifications();
                    lock (Sync) RestartGaveUp.Clear();
                    int generation;
                    lock (Sync)
                    {
                        _stopping = false;
                        generation = ++_generation;
                    }

                    if (_dpiBypass) AttachRelays(plan, attempt);

                    if (!WarpEngines.UsesUsque(_engine) && plan.Endpoints.Any(endpoint => !endpoint.IsDefault))
                        StartShim(plan, xray);

                    var endpoints = plan.StartNow.Count > 0 ? plan.StartNow : plan.Endpoints;
                    var required = new List<Task>();
                    foreach (var endpoint in endpoints)
                    {
                        ct.ThrowIfCancellationRequested();
                        bool mandatory = plan.Default == null || ReferenceEquals(endpoint, plan.Default);
                        var start = StartOneAsync(endpoint, plan.Protocol, aether, generation, mandatory, ct);
                        if (mandatory) required.Add(start);
                        else _ = start;
                    }
                    await Task.WhenAll(required).ConfigureAwait(false);

                    lock (Sync) _currentPlan = plan;
                    TunnelResolver.WarpDoh = ResolveThroughWarp;
                    TunnelResolver.Clear();
                    SimpleLogger.Log($"[WARP] connected ({Describe(plan)}): {EndpointStates(plan)}.");
                    return plan;
                }
                catch (OperationCanceledException)
                {
                    StopAll();
                    throw;
                }
                catch (WarpStartException ex)
                {
                    last = ex;
                    StopAll();
                    if (!ex.Retryable || attempt >= StartRetries) break;
                    SimpleLogger.Log($"[WARP] attempt {attempt + 1}/{StartRetries + 1} failed; restarting {WarpEngines.Label(_engine)} (retry {attempt + 1}/{StartRetries})...");
                    try { await Task.Delay(TimeSpan.FromSeconds(attempt + 1), ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                }
                catch (Exception ex)
                {
                    last = new WarpStartException(
                        "Cloudflare WARP could not start. Check your connection or turn WARP off and try again.", ex);
                    StopAll();
                    if (attempt >= StartRetries) break;
                    SimpleLogger.Log($"[WARP] attempt {attempt + 1}/{StartRetries + 1} failed; restarting {WarpEngines.Label(_engine)} (retry {attempt + 1}/{StartRetries})...");
                    try { await Task.Delay(TimeSpan.FromSeconds(attempt + 1), ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                }
            }

            throw last ?? new WarpStartException(
                "Cloudflare WARP could not start. Check your connection or turn WARP off and try again.");
        }

        public static async Task EnsureEndpointAsync(WarpEndpoint endpoint, CancellationToken ct = default)
        {
            if (endpoint == null) return;
            WarpPlan plan;
            string aether;
            int generation;
            lock (Sync)
            {
                plan = _currentPlan!;
                if (plan == null || !plan.Active)
                    throw new WarpStartException("Cloudflare WARP is not running.");
                if (endpoint.Started) return;
                _engine = plan.Engine;
                aether = EngineBinary();
                generation = _generation;
            }
            var pending = PendingVerification(endpoint.Tag);
            if (pending != null)
            {
                try { await pending.ConfigureAwait(false); } catch { }
                if (endpoint.Started) return;
            }
            if (!File.Exists(aether))
                throw new WarpStartException(EngineMissingMessage()) { Retryable = false };
            if (string.IsNullOrWhiteSpace(endpoint.InstanceDir))
                endpoint.InstanceDir = AppPath(Path.Combine(InstanceRoot(), endpoint.InstanceKey));
            try
            {
                if (_dpiBypass)
                    EnsureRelays(endpoint, plan.Protocol, plan.Engine, endpoint.Family, 0);
                await StartEndpointAsync(endpoint, plan.Protocol, aether, generation, ct).ConfigureAwait(false);
            }
            catch
            {
                MarkEndpointDead(endpoint.Tag);
                KillEndpoint(endpoint);
                endpoint.Started = false;
                throw;
            }
        }

        private static void KillEndpoint(WarpEndpoint endpoint)
        {
            var doomed = new List<AetherRuntime>();
            lock (Sync)
            {
                for (int i = Runtimes.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(Runtimes[i].Endpoint, endpoint)) continue;
                    doomed.Add(Runtimes[i]);
                    Runtimes.RemoveAt(i);
                }
                foreach (var runtime in doomed) Stopped.Add(runtime);
            }
            foreach (var runtime in doomed) Kill(runtime.Process, runtime.Tail);
            DetachRelays(endpoint);
        }

        public static void StopAll()
        {
            List<AetherRuntime> runtimes;
            List<EndpointPorts> relays;
            Process? shim;
            lock (Sync)
            {
                _stopping = true;
                _generation++;
                _currentPlan = null;
                Verifications.Clear();
                Stopped.Clear();
                Restarting.Clear();
                RestartGaveUp.Clear();
                WarpLogCounters.Clear();
                runtimes = Runtimes.ToList();
                Runtimes.Clear();
                relays = EndpointRelays.Values.ToList();
                EndpointRelays.Clear();
                shim = _shimProcess;
                _shimProcess = null;
            }

            foreach (var runtime in runtimes)
                Kill(runtime.Process, runtime.Tail);
            foreach (var ports in relays)
                ports.Dispose();

            Kill(shim, null);
            TunnelResolver.WarpDoh = null;
            TunnelResolver.Clear();
            lock (Sync) _stopping = false;
        }

        private static void AttachRelays(WarpPlan plan, int attempt)
        {
            foreach (var endpoint in plan.Endpoints)
            {
                endpoint.DpiPreset = _dpiPreset;
                endpoint.AetherOpener = WarpObfuscation.OpenerFor(plan.Protocol, plan.Engine, true, _dpiPreset);
                endpoint.FragmentTls = WarpObfuscation.UsesFragment(plan.Protocol, plan.Engine);
                EnsureRelays(endpoint, plan.Protocol, plan.Engine, endpoint.Family, attempt);
            }
        }

        private static AdapterBinding BindingOf(WarpEndpoint endpoint)
        {
            if (endpoint.AdapterIp.Length == 0) return AdapterBinding.Empty;
            return new AdapterBinding
            {
                Name = endpoint.AdapterName,
                Ipv4 = endpoint.AdapterIp4,
                Ipv6 = endpoint.AdapterIp6
            };
        }

        private static void EnsureRelays(WarpEndpoint endpoint, string protocol, string engine, string family, int attempt)
        {
            TunnelKind? udpKind = WarpObfuscation.UdpKind(protocol, engine);
            if (udpKind == null) return;
            var target = WarpObfuscation.Target(protocol, engine, family, attempt);
            if (target == null) return;
            lock (Sync)
            {
                if (EndpointRelays.ContainsKey(endpoint)) return;
            }
            AdapterBinding binding = BindingOf(endpoint);
            TunnelObfuscator? udpRelay = null;
            string error = "";
            try
            {
                udpRelay = TunnelObfuscator.TryStart(udpKind.Value, target.Value.Host, target.Value.Port, binding,
                    DpiBypass.IsStrongPreset(_dpiPreset), out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            if (udpRelay == null)
            {
                SimpleLogger.Log($"[Obfuscation] WARP {endpoint.Tag} keeps a direct dial: {error}");
                return;
            }
            var ports = new EndpointPorts { Endpoint = endpoint, Udp = udpRelay };
            bool added = false;
            lock (Sync)
            {
                if (!_stopping && !EndpointRelays.ContainsKey(endpoint))
                {
                    EndpointRelays[endpoint] = ports;
                    endpoint.ObfuscationPort = udpRelay.Port;
                    added = true;
                }
            }
            if (!added)
            {
                ports.Dispose();
                return;
            }
            SimpleLogger.Log($"[Obfuscation] WARP {endpoint.Tag} {target.Value.Host}:{target.Value.Port} → relay 127.0.0.1:{udpRelay.Port} via {udpRelay.Bound}");
        }

        private static void DetachRelays(WarpEndpoint endpoint)
        {
            EndpointPorts? ports;
            lock (Sync) EndpointRelays.Remove(endpoint, out ports);
            ports?.Dispose();
        }

        private static IReadOnlyList<string> ResolveThroughWarp(string host, string source)
        {
            var plan = CurrentPlan;
            if (plan == null || !plan.Active) return Array.Empty<string>();
            var endpoint = plan.ForAdapter("", source);
            if (endpoint == null && string.IsNullOrWhiteSpace(source))
                endpoint = plan.Default;
            endpoint ??= plan.Default ?? plan.Endpoints.FirstOrDefault();
            return endpoint == null
                ? Array.Empty<string>()
                : BootstrapDns.ResolveViaProxy(host, endpoint.ProxyUrl);
        }

        private static void StartShim(WarpPlan plan, string xray)
        {
            if (!File.Exists(xray))
                throw new WarpStartException("The WARP adapter shim is missing.") { Retryable = false };

            string path = AppPath(@"Data\aether\runtime\shim.json");
            WarpShim.Write(WarpShim.BuildConfig(plan), path);
            WarpDetail($"[WARP] shim config {path}{ShimSources(plan)}");
            var psi = new ProcessStartInfo
            {
                FileName = xray,
                WorkingDirectory = Path.GetDirectoryName(path) ?? AppPath(@"Data\aether\runtime"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("run");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(path);

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => OnShimLine(e.Data);
            process.ErrorDataReceived += (_, e) => OnShimLine(e.Data);
            process.Start();
            try { JobManager.AddProcess(process); } catch (Exception ex) { SimpleLogger.Log(ex); }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            lock (Sync) _shimProcess = process;

            foreach (var endpoint in plan.Endpoints)
            {
                if (endpoint.ShimPort <= 0) continue;
                if (!WaitPort(endpoint.ShimPort, 15000))
                    throw new WarpStartException("The WARP adapter shim did not start.");
            }
        }

        private static async Task StartOneAsync(
            WarpEndpoint endpoint, string protocol, string aether, int generation, bool mandatory, CancellationToken ct)
        {
            try
            {
                if (mandatory)
                {
                    await StartEndpointAsync(endpoint, protocol, aether, generation, ct).ConfigureAwait(false);
                    return;
                }
                await StartEndpointProcessAsync(endpoint, protocol, aether, generation, ct).ConfigureAwait(false);
                _ = TrackVerification(endpoint, VerifyInBackgroundAsync(endpoint, generation, ct));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (!mandatory)
            {
                SimpleLogger.Log($"[WARP] {endpoint.Tag} could not start: {ex.Message}");
                MarkEndpointDead(endpoint.Tag);
                KillEndpoint(endpoint);
                endpoint.Started = false;
            }
        }

        private static async Task StartEndpointAsync(
            WarpEndpoint endpoint, string protocol, string aether, int generation, CancellationToken ct)
        {
            await StartEndpointProcessAsync(endpoint, protocol, aether, generation, ct).ConfigureAwait(false);
            await VerifyEndpointAsync(endpoint, generation, ct).ConfigureAwait(false);
        }

        private static async Task StartEndpointProcessAsync(
            WarpEndpoint endpoint, string protocol, string aether, int generation, CancellationToken ct)
        {
            Directory.CreateDirectory(endpoint.InstanceDir);
            if (!HasLiveRuntime(endpoint))
                StartAetherProcess(endpoint, protocol, aether, generation);
            await WaitReadyAsync(endpoint, ct).ConfigureAwait(false);
        }

        private static async Task VerifyEndpointAsync(WarpEndpoint endpoint, int generation, CancellationToken ct)
        {
            await ProbeAsync(endpoint, ct).ConfigureAwait(false);
            lock (Sync)
            {
                if (generation != _generation) return;
                endpoint.Started = true;
            }
        }

        private static async Task VerifyInBackgroundAsync(WarpEndpoint endpoint, int generation, CancellationToken ct)
        {
            try
            {
                await VerifyEndpointAsync(endpoint, generation, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[WARP] {endpoint.Tag} could not be verified: {ex.Message}");
                MarkEndpointDead(endpoint.Tag);
                KillEndpoint(endpoint);
                endpoint.Started = false;
            }
        }

        private static Task TrackVerification(WarpEndpoint endpoint, Task verification)
        {
            lock (Sync) Verifications[endpoint.Tag] = verification;
            _ = verification.ContinueWith(
                _ =>
                {
                    lock (Sync)
                    {
                        if (Verifications.TryGetValue(endpoint.Tag, out var current)
                            && ReferenceEquals(current, verification))
                        {
                            Verifications.Remove(endpoint.Tag);
                        }
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return verification;
        }

        private static Task? PendingVerification(string tag)
        {
            lock (Sync) return Verifications.TryGetValue(tag, out var verification) ? verification : null;
        }

        private static void ClearVerifications()
        {
            lock (Sync) Verifications.Clear();
        }

        private static AetherRuntime StartAetherProcess(
            WarpEndpoint endpoint, string protocol, string aether, int generation)
        {
            var psi = new ProcessStartInfo
            {
                FileName = aether,
                WorkingDirectory = endpoint.InstanceDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string arg in WarpCommand.Build(endpoint, protocol, _engine))
                psi.ArgumentList.Add(arg);
            if (!WarpEngines.UsesUsque(_engine)) psi.Environment["AETHER_MASQUE_MTU"] = MasqueMtu.ToString();
            WarpDetail($"[WARP] {endpoint.Tag} {WarpEngines.Label(_engine)} argv: {string.Join(' ', psi.ArgumentList)} (run in {endpoint.InstanceDir})");

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var runtime = new AetherRuntime
            {
                Endpoint = endpoint,
                Process = process,
                Generation = generation,
                AetherPath = aether,
                Log = _verbose ? OpenWarpLog(endpoint.Tag) : null
            };
            process.OutputDataReceived += (_, e) => OnAetherLine(runtime, e.Data);
            process.ErrorDataReceived += (_, e) => OnAetherLine(runtime, e.Data);
            process.Start();
            try { JobManager.AddProcess(process); } catch (Exception ex) { SimpleLogger.Log(ex); }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.Exited += (_, _) => OnAetherExit(runtime);
            lock (Sync) Runtimes.Add(runtime);
            return runtime;
        }

        internal static async Task RunConfirmedProbesAsync(
            Func<int, CancellationToken, Task> probePass,
            Func<CancellationToken, Task> waitBetween,
            CancellationToken ct)
        {
            for (int pass = 1; pass <= ProbePasses; pass++)
            {
                ct.ThrowIfCancellationRequested();
                await probePass(pass, ct).ConfigureAwait(false);
                if (pass < ProbePasses) await waitBetween(ct).ConfigureAwait(false);
            }
        }

        private static Task ProbeAsync(WarpEndpoint endpoint, CancellationToken ct)
            => RunConfirmedProbesAsync(
                (pass, token) => ProbeOnceAsync(endpoint, pass, token),
                token => Task.Delay(ProbeGapMs, token),
                ct);

        private static async Task ProbeOnceAsync(WarpEndpoint endpoint, int pass, CancellationToken ct)
        {
            Exception? last = null;
            for (int attempt = 1; attempt <= ProbeAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var handler = new SocketsHttpHandler
                    {
                        Proxy = new WebProxy(endpoint.ProxyUrl),
                        UseProxy = true,
                        ConnectTimeout = TimeSpan.FromSeconds(6)
                    };
                    using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
                    string trace = await client.GetStringAsync(TraceUrl, ct).ConfigureAwait(false);
                    if (trace.IndexOf("warp=on", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        SimpleLogger.Log($"[WARP] {endpoint.Tag}: probe {pass}/{ProbePasses} warp=on{TraceField(trace, "ip=")}{TraceField(trace, "colo=")}");
                        return;
                    }
                    last = new Exception("the trace did not report warp=on");
                    WarpDetail($"[WARP] {endpoint.Tag}: probe {pass}/{ProbePasses} attempt {attempt}/{ProbeAttempts} answered without warp=on{TraceField(trace, "ip=")}");
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    WarpDetail($"[WARP] {endpoint.Tag}: probe {pass}/{ProbePasses} attempt {attempt}/{ProbeAttempts} failed: {ex.Message}");
                    last = ex;
                }
                if (attempt < ProbeAttempts)
                {
                    try { await Task.Delay(1500, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                }
            }
            SimpleLogger.Log($"[WARP] {endpoint.Tag}: probe {pass}/{ProbePasses} failed after {ProbeAttempts} attempts: {last?.Message}");
            throw new WarpStartException(
                "Cloudflare WARP could not connect. Check your connection or turn WARP off and try again.",
                last ?? new Exception("warp probe failed"))
            {
                Detail = (last?.Message ?? "") + TailText(endpoint.Tag)
            };
        }

        private static bool WaitPort(int port, int timeoutMs)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                using var client = new TcpClient();
                try
                {
                    var task = client.ConnectAsync(IPAddress.Loopback, port);
                    if (task.Wait(250) && client.Connected) return true;
                }
                catch { }
                Thread.Sleep(150);
            }
            return false;
        }

        internal static Func<string, CancellationToken, Task<bool>> Ipv6Probe { get; set; } = Ipv6ReachableAsync;

        private static readonly string[] Ipv6ProbeTargets = { "2606:4700:4700::1111", "2001:4860:4860::8888" };

        internal static async Task<AppConfig?> ApplyIpv6PreflightAsync(AppConfig? config, CancellationToken ct)
        {
            if (config == null || !config.EnableWarp) return config;
            if (!string.Equals(WarpProtocols.ResolveFamily(config), "v6", StringComparison.Ordinal)) return config;

            bool bound = config.EnableAdapterBinding && !string.IsNullOrWhiteSpace(config.SelectedAdapterIp);
            AdapterBinding binding = bound ? AdapterBindings.ResolveSelected(config) : AdapterBinding.Empty;
            if (bound && binding.Ipv6.Length == 0) return config;

            string source = binding.Ipv6;
            if (await Ipv6Probe(source, ct).ConfigureAwait(false)) return config;

            var downgraded = config.Clone();
            downgraded.WarpFamily = WarpProtocols.DefaultFamily;
            downgraded.WarpFamilyChosen = false;
            SimpleLogger.Log($"[WARP] IPv6 was selected but{(source.Length == 0 ? " the default route" : " " + source)} cannot reach IPv6; using both stacks for this connection.");
            MainWindow.Instance?.ShowToast(AppStrings.ToastWarpIpv6Unreachable, ToastKind.Info);
            return downgraded;
        }

        private static async Task<bool> Ipv6ReachableAsync(string source, CancellationToken ct)
        {
            IPAddress? bind = null;
            if (source.Length > 0 && !IPAddress.TryParse(source, out bind)) return false;
            if (bind != null && bind.AddressFamily != AddressFamily.InterNetworkV6) bind = null;
            foreach (string target in Ipv6ProbeTargets)
            {
                if (!IPAddress.TryParse(target, out var address)) continue;
                try
                {
                    using var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    if (bind != null) socket.Bind(new IPEndPoint(bind, 0));
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(3000);
                    await socket.ConnectAsync(new IPEndPoint(address, 443), timeout.Token).ConfigureAwait(false);
                    SimpleLogger.Log($"[WARP] IPv6 preflight: reached {target}{(bind == null ? "" : " from " + bind)}.");
                    return true;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    WarpDetail($"[WARP] IPv6 preflight: {target} failed ({ex.Message}).");
                }
            }
            return false;
        }

        internal static bool IsTunnelReadyLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            return line.Contains("tunnel validated", StringComparison.OrdinalIgnoreCase)
                || line.Contains("socks5 server listening", StringComparison.OrdinalIgnoreCase);
        }

        internal static int ReadyCeiling(string? family)
            => string.Equals(family, "v4", StringComparison.OrdinalIgnoreCase) ? ReadyTimeoutMs : 150000;

        private static AetherRuntime? RuntimeFor(WarpEndpoint endpoint)
        {
            lock (Sync) return Runtimes.FirstOrDefault(runtime => ReferenceEquals(runtime.Endpoint, endpoint));
        }

        private static async Task WaitReadyAsync(WarpEndpoint endpoint, CancellationToken ct)
        {
            int ceiling = ReadyCeiling(endpoint.Family);
            var watch = Stopwatch.StartNew();
            var deadline = DateTime.UtcNow.AddMilliseconds(ceiling);
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (!HasLiveRuntime(endpoint))
                {
                    SimpleLogger.Log($"[WARP] {endpoint.Tag}: {WarpEngines.Label(_engine)} exited before the tunnel came up{TailText(endpoint.Tag)}");
                    throw new WarpStartException("Cloudflare WARP could not start. Check your connection or turn WARP off and try again.")
                    {
                        Detail = TailText(endpoint.Tag)
                    };
                }
                var runtime = RuntimeFor(endpoint);
                if (runtime != null && runtime.Ready && WaitPort(endpoint.SocksPort, 300))
                {
                    SimpleLogger.Log($"[WARP] {endpoint.Tag}: tunnel validated after {watch.Elapsed.TotalSeconds:0.0}s ({WarpEngines.Label(_engine)} log)");
                    return;
                }
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
            SimpleLogger.Log($"[WARP] {endpoint.Tag}: no validated tunnel within {ceiling / 1000}s{ShimText()}{TailText(endpoint.Tag)}");
            throw new WarpStartException("Cloudflare WARP did not start in time.") { Detail = ShimText() + TailText(endpoint.Tag) };
        }

        private static void OnAetherLine(AetherRuntime runtime, string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string text = line.Trim();
            while (runtime.Tail.Count >= 40) runtime.Tail.TryDequeue(out _);
            runtime.Tail.Enqueue(text);
            WriteWarpLog(runtime, text);
            if (IsTunnelReadyLine(text)) runtime.Ready = true;
        }

        private static void OnAetherExit(AetherRuntime runtime)
        {
            CloseWarpLog(runtime);
            bool skip;
            lock (Sync)
            {
                bool intentional = _stopping || runtime.Generation != _generation || Stopped.Remove(runtime);
                if (intentional)
                {
                    skip = true;
                }
                else
                {
                    Runtimes.Remove(runtime);
                    skip = RestartGaveUp.Contains(runtime.Endpoint.Tag)
                        || !Restarting.Add(runtime.Endpoint.Tag);
                }
            }
            if (skip) return;
            WarpLog(runtime.Endpoint.Tag, "lost", $"connection lost{ExitText(runtime)}; reconnecting.");
            _ = Task.Run(() => RestartAsync(runtime));
        }

        private static async Task RestartAsync(AetherRuntime old)
        {
            string tag = old.Endpoint.Tag;
            var watch = Stopwatch.StartNew();
            try
            {
                string protocol;
                int generation;
                lock (Sync)
                {
                    if (_stopping || _currentPlan == null) return;
                    protocol = _currentPlan.Protocol;
                    generation = _generation;
                }

                for (int attempt = 1; attempt <= RestartAttempts; attempt++)
                {
                    try { await Task.Delay(attempt == 1 ? 1000 : 3000).ConfigureAwait(false); }
                    catch { return; }
                    lock (Sync)
                    {
                        if (_stopping || generation != _generation || _currentPlan == null) return;
                    }
                    try
                    {
                        Directory.CreateDirectory(old.Endpoint.InstanceDir);
                        if (!HasLiveRuntime(old.Endpoint))
                            StartAetherProcess(old.Endpoint, protocol, old.AetherPath, generation);
                        await WaitReadyAsync(old.Endpoint, CancellationToken.None).ConfigureAwait(false);
                        await ProbeAsync(old.Endpoint, CancellationToken.None).ConfigureAwait(false);
                        WarpLog(tag, "reconnected",
                            $"reconnected after {watch.Elapsed.TotalSeconds:0.0}s (attempt {attempt}).");
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (attempt < RestartAttempts)
                            WarpLog(tag, "retry", $"attempt {attempt}/{RestartAttempts} failed: {ex.Message}");
                    }
                }

                lock (Sync) RestartGaveUp.Add(tag);
                KillEndpoint(old.Endpoint);
                old.Endpoint.Started = false;
                WarpLog(tag, "gaveup",
                    $"gave up after {RestartAttempts} attempts - nodes on this endpoint are dropped.");
                UiEventBus.Instance.PublishToast(AppStrings.ToastWarpConnectionLost, false);
            }
            finally
            {
                lock (Sync) Restarting.Remove(tag);
            }
        }

        private static bool HasLiveRuntime(WarpEndpoint endpoint)
        {
            lock (Sync)
            {
                return Runtimes.Any(runtime => ReferenceEquals(runtime.Endpoint, endpoint) && !HasExited(runtime.Process));
            }
        }

        private static void MarkEndpointDead(string tag)
        {
            lock (Sync) RestartGaveUp.Add(tag);
        }

        private static bool HasExited(Process process)
        {
            try { return process.HasExited; } catch { return true; }
        }

        private static void Kill(Process? process, ConcurrentQueue<string>? tail)
        {
            if (process == null) return;
            try { if (!process.HasExited) process.Kill(true); } catch { }
            try { process.WaitForExit(2000); } catch { }
            try { process.Dispose(); } catch { }
        }

        private static string TailText(string tag)
        {
            List<string> lines;
            lock (Sync)
            {
                var runtime = Runtimes.FirstOrDefault(item =>
                    string.Equals(item.Endpoint.Tag, tag, StringComparison.OrdinalIgnoreCase));
                lines = runtime?.Tail.ToList() ?? new List<string>();
            }
            if (lines.Count == 0) return "";
            return " | " + string.Join(" | ", lines.Skip(Math.Max(0, lines.Count - 6)));
        }

        private static void WarpLog(string tag, string state, string detail)
        {
            bool summary;
            int repeats;
            int windowSeconds;
            bool shouldLog;
            lock (Sync)
            {
                shouldLog = LogDedupe.ShouldLogWindowed(
                    tag + "|" + state, WarpLogCounters, DateTime.UtcNow,
                    TimeSpan.FromSeconds(30), LogDedupe.SummaryEvery,
                    out summary, out repeats, out windowSeconds);
            }
            if (!shouldLog) return;
            SimpleLogger.Log(summary
                ? $"[WARP] {tag}: {detail} (repeated {repeats} times in the last {windowSeconds}s)"
                : $"[WARP] {tag}: {detail}");
        }

        private static string ExitText(AetherRuntime runtime)
        {
            string code = "";
            try
            {
                if (runtime.Process.HasExited) code = " (exit " + runtime.Process.ExitCode + ")";
            }
            catch { }
            string last = "";
            try
            {
                last = runtime.Tail.LastOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? "";
            }
            catch { }
            if (last.Length > 120) last = last[..120] + "…";
            return last.Length == 0 ? code : code + " - " + last;
        }

        private static string EndpointStates(WarpPlan plan)
        {
            var endpoints = plan.Endpoints.Count > 0 ? plan.Endpoints : plan.ConfigEndpoints;
            if (endpoints.Count == 0) return "no endpoint";
            return string.Join(", ",
                endpoints.Select(endpoint => endpoint.Tag + (endpoint.Started ? " ready" : " verifying")));
        }

        private static void DescribePlan(WarpPlan plan)
        {
            SimpleLogger.Log($"[WARP] plan engine={WarpEngines.Label(_engine)} protocol={plan.Protocol} family={plan.Family} sni={plan.Sni} fallback={(plan.FallbackReason.Length == 0 ? "none" : plan.FallbackReason)} endpoints={plan.Endpoints.Count}");
            foreach (var endpoint in plan.Endpoints)
            {
                string source = endpoint.AdapterIp.Length == 0
                    ? "default route"
                    : endpoint.AdapterIp + (endpoint.AdapterIp.Contains(':') ? " (IPv6)" : " (IPv4)");
                WarpDetail($"[WARP] plan {endpoint.Tag}: adapter={(endpoint.AdapterName.Length == 0 ? "default" : endpoint.AdapterName)} bind={source} family={endpoint.Family} v4={(endpoint.AdapterIp4.Length == 0 ? "-" : endpoint.AdapterIp4)} v6={(endpoint.AdapterIp6.Length == 0 ? "-" : endpoint.AdapterIp6)} socks={endpoint.SocksPort} shim={endpoint.ShimPort} upstream={(endpoint.UpstreamUrl.Length == 0 ? "none" : endpoint.UpstreamUrl)}");
                if (endpoint.Family == "v6" && endpoint.AdapterIp.Length > 0 && !endpoint.AdapterIp.Contains(':'))
                    SimpleLogger.Log($"[WARP] warning: {endpoint.Tag} asks for IPv6 but binds the IPv4 address {endpoint.AdapterIp}");
                if (endpoint.Family == "v4" && endpoint.AdapterIp.Contains(':'))
                    SimpleLogger.Log($"[WARP] warning: {endpoint.Tag} asks for IPv4 but binds the IPv6 address {endpoint.AdapterIp}");
                if (endpoint.AdapterIp.Length > 0 && endpoint.ShimPort == 0)
                    SimpleLogger.Log($"[WARP] warning: {endpoint.Tag} binds {endpoint.AdapterIp} but carries no shim");
            }
        }

        private static string ShimSources(WarpPlan plan)
        {
            var parts = plan.Endpoints
                .Where(endpoint => endpoint.ShimPort > 0 && !endpoint.IsDefault)
                .Select(endpoint => endpoint.Tag + "=" + endpoint.AdapterIp)
                .ToList();
            return parts.Count == 0 ? " (no bound endpoint)" : " sendThrough " + string.Join(", ", parts);
        }

        private static void OnShimLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string text = line.Trim();
            while (ShimTail.Count >= 20) ShimTail.TryDequeue(out _);
            ShimTail.Enqueue(text);
        }

        private static string ShimText()
        {
            List<string> lines;
            lock (Sync) lines = ShimTail.ToList();
            if (lines.Count == 0) return "";
            return " | shim: " + string.Join(" | ", lines.Skip(Math.Max(0, lines.Count - 4)));
        }

        private static StreamWriter? OpenWarpLog(string tag)
        {
            try
            {
                string dir = Path.Combine(AppContext.BaseDirectory, "Logs");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "warp-" + WarpPlan.Slug(tag) + ".log");
                var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
                return writer;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return null;
            }
        }

        private static void WriteWarpLog(AetherRuntime runtime, string text)
        {
            StreamWriter? writer = runtime.Log;
            if (writer == null) return;
            lock (StreamSync)
            {
                try { writer.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + text); } catch { }
            }
        }

        private static void CloseWarpLog(AetherRuntime runtime)
        {
            StreamWriter? writer = runtime.Log;
            runtime.Log = null;
            if (writer == null) return;
            lock (StreamSync)
            {
                try { writer.Dispose(); } catch { }
            }
        }

        private static string TraceField(string trace, string key)
        {
            foreach (string line in trace.Split('\n'))
            {
                string text = line.Trim();
                if (text.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return " " + text;
            }
            return "";
        }

        private static string Describe(WarpPlan plan)
        {
            var adapters = plan.Endpoints
                .Where(endpoint => !endpoint.IsDefault)
                .Select(endpoint => endpoint.AdapterName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            string route = adapters.Count == 0
                ? plan.Protocol
                : adapters.Count == 1
                    ? plan.Protocol + " via " + adapters[0]
                    : plan.Protocol + " via " + adapters.Count + " adapters";
            return plan.Family == "v4"
                ? route
                : route + " over " + (plan.Family == "v6" ? "IPv6" : "IPv4+IPv6");
        }
        private static string EngineBinary()
            => AppPath(WarpEngines.UsesUsque(_engine) ? @"Data\usque\usque-headless.exe" : @"Data\aether\aether.exe");

        private static string InstanceRoot()
            => Path.Combine("Data", WarpEngines.UsesUsque(_engine) ? "usque" : "aether", "instances");

        private static string EngineMissingMessage()
            => WarpEngines.UsesUsque(_engine)
                ? "The usque WARP engine is not installed correctly."
                : "Cloudflare WARP is not installed correctly.";

        private static string AppPath(string relPath)
        {
            var window = MainWindow.Instance;
            if (window != null) return window.GetAppPath(relPath);
            return Path.Combine(AppContext.BaseDirectory, relPath);
        }
    }
}
