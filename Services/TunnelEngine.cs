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
using System.Net;
using System.Net.Sockets;
using System.Threading;
using CrimsonX.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public sealed class TunnelTarget
    {
        public string Key { get; set; } = "";

        public string Id { get; set; } = "";

        public TunnelParseResult Parsed { get; set; }

        public string Tag { get; set; } = "";

        public int Port { get; set; }

        public string AdapterName { get; set; } = "";

        public string AdapterIp { get; set; } = "";

        public string ServerOverride { get; set; } = "";

        public string Budget { get; set; } = "";

        public WarpEndpoint? WarpEndpoint { get; set; }
    }

    public enum TunnelTestState
    {
        NotATunnel,

        Ready,

        Failed
    }

    public sealed class TunnelTestPrep
    {
        public TunnelTestState State { get; set; } = TunnelTestState.NotATunnel;

        public string OutboundJson { get; set; } = "";

        public IDisposable Lease { get; set; }
    }

    public static class TunnelEngine
    {
        public const string GroupCustom = "custom";

        public const string GroupRules = "rules";

        private const int MaxAttempts = 2;
        private const int ReadinessTimeoutMs = 4500;

        private sealed class GroupState
        {
            public string Name = "";
            public bool Awg;
            public Process Process;
            public string Dir = "";
            public string Signature = "";
            public readonly Dictionary<string, TunnelTarget> Active = new Dictionary<string, TunnelTarget>(StringComparer.Ordinal);
            public List<TunnelObfuscator> Relays = new List<TunnelObfuscator>();
            public List<TunnelTcpRelay> TcpRelays = new List<TunnelTcpRelay>();
            public List<TunnelTarget> Planned = new List<TunnelTarget>();
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, GroupState> Groups = new Dictionary<string, GroupState>(StringComparer.OrdinalIgnoreCase);

        private static int _probeSweepDone;

        private static GroupState State(string group) => State(group, false);

        private static GroupState State(string group, bool awg)
        {
            string name = (string.IsNullOrWhiteSpace(group) ? GroupCustom : group.Trim()) + (awg ? "-awg" : "");
            if (!Groups.TryGetValue(name, out var state))
            {
                state = new GroupState { Name = name, Awg = awg };
                Groups[name] = state;
            }
            return state;
        }

        public static bool IsRunning(string group)
        {
            lock (Sync)
            {
                if (IsRunningLocked(State(group)) || IsRunningLocked(State(group, true))) return true;
            }
            return IpsecTunnelEngine.IsRunning(group);
        }

        internal static bool IsAlive(string group, bool awg)
        {
            lock (Sync)
            {
                return IsRunningLocked(State(group, awg));
            }
        }

        internal static List<TunnelTarget> PlannedTargets(string group)
        {
            var found = new List<TunnelTarget>();
            lock (Sync)
            {
                CollectActive(State(group), found);
                CollectActive(State(group, true), found);
                CollectPlanned(State(group), found);
                CollectPlanned(State(group, true), found);
            }
            foreach (var target in IpsecTunnelEngine.PlannedTargets(group))
            {
                if (target != null && !found.Contains(target)) found.Add(target);
            }
            return found;
        }

        private static void CollectPlanned(GroupState state, List<TunnelTarget> into)
        {
            foreach (var target in state.Planned)
            {
                if (target == null || target.Port <= 0) continue;
                if (!into.Contains(target)) into.Add(target);
            }
        }

        private static void ClearPlanned(GroupState state)
        {
            if (state != null) state.Planned = new List<TunnelTarget>();
        }

        private static int _rebuilding;

        internal static bool IsRebuilding
            => Volatile.Read(ref _rebuilding) > 0 || IpsecTunnelEngine.IsRebuilding;

        private static void BeginRebuild() => Interlocked.Increment(ref _rebuilding);

        private static void EndRebuild() => Interlocked.Decrement(ref _rebuilding);

        public static int? PortFor(string group, string key)
        {
            lock (Sync)
            {
                int? stock = PortIn(State(group), key) ?? PortIn(State(group, true), key);
                if (stock != null) return stock;
            }
            return IpsecTunnelEngine.PortFor(group, key);
        }

        private static int? PortIn(GroupState state, string key)
        {
            if (state.Process == null) return null;
            if (state.Active.TryGetValue(key ?? "", out var target)) return target.Port;
            foreach (var live in state.Active.Values)
            {
                if (string.Equals(live.Key, key ?? "", StringComparison.Ordinal)) return live.Port;
            }
            return null;
        }

        public static int? PortForId(string group, string id)
        {
            lock (Sync)
            {
                int? stock = PortInId(State(group), id) ?? PortInId(State(group, true), id);
                if (stock != null) return stock;
            }
            return IpsecTunnelEngine.PortForId(group, id);
        }

        private static int? PortInId(GroupState state, string id)
        {
            if (state.Process == null) return null;
            return state.Active.TryGetValue(id ?? "", out var target) ? target.Port : null;
        }

        public static string TagFor(string group, string key)
        {
            lock (Sync)
            {
                string tag = TagIn(State(group), key) ?? TagIn(State(group, true), key);
                if (tag != null) return tag;
            }
            return IpsecTunnelEngine.TagFor(group, key) ?? "";
        }

        private static string TagIn(GroupState state, string key)
        {
            if (state.Active.TryGetValue(key ?? "", out var target)) return target.Tag;
            foreach (var live in state.Active.Values)
            {
                if (string.Equals(live.Key, key ?? "", StringComparison.Ordinal)) return live.Tag;
            }
            return null;
        }

        internal static string IdOf(TunnelTarget target)
            => target == null ? "" : (string.IsNullOrWhiteSpace(target.Id) ? (target.Key ?? "") : target.Id);

        public static bool GroupServes(string group, string key, string adapterName, string adapterIp)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            lock (Sync)
            {
                if (ServesIn(State(group), key, adapterName, adapterIp)
                    || ServesIn(State(group, true), key, adapterName, adapterIp)) return true;
            }
            return IpsecTunnelEngine.GroupServes(group, key, adapterName, adapterIp);
        }

        private static bool ServesIn(GroupState state, string key, string adapterName, string adapterIp)
        {
            if (!IsRunningLocked(state)) return false;
            if (!state.Active.TryGetValue(key, out var target)) return false;
            if (state.Signature.Length == 0) return true;
            return string.Equals(
                AdapterSignature(target.AdapterName, target.AdapterIp),
                AdapterSignature(adapterName, adapterIp),
                StringComparison.OrdinalIgnoreCase);
        }

        public static List<TunnelTarget> ActiveTargets(string group)
        {
            var found = new List<TunnelTarget>();
            lock (Sync)
            {
                CollectActive(State(group), found);
                CollectActive(State(group, true), found);
            }
            foreach (var target in IpsecTunnelEngine.ActiveTargets(group))
            {
                if (target != null && !found.Contains(target)) found.Add(target);
            }
            return found;
        }

        private static void CollectActive(GroupState state, List<TunnelTarget> into)
        {
            if (!IsRunningLocked(state)) return;
            foreach (var target in state.Active.Values)
            {
                if (target == null || target.Port <= 0) continue;
                if (!into.Contains(target)) into.Add(target);
            }
        }

        public static string Describe(string group)
        {
            string ipsec = IpsecTunnelEngine.Describe(group);
            lock (Sync)
            {
                var stock = State(group);
                var awg = State(group, true);
                var parts = new List<string>();
                if (IsRunningLocked(stock)) parts.Add(DescribeOne(stock));
                if (IsRunningLocked(awg)) parts.Add(DescribeOne(awg));
                if (ipsec.Length > 0) parts.Add(ipsec);
                return parts.Count == 0 ? "none" : string.Join("; ", parts);
            }
        }

        private static string DescribeOne(GroupState state)
        {
            var ports = state.Active.Values
                .OrderBy(t => t.Tag, StringComparer.Ordinal)
                .Select(t => t.Port);
            return $"{state.Active.Count} endpoint(s) pid={state.Process?.Id} ports=[{string.Join(",", ports)}]";
        }

        // ── Public API ──────────────────────────────────────────────────────────────────────

        public static bool EnsureStarted(AppConfig cfg, IList<TunnelParseResult> tunnels, string adapterName, string adapterIp, out string error)
            => EnsureStarted(cfg, GroupCustom, tunnels, adapterName, adapterIp, out error);

        public static bool EnsureStarted(AppConfig cfg, string group, IList<TunnelParseResult> tunnels, string adapterName, string adapterIp, out string error)
        {
            var targets = new List<TunnelTarget>();
            int index = 0;
            foreach (var tunnel in tunnels ?? new List<TunnelParseResult>())
            {
                if (tunnel == null || !tunnel.Success || tunnel.Endpoint == null) continue;
                string key = TunnelConfigParser.KeyOf(tunnel.Raw, adapterName);
                if (key.Length == 0) key = tunnel.Raw;
                if (targets.Any(t => t.Key == key)) continue;
                targets.Add(new TunnelTarget { Key = key, Parsed = tunnel, Tag = "tunnel-" + index++ });
            }
            return EnsureTargetsStarted(cfg, group, targets, adapterName, adapterIp, out error);
        }

        public static bool EnsureTargetsStarted(AppConfig cfg, string group, List<TunnelTarget> targets, string adapterName, string adapterIp, out string error)
            => EnsureTargetsStarted(cfg, group, targets, adapterName, adapterIp, CancellationToken.None, out error);

        public static bool EnsureTargetsStarted(AppConfig cfg, string group, List<TunnelTarget> targets, string adapterName, string adapterIp,
            CancellationToken token, out string error)
        {
            BeginRebuild();
            try
            {
                return EnsureTargetsStartedCore(cfg, group, targets, adapterName, adapterIp, token, out error);
            }
            finally
            {
                EndRebuild();
            }
        }

        private static bool EnsureTargetsStartedCore(AppConfig cfg, string group, List<TunnelTarget> targets, string adapterName, string adapterIp,
            CancellationToken token, out string error)
        {
            error = "";
            if (targets == null || targets.Count == 0)
            {
                error = "No usable OpenVPN / WireGuard config.";
                return false;
            }
            string sbDir = cfg?.SbDir ?? "";
            if (sbDir.Length == 0)
            {
                error = "The sing-box directory is not available.";
                return false;
            }
            for (int i = 0; i < targets.Count; i++)
            {
                targets[i].Tag = "tunnel-" + i;
                if (string.IsNullOrWhiteSpace(targets[i].AdapterName)) targets[i].AdapterName = adapterName ?? "";
                if (string.IsNullOrWhiteSpace(targets[i].AdapterIp)) targets[i].AdapterIp = adapterIp ?? "";
            }
            var ipsec = targets.Where(t => t.Parsed != null && t.Parsed.RequiresIpsec).ToList();
            var stock = targets.Where(t => t.Parsed == null || (!t.Parsed.RequiresAwg && !t.Parsed.RequiresIpsec)).ToList();
            var awg = targets.Where(t => t.Parsed != null && t.Parsed.RequiresAwg).ToList();
            bool started = false;
            string stockError = "";
            string awgError = "";
            string ipsecError = "";
            if (stock.Count > 0) started |= EnsureEngineStarted(cfg, sbDir, group, false, stock, out stockError);
            else StopStock(group);
            if (awg.Count > 0) started |= EnsureEngineStarted(cfg, sbDir, group, true, awg, out awgError);
            else StopAwg(group);
            if (ipsec.Count > 0) started |= IpsecTunnelEngine.EnsureStarted(cfg, sbDir, group, ipsec, token, out ipsecError);
            else IpsecTunnelEngine.Stop(group);
            error = stockError.Length > 0 ? stockError : awgError.Length > 0 ? awgError : ipsecError;
            return started;
        }

        private static bool EnsureEngineStarted(AppConfig cfg, string sbDir, string group, bool awg, List<TunnelTarget> targets, out string error)
        {
            error = "";
            lock (Sync)
            {
                var state = State(group, awg);
                string signature = TargetsSignature(targets);
                if (IsRunningLocked(state) && signature == state.Signature && SameTargets(state, targets))
                {
                    foreach (var target in targets)
                    {
                        if (state.Active.TryGetValue(IdOf(target), out var live)) target.Port = live.Port;
                    }
                    return true;
                }
                foreach (var target in targets)
                {
                    if (state.Active.TryGetValue(IdOf(target), out var previous)) target.Port = previous.Port;
                }
                StopLocked(state);
                state.Planned = new List<TunnelTarget>(targets);
                string dir = Path.Combine(sbDir, "tunnel", GroupDir(group) + (awg ? "-awg" : ""));
                state.Dir = dir;
                if (TryStartBatch(cfg, sbDir, state, targets, out error))
                {
                    state.Signature = signature;
                    LogStarted(state, group, targets);
                    return true;
                }
                if (targets.Count > 1)
                {
                    SimpleLogger.Log($"[Tunnel] ({group}) batch start failed ({error}); verifying each config on its own.");
                    var survivors = new List<TunnelTarget>();
                    foreach (var target in targets)
                    {
                        if (CanStartAlone(cfg, sbDir, target)) survivors.Add(target);
                        else SimpleLogger.Log($"[Tunnel] '{target.Parsed?.Label}' could not be started and was skipped.");
                    }
                    if (survivors.Count > 0 && TryStartBatch(cfg, sbDir, state, survivors, out error))
                    {
                        state.Signature = signature;
                        LogStarted(state, group, survivors);
                        return true;
                    }
                }
                StopLocked(state);
                error = error.Length > 0 ? error : "The tunnel engine could not be started.";
                return false;
            }
        }

        public static void Stop()
        {
            BeginRebuild();
            try
            {
                IpsecTunnelEngine.StopAll();
                lock (Sync)
                {
                    foreach (var name in Groups.Keys.ToList()) StopLocked(State(name));
                    foreach (var name in Groups.Keys.ToList()) ClearPlanned(State(name));
                }
            }
            finally
            {
                EndRebuild();
            }
        }

        public static void Stop(string group)
        {
            BeginRebuild();
            try
            {
                IpsecTunnelEngine.Stop(group);
                lock (Sync)
                {
                    StopLocked(State(group));
                    StopLocked(State(group, true));
                    ClearPlanned(State(group));
                    ClearPlanned(State(group, true));
                }
            }
            finally
            {
                EndRebuild();
            }
        }

        internal static void StopStock(string group) => StopEngine(group, false);

        internal static void StopAwg(string group) => StopEngine(group, true);

        private static void StopEngine(string group, bool awg)
        {
            BeginRebuild();
            try
            {
                lock (Sync)
                {
                    var state = State(group, awg);
                    if (!IsRunningLocked(state)) return;
                    StopLocked(state);
                    ClearPlanned(state);
                    SimpleLogger.Log($"[Tunnel] ({group}) stopped the unused {(awg ? "amnezia" : "stock")} engine.");
                }
            }
            finally
            {
                EndRebuild();
            }
        }

        public static JObject BuildXraySocksOutbound(int port)
        {
            return new JObject
            {
                ["outbounds"] = new JArray
                {
                    new JObject
                    {
                        ["tag"] = "tunnel-socks",
                        ["protocol"] = "socks",
                        ["settings"] = new JObject
                        {
                            ["servers"] = new JArray
                            {
                                new JObject { ["address"] = "127.0.0.1", ["port"] = port }
                            }
                        },
                        ["streamSettings"] = new JObject { ["network"] = "tcp" },
                        ["mux"] = new JObject { ["enabled"] = false }
                    }
                }
            };
        }

        public static JObject BuildSingboxSocksOutbound(int port)
        {
            return new JObject
            {
                ["type"] = "socks",
                ["server"] = "127.0.0.1",
                ["server_port"] = port
            };
        }

        public static bool StartTransient(AppConfig cfg, TunnelParseResult tunnel, string adapterName, string adapterIp, out int port, out IDisposable lease)
            => StartTransientCore(cfg, cfg?.SbDir ?? "", tunnel, adapterName, adapterIp, out port, out lease, out _);

        public static bool StartTransient(string sbDir, TunnelParseResult tunnel, string adapterName, string adapterIp, out int port, out IDisposable lease)
            => StartTransientCore(null, sbDir, tunnel, adapterName, adapterIp, out port, out lease, out _);

        public static bool StartTransient(string sbDir, TunnelParseResult tunnel, string adapterName, string adapterIp,
            out int port, out IDisposable lease, out string error)
            => StartTransientCore(null, sbDir, tunnel, adapterName, adapterIp, out port, out lease, out error);

        private static bool StartTransientCore(AppConfig cfg, string sbDir, TunnelParseResult tunnel, string adapterName, string adapterIp,
            out int port, out IDisposable lease, out string error)
        {
            port = 0;
            lease = null;
            error = "";
            if (tunnel != null && tunnel.Success && tunnel.RequiresIpsec)
                return IpsecTunnelEngine.StartTransient(sbDir, tunnel, adapterName, adapterIp, out port, out lease, out error);
            if (tunnel == null || !tunnel.Success || tunnel.Endpoint == null)
            {
                error = tunnel?.Error is { Length: > 0 } tunnelParseError ? tunnelParseError : "this is not an OpenVPN / WireGuard config";
                return false;
            }
            if (string.IsNullOrWhiteSpace(sbDir))
            {
                error = "sing-box's folder is not set";
                return false;
            }
            SweepStaleProbeDirs(sbDir);
            var target = new TunnelTarget
            {
                Key = TunnelConfigParser.Normalize(tunnel.Raw),
                Parsed = tunnel,
                Tag = "tunnel-0",
                Port = TryAllocatePort(),
                AdapterName = adapterName ?? "",
                AdapterIp = adapterIp ?? ""
            };
            if (target.Port <= 0)
            {
                error = "no free loopback port was available for the tunnel";
                return false;
            }
            string dir = Path.Combine(sbDir, "tunnel_probe_" + Guid.NewGuid().ToString("N"));
            var probeState = new GroupState { Name = "transient", Awg = tunnel.RequiresAwg, Dir = dir };
            var outcome = StartEngine(cfg, sbDir, probeState, new List<TunnelTarget> { target }, out var relays, out var tcpRelays);
            if (outcome.Process == null)
            {
                DisposeRelays(relays);
                DisposeTcpRelays(tcpRelays);
                error = outcome.Error.Length > 0 ? outcome.Error : "the tunnel engine could not be started";
                SimpleLogger.Log($"[Tunnel] Test engine failed: {error}");
                return false;
            }
            if (!Settled(new List<TunnelTarget> { target }, outcome.Process))
            {
                DisposeRelays(relays);
                DisposeTcpRelays(tcpRelays);
                error = "the tunnel instance exited right after start (see the sing-box log lines above)";
                SimpleLogger.Log("[Tunnel] Test engine exited right after startup.");
                KillProcess(outcome.Process);
                TryDeleteDirectory(dir);
                return false;
            }
            SimpleLogger.Log($"[Tunnel] Test engine for '{tunnel.Label}' listening on 127.0.0.1:{target.Port} (pid={outcome.Process.Id}).");
            port = target.Port;
            lease = new TransientTunnelLease(outcome.Process, dir, relays, tcpRelays);
            return true;
        }

        public static async System.Threading.Tasks.Task<TunnelTestPrep> PrepareTestAsync(string raw, AppConfig cfg, string adapterName, string adapterIp)
        {
            var prep = new TunnelTestPrep { State = TunnelTestState.NotATunnel };
            if (string.IsNullOrWhiteSpace(raw)) return prep;
            if (!TunnelConfigParser.TryParse(raw, out var tunnel)) return prep;
            if (tunnel == null || !tunnel.Success)
            {
                SimpleLogger.Log($"[Tunnel] The custom config cannot be tested: {tunnel?.Error}");
                prep.State = TunnelTestState.Failed;
                return prep;
            }
            if (!await TunnelCredentialResolver.ApplyAsync(tunnel))
            {
                prep.State = TunnelTestState.Failed;
                return prep;
            }
            if (!StartTransient(cfg, tunnel, adapterName, adapterIp, out int port, out var lease))
            {
                prep.State = TunnelTestState.Failed;
                return prep;
            }
            prep.State = TunnelTestState.Ready;
            prep.OutboundJson = BuildXraySocksOutbound(port).ToString(Formatting.None);
            prep.Lease = lease;
            return prep;
        }

        private sealed class TransientTunnelLease : IDisposable
        {
            private readonly Process _process;
            private readonly string _dir;
            private readonly List<TunnelObfuscator> _relays;
            private readonly List<TunnelTcpRelay> _tcpRelays;

            public TransientTunnelLease(Process process, string dir, List<TunnelObfuscator> relays = null, List<TunnelTcpRelay> tcpRelays = null)
            {
                _process = process;
                _dir = dir;
                _relays = relays ?? new List<TunnelObfuscator>();
                _tcpRelays = tcpRelays ?? new List<TunnelTcpRelay>();
            }

            public void Dispose()
            {
                try { if (!_process.HasExited) _process.Kill(); } catch { }
                try { _process.Dispose(); } catch { }
                DisposeRelays(_relays);
                DisposeTcpRelays(_tcpRelays);
                try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
            }
        }

        // ── Engine lifecycle ────────────────────────────────────────────────────────────────

        private sealed class EngineStart
        {
            public Process Process;
            public string Error = "";
            public bool Retryable;
            public bool Exited;
        }

        private static bool TryStartBatch(AppConfig cfg, string sbDir, GroupState state, List<TunnelTarget> targets, out string error)
        {
            error = "";
            if (targets.Count == 0)
            {
                error = "Nothing to start.";
                return false;
            }
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                foreach (var target in targets)
                {
                    if (target.Port <= 0) target.Port = TryAllocatePort();
                }
                if (targets.Any(t => t.Port <= 0))
                {
                    error = "No free loopback port is available for the tunnel.";
                    continue;
                }
                var outcome = StartEngine(cfg, sbDir, state, targets, out var relays, out var tcpRelays);
                if (outcome.Process != null)
                {
                    if (Settled(targets, outcome.Process))
                    {
                        state.Process = outcome.Process;
                        state.Active.Clear();
                        foreach (var target in targets) state.Active[IdOf(target)] = target;
                        AttachRelays(state, relays);
                        AttachTcpRelays(state, tcpRelays);
                        return true;
                    }
                    error = "The tunnel engine exited right after startup (see the [sing-box.exe] log lines).";
                    KillProcess(outcome.Process);
                    DisposeRelays(relays);
                    DisposeTcpRelays(tcpRelays);
                    SimpleLogger.Log("[Tunnel] Engine exited right after startup; retrying once.");
                    if (attempt >= 2) return false;
                    foreach (var target in targets) target.Port = 0;
                    continue;
                }
                DisposeRelays(relays);
                DisposeTcpRelays(tcpRelays);
                error = outcome.Error;
                if (!outcome.Retryable)
                {
                    SimpleLogger.Log($"[Tunnel] Engine start aborted: {outcome.Error}");
                    return false;
                }
                if (outcome.Exited && attempt >= 2)
                {
                    SimpleLogger.Log("[Tunnel] sing-box exited during startup; not retrying.");
                    return false;
                }
                SimpleLogger.Log($"[Tunnel] Engine start attempt {attempt}/{MaxAttempts} failed: {outcome.Error}");
            }
            return false;
        }

        internal static string EngineExe(AppConfig? cfg, bool awg, string sbDir)
        {
            if (!awg)
            {
                string stock = MainWindow.Instance?.GetAppPath(@"Data\sing_box\sing-box.exe") ?? "";
                if (stock.Length > 0) return stock;
                return Path.Combine(sbDir ?? "", "sing-box.exe");
            }
            string engine = MainWindow.Instance?.GetAppPath(AwgConfig.EnginePath) ?? "";
            if (engine.Length > 0) return engine;
            string baseDir = cfg?.BaseDir ?? "";
            return baseDir.Length > 0 ? Path.Combine(baseDir, AwgConfig.EnginePath) : AwgConfig.EnginePath;
        }

        private static bool Settled(List<TunnelTarget> targets, Process process)
        {
            int deadline = Environment.TickCount + 800 + targets.Count * 600;
            while (Environment.TickCount < deadline)
            {
                if (HasExited(process)) return false;
                bool ready = true;
                foreach (var target in targets)
                {
                    if (!IsPortOpen(target.Port)) { ready = false; break; }
                }
                if (ready) return true;
                Thread.Sleep(100);
            }
            return false;
        }

        private static bool CanStartAlone(AppConfig cfg, string sbDir, TunnelTarget target)
        {
            var probe = new TunnelTarget
            {
                Key = target.Key,
                Parsed = target.Parsed,
                Tag = "tunnel-0",
                Port = TryAllocatePort(),
                AdapterName = target.AdapterName,
                AdapterIp = target.AdapterIp
            };
            if (probe.Port <= 0) return false;
            string dir = Path.Combine(sbDir, "tunnel_probe_" + Guid.NewGuid().ToString("N"));
            var probeState = new GroupState { Name = "probe", Awg = target.Parsed?.RequiresAwg == true, Dir = dir };
            var outcome = StartEngine(cfg, sbDir, probeState, new List<TunnelTarget> { probe }, out var relays, out var tcpRelays);
            bool ok = outcome.Process != null;
            if (!ok) SimpleLogger.Log($"[Tunnel] '{target.Parsed?.Label}' was rejected: {outcome.Error}");
            KillProcess(outcome.Process);
            DisposeRelays(relays);
            DisposeTcpRelays(tcpRelays);
            TryDeleteDirectory(dir);
            return ok;
        }

        private static EngineStart StartEngine(AppConfig? cfg, string sbDir, GroupState state, List<TunnelTarget> targets,
            out List<TunnelObfuscator> relays, out List<TunnelTcpRelay> tcpRelays)
        {
            relays = new List<TunnelObfuscator>();
            tcpRelays = new List<TunnelTcpRelay>();
            var outcome = new EngineStart();
            string dir = state.Dir;
            try
            {
                Directory.CreateDirectory(dir);
                string configPath = Path.Combine(dir, "config.json");
                File.WriteAllText(configPath, BuildConfig(cfg, targets, relays, null, tcpRelays).ToString(Formatting.Indented));
                string exe = EngineExe(cfg, state.Awg, sbDir);
                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                {
                    outcome.Error = state.Awg
                        ? "The AmneziaWG engine (amnezia-box.exe) was not found in Data\\awg."
                        : "sing-box.exe was not found.";
                    return outcome;
                }
                if (!SingboxConfigValidator.Check(sbDir, configPath, exe))
                {
                    outcome.Error = "The generated tunnel config was rejected by sing-box check.";
                    return outcome;
                }
                var process = ProcessService.StartProcessDirect(exe, "run -c config.json", dir);
                if (process == null)
                {
                    outcome.Error = "sing-box could not be started.";
                    outcome.Retryable = true;
                    return outcome;
                }
                if (HasExited(process))
                {
                    outcome.Error = "sing-box exited right after start (see the [sing-box.exe] log lines).";
                    outcome.Retryable = true;
                    outcome.Exited = true;
                    KillProcess(process);
                    return outcome;
                }
                foreach (var target in targets)
                {
                    if (WaitForPort(target.Port, process, ReadinessTimeoutMs)) continue;
                    bool exited = HasExited(process);
                    outcome.Error = exited
                        ? "sing-box exited before the socks inbound was ready (see the [sing-box.exe] log lines)."
                        : $"The tunnel did not start listening on 127.0.0.1:{target.Port}.";
                    outcome.Retryable = true;
                    outcome.Exited = exited;
                    KillProcess(process);
                    return outcome;
                }
                outcome.Process = process;
                return outcome;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                outcome.Error = ex.Message;
                outcome.Retryable = true;
                return outcome;
            }
        }

        // ── Config generation ───────────────────────────────────────────────────────────────

        internal static JObject BuildConfig(AppConfig? cfg, List<TunnelTarget> targets, List<TunnelObfuscator> relays,
            WarpPlan? warp = null, List<TunnelTcpRelay> tcpRelays = null)
        {
            tcpRelays ??= new List<TunnelTcpRelay>();
            warp ??= WarpService.CurrentPlan;
            var inbounds = new JArray();
            var endpoints = new JArray();
            var routeRules = new JArray();
            var dnsServers = new JArray();
            var dnsRules = new JArray();
            var outbounds = new JArray { new JObject { ["type"] = "direct", ["tag"] = "direct" } };
            var warpTags = new HashSet<string>(StringComparer.Ordinal);
            bool usesIpv6 = false;
            foreach (var target in targets)
            {
                if (AdapterBindings.TunnelUsesIpv6(target.Parsed)) { usesIpv6 = true; break; }
            }
            foreach (var target in targets)
            {
                string inboundTag = target.Tag + "-in";
                inbounds.Add(new JObject
                {
                    ["type"] = "socks",
                    ["tag"] = inboundTag,
                    ["listen"] = "127.0.0.1",
                    ["listen_port"] = target.Port
                });
                var endpoint = (JObject)target.Parsed.Endpoint.DeepClone();
                TunnelHostRepair.Apply(endpoint, TunnelResolver.SourceOf(target));
                TunnelConfigParser.WithTag(endpoint, target.Tag, target.AdapterName, target.AdapterIp);
                TunnelObfuscator.Apply(cfg, target, endpoint, relays, out string obfuscationError);
                if (obfuscationError.Length > 0)
                    SimpleLogger.Log($"[Obfuscation] '{target.Parsed?.Label}' keeps a direct dial: {obfuscationError}");
                TunnelTcpRelay.Apply(cfg, target, endpoint, tcpRelays, out string desyncError);
                if (desyncError.Length > 0)
                    SimpleLogger.Log($"[DPI] '{target.Parsed?.Label}' keeps a direct dial: {desyncError}");
                var warpEndpoint = WarpForTunnel(target, warp);
                if (warpEndpoint != null)
                {
                    endpoint.Remove("bind_interface");
                    endpoint.Remove("inet4_bind_address");
                    endpoint.Remove("inet6_bind_address");
                    if ((endpoint["detour"]?.ToString() ?? "").Length == 0)
                        endpoint["detour"] = warpEndpoint.Tag;
                    if (warpTags.Add(warpEndpoint.Tag))
                    {
                        var warpOutbound = BuildSingboxSocksOutbound(warpEndpoint.SocksPort);
                        warpOutbound["tag"] = warpEndpoint.Tag;
                        outbounds.Add(warpOutbound);
                    }
                }
                endpoints.Add(endpoint);
                routeRules.Add(new JObject
                {
                    ["inbound"] = new JArray(inboundTag),
                    ["action"] = "route",
                    ["outbound"] = target.Tag
                });
                var tunnelDns = new JObject
                {
                    ["type"] = "udp",
                    ["tag"] = "dns-" + target.Tag,
                    ["server"] = "1.1.1.1",
                    ["detour"] = target.Tag
                };
                var configuredDns = target.Parsed?.DnsServers;
                if (configuredDns != null && configuredDns.Count > 0)
                {
                    tunnelDns["server"] = configuredDns[0].Host;
                    if (configuredDns[0].Port > 0 && configuredDns[0].Port != 53) tunnelDns["server_port"] = configuredDns[0].Port;
                    if (configuredDns.Count > 1)
                        SimpleLogger.Log($"[Tunnel] '{target.Parsed?.Label}' lists {configuredDns.Count} DNS servers; the first ({configuredDns[0].Host}) is used.");
                }
                dnsServers.Add(tunnelDns);
                dnsRules.Add(new JObject
                {
                    ["inbound"] = new JArray(inboundTag),
                    ["action"] = "route",
                    ["server"] = "dns-" + target.Tag
                });
            }
            dnsServers.Add(new JObject
            {
                ["type"] = "udp",
                ["tag"] = "dns-fallback",
                ["server"] = "8.8.8.8"
            });
            return new JObject
            {
                ["log"] = new JObject { ["level"] = "fatal", ["timestamp"] = false },
                ["dns"] = new JObject
                {
                    ["servers"] = dnsServers,
                    ["rules"] = dnsRules,
                    ["final"] = "dns-fallback",
                    ["strategy"] = usesIpv6 ? "prefer_ipv4" : "ipv4_only"
                },
                ["inbounds"] = inbounds,
                ["endpoints"] = endpoints,
                ["outbounds"] = outbounds,
                ["route"] = new JObject
                {
                    ["rules"] = routeRules,
                    ["final"] = "direct",
                    ["default_domain_resolver"] = new JObject { ["server"] = "dns-fallback" }
                }
            };
        }

        // ── Helpers ─────────────────────────────────────────────────────────────────────────

        private static WarpEndpoint? WarpForTunnel(TunnelTarget target, WarpPlan? warp = null)
        {
            if (target.WarpEndpoint != null) return target.WarpEndpoint;
            warp ??= WarpService.CurrentPlan;
            if (warp == null || !warp.Active) return null;
            return warp.ForAdapter(target.AdapterName, target.AdapterIp)
                ?? warp.Default
                ?? warp.Endpoints.FirstOrDefault();
        }

        private static string GroupDir(string group)
            => string.Equals(group?.Trim(), GroupRules, StringComparison.OrdinalIgnoreCase) ? GroupRules : GroupCustom;

        private static bool IsRunningLocked(GroupState state)
        {
            if (state.Process == null) return false;
            try
            {
                if (state.Process.HasExited)
                {
                    state.Process.Dispose();
                    state.Process = null;
                    state.Active.Clear();
                    return false;
                }
                return true;
            }
            catch
            {
                state.Process = null;
                state.Active.Clear();
                return false;
            }
        }

        private static void StopLocked(GroupState state)
        {
            var process = state.Process;
            string dir = state.Dir;
            state.Process = null;
            state.Dir = "";
            state.Signature = "";
            state.Active.Clear();
            DisposeRelays(state.Relays);
            DisposeTcpRelays(state.TcpRelays);
            KillProcess(process);
            if (dir.Length > 0)
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
                catch (Exception ex) { SimpleLogger.Log($"[Tunnel] could not remove {dir}: {ex.Message}"); }
            }
        }

        private static void DisposeRelays(List<TunnelObfuscator> relays)
        {
            if (relays == null) return;
            foreach (var relay in relays)
            {
                try { relay.Dispose(); } catch { }
            }
            relays.Clear();
        }

        private static void AttachRelays(GroupState state, List<TunnelObfuscator> relays)
        {
            DisposeRelays(state.Relays);
            state.Relays = relays ?? new List<TunnelObfuscator>();
        }

        private static void DisposeTcpRelays(List<TunnelTcpRelay> relays)
        {
            if (relays == null) return;
            foreach (var relay in relays)
            {
                try { relay.Dispose(); } catch { }
            }
            relays.Clear();
        }

        private static void AttachTcpRelays(GroupState state, List<TunnelTcpRelay> relays)
        {
            DisposeTcpRelays(state.TcpRelays);
            state.TcpRelays = relays ?? new List<TunnelTcpRelay>();
        }

        private static bool SameTargets(GroupState state, List<TunnelTarget> desired)
        {
            if (state.Active.Count != desired.Count) return false;
            foreach (var target in desired)
            {
                if (!state.Active.ContainsKey(IdOf(target))) return false;
            }
            return true;
        }

        private static string AdapterSignature(string adapterName, string adapterIp)
        {
            string name = string.IsNullOrWhiteSpace(adapterName) ? "Default" : adapterName.Trim();
            return name + "|" + (adapterIp ?? "").Trim();
        }

        private static string TargetsSignature(List<TunnelTarget> targets)
        {
            var parts = new List<string>();
            foreach (var target in targets)
            {
                string signature = AdapterSignature(target.AdapterName, target.AdapterIp);
                if (!parts.Contains(signature, StringComparer.OrdinalIgnoreCase)) parts.Add(signature);
            }
            parts.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join(";", parts);
        }

        private static void LogStarted(GroupState state, string group, List<TunnelTarget> targets)
        {
            foreach (var target in targets)
            {
                string kind = state.Awg ? "amneziawg" : target.Parsed?.KindText;
                SimpleLogger.Log($"[Tunnel:{group}] {kind} {target.Parsed?.ServerText()} → socks 127.0.0.1:{target.Port} " +
                                 $"(tag={target.Tag}, pid={state.Process?.Id})");
            }
        }

        private static int TryAllocatePort()
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                TcpListener listener = null;
                try
                {
                    listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    if (port > 0 && port < 65535) return port;
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log(ex);
                }
                finally
                {
                    try { listener?.Stop(); } catch { }
                }
            }
            return 0;
        }

        private static bool WaitForPort(int port, Process process, int timeoutMs)
        {
            int deadline = Environment.TickCount + timeoutMs;
            while (Environment.TickCount < deadline)
            {
                if (process != null && HasExited(process)) return false;
                if (IsPortOpen(port)) return true;
                Thread.Sleep(60);
            }
            return false;
        }

        private static bool IsPortOpen(int port)
        {
            TcpClient client = null;
            try
            {
                client = new TcpClient();
                var connect = client.BeginConnect(IPAddress.Loopback, port, null, null);
                if (connect.AsyncWaitHandle.WaitOne(200))
                {
                    client.EndConnect(connect);
                    return true;
                }
            }
            catch { }
            finally
            {
                try { client?.Close(); } catch { }
            }
            return false;
        }

        private static bool HasExited(Process process)
        {
            if (process == null) return true;
            try { if (process.HasExited) return true; }
            catch { return true; }
            try
            {
                using var live = Process.GetProcessById(process.Id);
                return live.HasExited;
            }
            catch (ArgumentException) { return true; }
            catch { return false; }
        }

        private static void KillProcess(Process process)
        {
            if (process == null) return;
            try { if (!process.HasExited) process.Kill(); } catch { }
            try { process.Dispose(); } catch { }
        }

        private static void TryDeleteDirectory(string dir)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    Directory.Delete(dir, true);
                    return;
                }
                catch
                {
                    if (attempt == 2) return;
                    Thread.Sleep(100);
                }
            }
        }

        private static void SweepStaleProbeDirs(string sbDir)
        {
            if (Interlocked.Exchange(ref _probeSweepDone, 1) != 0) return;
            try
            {
                if (!Directory.Exists(sbDir)) return;
                var cutoff = DateTime.UtcNow.AddMinutes(-30);
                foreach (var dir in Directory.GetDirectories(sbDir, "tunnel_probe_*"))
                {
                    try { if (Directory.GetLastWriteTimeUtc(dir) < cutoff) Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }
        }
    }
}
