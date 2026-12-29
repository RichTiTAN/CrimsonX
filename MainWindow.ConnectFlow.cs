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
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using CrimsonX.Services;

namespace CrimsonX
{
    public partial class MainWindow
    {
        private CancellationTokenSource? _pipelineCts;
        private readonly object _pipelineCtsLock = new object();
        private ConcurrentQueue<string> _untestedConfigs = new ConcurrentQueue<string>();
        private ConcurrentQueue<string> _validateConfigs = new ConcurrentQueue<string>();
        private List<string> _reservePool = new List<string>();
        private HashSet<string> _customOutboundJsons = new HashSet<string>();
        private const int WorkerSourceCount = 6;
        private int _backgroundSeedSourceIndex = 0;
        private List<string>? _fallbackConfigs;
        private static readonly HttpClient _workerClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        private bool IsConfigAllowed(ConfigTestResult r)
        {
            if (CrimsonX.Services.CountryFilter.IsBlocked(r.CountryCode))
            {
                CrimsonX.Services.SimpleLogger.LogOnce($"blocked-country-{r.CountryCode}",
                    $"[Filter] a config exiting in {r.CountryCode.ToUpperInvariant()} was skipped (RU and BY are blocked).");
                return false;
            }
            bool checkContinents = _cfg.EnableExcludedContinents && _cfg.ExcludedContinents != null && _cfg.ExcludedContinents.Count > 0;
            return !(checkContinents && _cfg.ExcludedContinents!.Contains(r.Continent));
        }

        private static string CustomSlotId(int slot, string key) => "slot" + slot + "|" + (key ?? "");

        private async Task<(List<string> Configs, List<WarpEndpoint?> Nodes)> VerifyWarpFinalistsAsync(
            List<string> topConfigs, List<string> pool, WarpPlan plan, CancellationToken ct)
        {
            if (topConfigs.Count == 0 || plan.ConfigEndpoints.Count == 0)
                return (topConfigs, new List<WarpEndpoint?>());

            var candidates = topConfigs
                .Concat(pool)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var chosen = new List<string>();
            var nodes = new List<WarpEndpoint?>();
            int endpointCount = Math.Min(topConfigs.Count, plan.ConfigEndpoints.Count);
            for (int i = 0; i < endpointCount; i++)
            {
                var endpoint = plan.ConfigEndpoints[i];
                try
                {
                    await CrimsonX.Services.WarpService.EnsureEndpointAsync(endpoint, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (CrimsonX.Services.WarpStartException ex)
                {
                    CrimsonX.Services.SimpleLogger.Log($"[WARP] finalist endpoint failed: {ex.Message}");
                    continue;
                }

                int probes = 0;
                foreach (string candidate in candidates)
                {
                    if (chosen.Contains(candidate)) continue;
                    if (++probes > 6) break;
                    var result = await CrimsonX.Services.ConfigTester.TestConfigAsync(
                        candidate, _cfg, ct, fetchGeo: false, verifyFlow: true, warp: endpoint);
                    if (result.Success && result.Flowed)
                    {
                        chosen.Add(candidate);
                        nodes.Add(endpoint);
                        break;
                    }
                }
            }

            if (chosen.Count == 0)
            {
                CrimsonX.Services.SimpleLogger.Log("[WARP] finalist verification failed; keeping the normal selection.");
                return (topConfigs, new List<WarpEndpoint?>());
            }

            foreach (string candidate in topConfigs)
            {
                if (chosen.Contains(candidate)) continue;
                chosen.Add(candidate);
                nodes.Add(null);
            }
            CrimsonX.Services.SimpleLogger.Log($"[WARP] finalists verified on {nodes.Count(node => node != null)} WARP endpoint(s).");
            return (chosen, nodes);
        }

    // ── Dynamic Connect Pipeline ──

        private async Task RunDynamicPipelineAsyncCore()
        {
            lock (_pipelineCtsLock)
            {
                _pipelineCts?.Cancel();
                _pipelineCts?.Dispose();
                _pipelineCts = new CancellationTokenSource();
            }
            var ct = _pipelineCts.Token;
            await Task.Yield();
            using (CrimsonX.Services.UiBusy.Scope("connect pipeline start"))
            {
                _seenLogs.Clear();
                CrimsonX.Services.TunProfile.ResetInterfaceName();
                _lastEngineChangeUtc = DateTime.UtcNow;
                _state.IsEngineRunning = true;
                _state.AbortBoot = false;
                _state.IsConnected = false;
                _backgroundSeedSourceIndex = 0;
            }
            try { await CrimsonX.Services.ConnectionProfileService.RefreshRandomForConnectAsync(_cfg, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
            CrimsonX.Services.SimpleLogger.Log(
                $"[Connect] exit node: source={_cfg.ExitNodeSource}, enabled={_cfg.EnableV2rayChain}, auto={_cfg.ExitNodeAuto}, country={_cfg.ExitNodeCountry}, proton={_cfg.ProtonCountry}, chain={(_cfg.V2rayChainJson ?? "").Length} chars, custom={(_cfg.ExitNodeCustomJson ?? "").Length} chars");
            CrimsonX.Services.SimpleLogger.Log($"[Connect] Starting connection sequence in {_cfg.LastXrayMode}...");
            Dispatcher.UIThread.Post(() =>
            {
                using var _busy = CrimsonX.Services.UiBusy.Scope("connect ui start");
                if (txtConnectBtn != null)
                {
                    txtConnectBtn.Text = CrimsonX.Localization.AppStrings.StatusConnecting;
                    txtConnectBtn.Foreground = BrWhite;
                }
                ResetConnectProgressBaseline();
                SetConnectButtonProgress(ConnectProgress.Starting);
            });
            if (_cfg.EnableLoadBalanceAdapters
                || (_cfg.EnableAdapterBinding && !string.IsNullOrWhiteSpace(_cfg.SelectedAdapterIp)))
            {
                var adapterChecks = await Task.Run(() =>
                {
                    bool warn = false;
                    int ignored = 0;
                    bool missing = false;
                    if (_cfg.EnableLoadBalanceAdapters)
                    {
                        var storedAdapters = XrayConfigWriter.AdapterIps(_cfg.LoadBalanceAdapters);
                        var availableAdapters = XrayConfigWriter.AvailableAdapterIps(_cfg.LoadBalanceAdapters);
                        if (storedAdapters.Count > 0 && availableAdapters.Count == 0) warn = true;
                        else if (storedAdapters.Count > availableAdapters.Count)
                            ignored = storedAdapters.Count - availableAdapters.Count;
                    }
                    if (_cfg.EnableAdapterBinding
                        && !string.IsNullOrWhiteSpace(_cfg.SelectedAdapterIp)
                        && !XrayConfigWriter.IsAdapterAvailable(_cfg.SelectedAdapterIp))
                    {
                        missing = true;
                    }
                    return (warn, ignored, missing);
                }, ct);
                if (adapterChecks.warn)
                {
                    Dispatcher.UIThread.Post(() => ShowToast(
                        CrimsonX.Localization.AppStrings.ToastLoadBalanceAdaptersMissing, ToastKind.Error));
                }
                else if (adapterChecks.ignored > 0)
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Adapter] Ignoring {adapterChecks.ignored} load-balance adapter(s) that are no longer available.");
                }
                if (adapterChecks.missing)
                {
                    Dispatcher.UIThread.Post(() => ShowToast(
                        CrimsonX.Localization.AppStrings.ToastAdapterNoLongerAvail, ToastKind.Error));
                }
            }
            await UpdateLanIpAsync();
            await CrimsonX.Services.SystemDnsService.ApplyAsync(_cfg);
            Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.Preparing));
            WarpPlan? warp = null;
            if (_cfg.EnableWarp)
            {
                try
                {
                    warp = await Task.Run(() => CrimsonX.Services.WarpService.StartAsync(_cfg, ct), ct);
                    if (warp.Active && warp.FallbackReason.Length > 0)
                    {
                        CrimsonX.Services.SimpleLogger.Log(
                            $"[WARP] {warp.FallbackReason} adapter is unavailable; using the default route.");
                    }
                }
                catch (CrimsonX.Services.WarpStartException ex)
                {
                    CrimsonX.Services.SimpleLogger.Log($"[WARP] failed: {ex.Message}");
                    Dispatcher.UIThread.Post(() =>
                    {
                        ShowToast(CrimsonX.Localization.AppStrings.ToastWarpStartFailed, ToastKind.Error);
                        SetConnectButtonProgress(-1);
                    });
                    _state.IsEngineRunning = false;
                    return;
                }
            }
            ProxyService.SetSystemProxy(false);
            await Task.Run(() => TryDeleteFile(GetAppPath(@"Data\Xray\access.log")), ct);
            bool customConfigApplied = false;
            int customAutoSlot = 0;
            List<string> customTopConfigs = new List<string>();
            var customWarpNodes = new List<WarpEndpoint?>();
            var customTunnels = new List<(int Slot, CrimsonX.Services.TunnelParseResult Tunnel)>();
            _customOutboundJsons.Clear();
            if (_cfg.EnableCustomConfigs)
            {
                if (CrimsonX.Services.CustomConfigSelection.AutoActive(_cfg))
                {
                    customAutoSlot = CrimsonX.Services.CustomConfigSelection.AutoSlot(_cfg);
                }
                else if (CrimsonX.Services.CustomConfigSelection.AutoOrphan(_cfg))
                {
                    CrimsonX.Services.SimpleLogger.Log("[Connect] AUTO custom config has no config paired with it; connecting normally.");
                    Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.CustomAutoNeedsConfig, ToastKind.Error));
                }
                string profileMiddleDoc = "";
                CrimsonX.Services.TunnelParseResult? profileMiddleTunnel = null;
                bool protonChain = CrimsonX.Services.ConnectionProfileService.IsProtonEntryChain(_cfg);
                void ApplyCustomSlot(int slot, string? raw)
                {
                    if (!CrimsonX.Services.CustomConfigSelection.IsSlotActive(_cfg, slot)) return;
                    if (string.IsNullOrWhiteSpace(raw)) return;
                    var (_, slotAdapterIp) = CrimsonX.Services.XrayConfigWriter.CustomConfigAdapter(_cfg, slot);
                    if (CrimsonX.Services.TunnelConfigParser.TryParse(raw, out var tunnel))
                    {
                        if (tunnel == null || !tunnel.Success)
                        {
                            string reason = tunnel?.Error is { Length: > 0 } e ? e : "unsupported tunnel config";
                            CrimsonX.Services.SimpleLogger.Log($"[Connect] Custom tunnel config rejected: {reason}");
                            Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Services.TunnelFailureText.Friendly(reason)));
                            return;
                        }
                        customTunnels.Add((slot, tunnel));
                        if (protonChain && slot == 1) profileMiddleTunnel = tunnel;
                        return;
                    }
                    if (CrimsonX.Services.ConfigConverter.TryXrayChain(raw, out var chainHops, out string chainLabel, out _) && chainHops.Count > 1)
                    {
                        string chainDoc = CrimsonX.Services.ConfigConverter.BuildXrayChain(chainHops);
                        chainDoc = CrimsonX.Services.XrayConfigWriter.ApplySendThrough(chainDoc, slotAdapterIp);
                        if (protonChain && slot == 1)
                        {
                            profileMiddleDoc = chainDoc;
                            return;
                        }
                        customTopConfigs.Add(chainDoc);
                        customWarpNodes.Add(warp?.ForSlot(slot));
                        _customOutboundJsons.Add(chainDoc);
                        CrimsonX.Services.SimpleLogger.Log($"[Connect] Custom config '{chainLabel}' is dialed by xray as a chain of {chainHops.Count} hops.");
                        return;
                    }
                    if (CrimsonX.Services.ConfigConverter.TryXrayOutbound(raw, out string xrayDoc, out string configLabel, out _))
                    {
                        xrayDoc = CrimsonX.Services.XrayConfigWriter.ApplySendThrough(xrayDoc, slotAdapterIp);
                        if (protonChain && slot == 1)
                        {
                            profileMiddleDoc = xrayDoc;
                            return;
                        }
                        customTopConfigs.Add(xrayDoc);
                        customWarpNodes.Add(warp?.ForSlot(slot));
                        _customOutboundJsons.Add(xrayDoc);
                        CrimsonX.Services.SimpleLogger.Log($"[Connect] Custom config '{configLabel}' is dialed by xray.");
                        return;
                    }
                    string preview = raw.Length <= 40 ? raw : raw.Substring(0, 40) + "…";
                    CrimsonX.Services.SimpleLogger.Log($"[Connect] Custom config could not be read: \"{preview.Replace("\r", " ").Replace("\n", " ")}\"");
                    Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastConfigUnreadable, ToastKind.Error));
                }
                await Task.Run(() =>
                {
                    if (customAutoSlot != 1) ApplyCustomSlot(1, _cfg.CustomConfig1);
                    if (customAutoSlot != 2) ApplyCustomSlot(2, _cfg.CustomConfig2);
                }, ct);
                if (customTunnels.Count > 0)
                {
                    Dispatcher.UIThread.Post(() => SetConnectButtonProgress(40));
                    var readyTunnels = new List<(int Slot, CrimsonX.Services.TunnelParseResult Tunnel, string AdapterName, string AdapterIp)>();
                    foreach (var (slot, tunnel) in customTunnels)
                    {
                        if (await CrimsonX.Services.TunnelCredentialResolver.ApplyAsync(tunnel))
                        {
                            var (adapterName, adapterIp) = CrimsonX.Services.XrayConfigWriter.CustomConfigAdapter(_cfg, slot);
                            if (!CrimsonX.Services.XrayConfigWriter.UsesPerConfigAdapters(_cfg)
                                && adapterIp.Length == 0
                                && _cfg.EnableAdapterBinding
                                && !string.IsNullOrWhiteSpace(_cfg.SelectedAdapterIp))
                            {
                                adapterName = _cfg.SelectedAdapterName ?? "";
                                adapterIp   = (_cfg.SelectedAdapterIp ?? "").Trim();
                            }
                            readyTunnels.Add((slot, tunnel, adapterName, adapterIp));
                            continue;
                        }
                        CrimsonX.Services.SimpleLogger.Log($"[Connect] '{tunnel.Label}' skipped: no credentials were provided.");
                        Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastTunnelNeedsCredentials, ToastKind.Error));
                    }
                    if (readyTunnels.Count > 0)
                    {
                        var targets = new List<CrimsonX.Services.TunnelTarget>();
                        foreach (var item in readyTunnels)
                        {
                            string slotKey = CrimsonX.Services.TunnelConfigParser.KeyOf(item.Tunnel.Raw, item.AdapterName);
                            targets.Add(new CrimsonX.Services.TunnelTarget
                            {
                                Key = slotKey,
                                Id = CustomSlotId(item.Slot, slotKey),
                                Parsed = item.Tunnel,
                                Tag = "tunnel-" + targets.Count,
                                AdapterName = item.AdapterName,
                                AdapterIp = item.AdapterIp,
                                WarpEndpoint = warp?.ForSlot(item.Slot)
                            });
                        }
                        bool tunnelChained = protonChain && profileMiddleTunnel != null
                            && readyTunnels.Any(r => r.Slot == 1) && readyTunnels.Any(r => r.Slot == 2);
                        if (protonChain && profileMiddleTunnel != null && profileMiddleTunnel.RequiresIpsec)
                            CrimsonX.Services.SimpleLogger.Log("[Profiles] The IKEv2 middle node cannot be dialed through the Proton entry tunnel; it is dialed on its own.");
                        CrimsonX.Services.TunnelTarget? entryTarget = null;
                        CrimsonX.Services.TunnelTarget? middleTarget = null;
                        if (tunnelChained)
                        {
                            for (int i = 0; i < readyTunnels.Count; i++)
                            {
                                if (readyTunnels[i].Slot == 2) entryTarget = targets[i];
                                else if (readyTunnels[i].Slot == 1) middleTarget = targets[i];
                            }
                            if (entryTarget == null || middleTarget == null) tunnelChained = false;
                        }
                        string tunnelError = "";
                        async Task<bool> StartTunnelBatchAsync()
                        {
                            if (!tunnelChained)
                            {
                                return await Task.Run(() => CrimsonX.Services.TunnelEngine.EnsureTargetsStarted(
                                    _cfg, CrimsonX.Services.TunnelEngine.GroupCustom, targets, "", "", ct, out tunnelError), ct);
                            }
                            entryTarget!.Port = 0;
                            middleTarget!.WarpEndpoint = null;
                            bool entryStarted = await Task.Run(() => CrimsonX.Services.TunnelEngine.EnsureTargetsStarted(
                                _cfg, CrimsonX.Services.TunnelEngine.GroupCustom,
                                new List<CrimsonX.Services.TunnelTarget> { entryTarget }, "", "", ct, out tunnelError), ct);
                            if (!entryStarted) return false;
                            int entryPort = CrimsonX.Services.TunnelEngine.PortForId(
                                CrimsonX.Services.TunnelEngine.GroupCustom, entryTarget.Id) ?? entryTarget.Port;
                            if (entryPort <= 0)
                            {
                                tunnelError = "The Proton entry tunnel did not report a socks port.";
                                return false;
                            }
                            middleTarget.WarpEndpoint = new WarpEndpoint { Tag = "cx-profile-entry", SocksPort = entryPort };
                            bool started = await Task.Run(() => CrimsonX.Services.TunnelEngine.EnsureTargetsStarted(
                                _cfg, CrimsonX.Services.TunnelEngine.GroupCustom, targets, "", "", ct, out tunnelError), ct);
                            if (started)
                                CrimsonX.Services.SimpleLogger.Log(
                                    $"[Profiles] The custom middle tunnel is dialed through the Proton entry tunnel on 127.0.0.1:{entryPort}.");
                            return started;
                        }
                        bool tunnelStarted = await StartTunnelBatchAsync();
                        void AttachStartedTunnels()
                        {
                            foreach (var item in readyTunnels)
                            {
                                if (tunnelChained && item.Slot == 2) continue;
                                string tunnelKey = CrimsonX.Services.TunnelConfigParser.KeyOf(item.Tunnel.Raw, item.AdapterName);
                                int? port = CrimsonX.Services.TunnelEngine.PortForId(CrimsonX.Services.TunnelEngine.GroupCustom,
                                    CustomSlotId(item.Slot, tunnelKey));
                                if (port == null)
                                {
                                    CrimsonX.Services.SimpleLogger.Log($"[Connect] Tunnel '{item.Tunnel.Label}' has no socks port in the engine; it cannot be added to the xray config.");
                                    Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastTunnelNoPort, ToastKind.Error));
                                    continue;
                                }
                                if (protonChain && item.Slot == 2 && profileMiddleDoc.Length > 0)
                                {
                                    string chained = CrimsonX.Services.ConnectionProfileService.BuildTunnelEntryChain(profileMiddleDoc, port.Value);
                                    if (chained.Length > 0)
                                    {
                                        customTopConfigs.Add(chained);
                                        customWarpNodes.Add(null);
                                        _customOutboundJsons.Add(chained);
                                        CrimsonX.Services.SimpleLogger.Log($"[Profiles] The custom middle node is dialed through the Proton entry tunnel on 127.0.0.1:{port.Value}.");
                                        continue;
                                    }
                                }
                                string socksJson = CrimsonX.Services.TunnelEngine.BuildXraySocksOutbound(port.Value)
                                    .ToString(Newtonsoft.Json.Formatting.None);
                                customTopConfigs.Add(socksJson);
                                _customOutboundJsons.Add(socksJson);
                                CrimsonX.Services.SimpleLogger.Log($"[Connect] Tunnel '{item.Tunnel.Label}' is dialed by xray as a socks outbound on 127.0.0.1:{port.Value}.");
                            }
                        }
                        for (int attempt = 1; !tunnelStarted && attempt <= 3 && !ct.IsCancellationRequested; attempt++)
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[Connect] Tunnel engine failed ({tunnelError}); retrying ({attempt}/3).");
                            Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastStillConnecting));
                            try { await Task.Delay(3000, ct); }
                            catch (OperationCanceledException) { break; }
                            tunnelStarted = await StartTunnelBatchAsync();
                        }
                        if (tunnelStarted)
                        {
                            AttachStartedTunnels();
                            await AwaitTunnelEstablishedAsync(readyTunnels, ct);
                        }
                        else if (ct.IsCancellationRequested)
                        {
                            CrimsonX.Services.SimpleLogger.Log("[Connect] the tunnel start was cancelled by the user.");
                            throw new OperationCanceledException(ct);
                        }
                        else
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[Connect] Tunnel engine failed after retries: {tunnelError}");
                            throw new CrimsonX.Services.TunnelStartException(
                                CrimsonX.Services.TunnelFailureText.Friendly(tunnelError), tunnelError);
                        }
                    }
                }
                if (customTopConfigs.Count > 0)
                {
                    Dispatcher.UIThread.Post(() => SetConnectButtonProgress(50));
                    if (customAutoSlot == 0)
                    {
                        customConfigApplied = true;
                    }
                    else
                    {
                        var fastest = await Task.Run(() => ScrapeFastestConfigAsync(ct), ct);
                        if (fastest != null)
                        {
                            if (customAutoSlot == 1)
                            {
                                customTopConfigs.Insert(0, fastest);
                                customWarpNodes.Insert(0, null);
                            }
                            else
                            {
                                customTopConfigs.Add(fastest);
                            }
                        }
                        customConfigApplied = true;
                    }
                }
            }
            if (!customConfigApplied && CrimsonX.Services.ConnectionProfileService.IsWarpOnly(_cfg)
                && warp != null && warp.Active && (warp.Default ?? warp.Endpoints.FirstOrDefault()) is { SocksPort: > 0 } warpNode)
            {
                string warpDoc = new Newtonsoft.Json.Linq.JObject
                {
                    ["outbounds"] = new Newtonsoft.Json.Linq.JArray { CrimsonX.Services.XrayConfigWriter.WarpOutbound(warpNode) }
                }.ToString(Newtonsoft.Json.Formatting.None);
                customTopConfigs.Add(warpDoc);
                customWarpNodes.Add(null);
                _customOutboundJsons.Add(warpDoc);
                customConfigApplied = true;
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Profiles] WARP only: the node is the WARP socks door on 127.0.0.1:{warpNode.SocksPort}; the config pool is skipped.");
            }
            if (_cfg.EnableAppRules && string.Equals(_cfg.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase))
            {
                string rulesError = "";
                bool rulesStarted = await Task.Run(() => CrimsonX.Services.AppRulesSingboxBuilder.EnsureRuleTunnels(_cfg, ct, out rulesError), ct);
                if (!rulesStarted)
                {
                    CrimsonX.Services.SimpleLogger.Log($"[Connect] App-rule tunnel group failed: {rulesError}");
                    if (!ct.IsCancellationRequested)
                        Dispatcher.UIThread.Post(() => ShowToast(
                            CrimsonX.Services.TunnelFailureText.Friendly(rulesError), ToastKind.Error));
                }
            }
            else
            {
                await Task.Run(() => CrimsonX.Services.TunnelEngine.Stop(CrimsonX.Services.TunnelEngine.GroupRules), ct);
            }
            string engineLayout = await Task.Run(() =>
                $"[Tunnel] engines: custom({CrimsonX.Services.TunnelEngine.Describe(CrimsonX.Services.TunnelEngine.GroupCustom)}) " +
                $"rules({CrimsonX.Services.TunnelEngine.Describe(CrimsonX.Services.TunnelEngine.GroupRules)})", ct);
            CrimsonX.Services.SimpleLogger.LogFirst(engineLayout, engineLayout);
            ct.ThrowIfCancellationRequested();
            if (customConfigApplied)
            {
                Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.EngineStart));
                if (!await Task.Run(() => XrayPipelineManager.StartXray(customTopConfigs, _cfg, _cfg.XrayDir, customWarpNodes)))
                {
                    throw new Exception("Xray process failed to start.");
                }
                try { await CrimsonX.Services.ConnectionProfileService.ResolveProtonAutoExitForConnectAsync(_cfg, ct); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
                await CrimsonX.Services.Proton.ProtonExitSource.EnsureExitAsync(_cfg, ct);
                bool customChainWanted = CrimsonX.Services.ExitNodeChain.ShouldChain(_cfg);
                if (_cfg.LastXrayMode == "VPN Mode" || customChainWanted)
                {
                    Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.ExitNode));
                    await PrepareExitNodeCredentialsAsync();
                    var sbPid = await StartSingBoxAsync(ct);
                    if (sbPid == null)
                    {
                        if (_cfg.LastXrayMode == "VPN Mode") throw new Exception("Singbox failed to start");
                        CrimsonX.Services.SimpleLogger.Log("[ExitNode] The chain did not start here; the system proxy stays on xray.");
                    }
                    else
                    {
                        _sbPid = sbPid;
                    }
                }
                if (!await VerifyFetchedLocationExitAsync(ct))
                {
                    if (!await Task.Run(() => XrayPipelineManager.StartXray(customTopConfigs, _cfg, _cfg.XrayDir, customWarpNodes)))
                        throw new Exception("Xray process failed to start.");
                }
                if (_cfg.LastXrayMode != "VPN Mode") ApplySystemProxyForMode();
                _state.IsConnected = true;
                _state.SessionStartTime = DateTime.Now;
                CrimsonX.Services.SimpleLogger.Log("[Connect] Connected successfully with Custom Configs.");
                StartTunnelWatch();
                StartGeoPing(warmUp: true);
                Dispatcher.UIThread.Post(() => {
                    SetConnectButtonProgress(ConnectProgress.Connected);
                    UpdateLocalPortUI();
                    UpdateLanPortUI();
                });
                StartSessionClock();
                StartStatsPolling();
                SeedCachedConfigsForValidation();
                CrimsonX.Services.BackgroundTask.Run("connect testing", () => Task.Run(() => StartBackgroundTestingLoop(ct)));
                CrimsonX.Services.BackgroundTask.Run("connect refresh", () => Task.Run(() => StartRefreshTimer(ct)));
                return;
            }
            int sourceIndex = -1;
            bool sourcesExhausted = false;
            bool workerSourceAnswered = false;
            bool githubTried = false;
            var poolSubscriptions = await Task.Run(() => AppSubscriptionStore.PoolEntries(), ct);
            int poolSourceIndex = 0;
            bool currentSourceIsPool = false;
            string currentSourceLabel = "";
            var seenConfigs = new HashSet<string>(StringComparer.Ordinal);
            var acceptedConfigs = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Queue<string>();
            var flowPassed = new List<ConfigTestResult>();
            var measured = new List<ConfigTestResult>();
            var fallback = new List<ConfigTestResult>();
            var overflowCandidates = new List<ConfigTestResult>();
            var droppedForCache = new HashSet<string>(StringComparer.Ordinal);
            _untestedConfigs = new ConcurrentQueue<string>();
            _validateConfigs = new ConcurrentQueue<string>();
            _fallbackConfigs = null;

            bool MoreSources() => poolSourceIndex < poolSubscriptions.Count || sourceIndex < WorkerSourceCount;
            if (poolSubscriptions.Count > 0)
            {
                CrimsonX.Services.SimpleLogger.Log(
                    "[Subscriptions] ADD TO THE POOL queued: " +
                    string.Join(", ", poolSubscriptions.Select(s =>
                        $"'{s.Name}' ({(s.Kind == SubscriptionKind.Local ? "local" : "online")}, {s.ConfigCount})")));
            }

            void DropPoolConfig(ConfigTestResult r)
            {
                if (!string.IsNullOrWhiteSpace(r.OutboundJson) && !_customOutboundJsons.Contains(r.OutboundJson))
                {
                    droppedForCache.Add(r.OutboundJson);
                    lock (_reservePool) { _reservePool.Remove(r.OutboundJson); }
                }
            }

            void FlushDroppedCache()
            {
                if (droppedForCache.Count == 0) return;
                try
                {
                    string cachePath = GetAppPath(@"Data\cache\cache.bin");
                    var existing = CrimsonX.Services.ConfigCache.LoadCache(cachePath);
                    int removed = existing.RemoveAll(droppedForCache.Contains);
                    if (removed > 0)
                    {
                        CrimsonX.Services.ConfigCache.SaveCache(cachePath, existing, true);
                        CrimsonX.Services.SimpleLogger.Log($"[Connect] Removed {removed} no-flow config(s) from the working cache.");
                    }
                }
                catch (Exception ex)
                {
                    CrimsonX.Services.SimpleLogger.Log($"[Connect] Cache cleanup failed: {ex.Message}");
                }
                droppedForCache.Clear();
            }

            int FillFlowFromOverflow()
            {
                int filled = 0;
                for (int i = overflowCandidates.Count - 1;
                     i >= 0 && flowPassed.Count < ConfigSelectionPolicy.PreferredConnectedConfigs;
                     i--)
                {
                    flowPassed.Add(overflowCandidates[i]);
                    overflowCandidates.RemoveAt(i);
                    filled++;
                }
                return filled;
            }

            async Task<(int Measured, int Fallback, int Dropped)> SpeedTestVerifiedAsync(
                List<ConfigTestResult> candidates, string phase)
            {
                if (candidates.Count == 0) return (0, 0, 0);
                Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.SpeedStart));
                var speeds = await Task.Run(() => ConfigTester.SpeedBatchAsync(
                    candidates.Select(r => r.OutboundJson).ToList(),
                    _cfg,
                    ct,
                    candidates.Select(r => r.FlowTarget).ToList(),
                    done => Dispatcher.UIThread.Post(() =>
                        SetConnectButtonProgress(ConnectProgress.Speed(done, candidates.Count)))), ct);
                var (m, f, d) = await Task.Run(() =>
                {
                    for (int i = 0; i < candidates.Count && i < speeds.Length; i++)
                    {
                        ConfigTester.ApplySpeedResult(candidates[i], speeds[i]);
                    }
                    int measuredCount = 0, fallbackCount = 0, droppedCount = 0;
                    foreach (var r in candidates)
                    {
                        if (r.SpeedResponded && r.Speed > 0) { measured.Add(r); measuredCount++; }
                        else if (r.SpeedResponded) { fallback.Add(r); fallbackCount++; }
                        else
                        {
                            droppedCount++;
                            string server = string.IsNullOrWhiteSpace(r.OutboundJson)
                                ? "unreadable config"
                                : XrayLinkParser.ExtractServerAddress(r.OutboundJson);
                            CrimsonX.Services.SimpleLogger.Log(
                                $"[Connect] Dropped {server} after the final speed test: no payload");
                            DropPoolConfig(r);
                        }
                    }
                    return (measuredCount, fallbackCount, droppedCount);
                });
                Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.SpeedComplete));
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Connect] Speed round ({phase}): {candidates.Count} flowed -> {m} measured, {f} fallback, {d} dropped.");
                return (m, f, d);
            }

            while (true)
            {
                while (ConfigSelectionPolicy.NeedsMoreFlow(flowPassed.Count)
                       && (pending.Count > 0 || !sourcesExhausted))
                {
                    ct.ThrowIfCancellationRequested();
                    var sourceWatch = System.Diagnostics.Stopwatch.StartNew();
                    if (pending.Count == 0 && !MoreSources() && !githubTried && !workerSourceAnswered)
                    {
                        githubTried = true;
                        currentSourceIsPool = false;
                        currentSourceLabel = "github backups";
                        Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.Discovery));
                        CrimsonX.Services.SimpleLogger.Log(
                            "[Connect] Source github backups: every worker source failed, trying the GitHub backup lists.");
                        var backups = await Task.Run(() => FetchFallbackConfigsAsync(ct), ct);
                        var backupDistinct = await Task.Run(() => ShuffledDistinctConfigs(backups, seenConfigs), ct);
                        if (backupDistinct.Count == 0)
                        {
                            CrimsonX.Services.SimpleLogger.Log("[Connect] Source github backups done: no candidates.");
                            sourcesExhausted = true;
                            break;
                        }
                        pending = new Queue<string>(backupDistinct);
                    }
                    if (pending.Count == 0)
                    {
                        if (!MoreSources()) { sourcesExhausted = true; break; }
                        int sourceForFetch = sourceIndex;
                        List<string> configs;
                        if (poolSourceIndex < poolSubscriptions.Count)
                        {
                            var poolEntry = poolSubscriptions[poolSourceIndex];
                            currentSourceIsPool = true;
                            currentSourceLabel = $"subscription {poolSourceIndex + 1} ({poolEntry.Name}, " +
                                                 $"{(poolEntry.Kind == SubscriptionKind.Local ? "local" : "online")})";
                            Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.Discovery));
                            CrimsonX.Services.SimpleLogger.Log(
                                $"[Subscriptions] Source '{currentSourceLabel}': " +
                                (poolEntry.Kind == SubscriptionKind.Local
                                    ? "using its stored configs directly, then moving to the cache/worker sources if needed."
                                    : "refreshing it before testing, then moving to the cache/worker sources if needed."));
                            configs = await Task.Run(() => FetchSubscriptionPoolConfigsAsync(poolEntry, ct), ct);
                        }
                        else
                        {
                            currentSourceIsPool = false;
                            currentSourceLabel = sourceForFetch == -1 ? "-1 (cache)" : sourceForFetch.ToString();
                            Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.Discovery));
                            CrimsonX.Services.SimpleLogger.Log(sourceForFetch == -1
                                ? "[Connect] Source -1: the locally saved working configs."
                                : $"[Connect] Source {sourceForFetch}: fetching from the worker sources.");
                            if (sourceForFetch == -1)
                            {
                                configs = await Task.Run(() =>
                                {
                                    var cached = CrimsonX.Services.ConfigCache.LoadCache(GetAppPath(@"Data\cache\cache.bin"));
                                    return cached.Where(c => !CrimsonX.Services.XrayLinkParser.IsGrpcOutbound(c)).ToList();
                                }, ct);
                            }
                            else
                            {
                                try { configs = await Task.Run(() => FetchConfigsFromWorker(sourceForFetch, ct), ct); }
                                catch (OperationCanceledException) { throw; }
                                catch (Exception ex)
                                {
                                    CrimsonX.Services.SimpleLogger.Log($"[Connect] Source {sourceForFetch} could not be fetched: {ex.Message}");
                                    configs = null;
                                }
                                if (configs != null && configs.Count > 0) workerSourceAnswered = true;
                            }
                        }
                        if (configs != null)
                        {
                            var loadedConfigs = configs;
                            await Task.Run(() =>
                            {
                                if (!string.IsNullOrWhiteSpace(_cfg.CustomConfig1) && CrimsonX.Services.XrayLinkParser.TryParseCustomConfig(_cfg.CustomConfig1, out string c1Json))
                                    loadedConfigs.RemoveAll(c => c == c1Json || c.Contains(c1Json));
                                if (!string.IsNullOrWhiteSpace(_cfg.CustomConfig2) && CrimsonX.Services.XrayLinkParser.TryParseCustomConfig(_cfg.CustomConfig2, out string c2Json))
                                    loadedConfigs.RemoveAll(c => c == c2Json || c.Contains(c2Json));
                            }, ct);
                        }
                        if (configs == null || configs.Count == 0)
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[Connect] Source {currentSourceLabel} done: no candidates.");
                            if (currentSourceIsPool) poolSourceIndex++;
                            else sourceIndex++;
                            if (!MoreSources()) sourcesExhausted = true;
                            continue;
                        }
                        var distinct = await Task.Run(() => ShuffledDistinctConfigs(configs, seenConfigs), ct);
                        if (distinct.Count == 0)
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[Connect] Source {currentSourceLabel} done: every candidate was already tested.");
                            if (currentSourceIsPool) poolSourceIndex++;
                            else sourceIndex++;
                            if (!MoreSources()) sourcesExhausted = true;
                            continue;
                        }
                        pending = new Queue<string>(distinct);
                    }

                    int sourceRun = sourceIndex;
                    string sourceRunLabel = currentSourceLabel;
                    int tested = 0, ping = 0, flowed = 0, flowPassedHere = 0;
                    int noFlow = 0, udpBlocked = 0, blocked = 0, duplicatesHere = 0;

                    void HandleResult(ConfigTestResult r)
                    {
                        if (r.PingOk) ping++;
                        if (!r.Success || !r.Flowed)
                        {
                            if (r.PingOk && !r.Success && r.Kind == ConfigPingKind.NoData)
                            {
                                noFlow++;
                                DropPoolConfig(r);
                            }
                            else if (!r.Success)
                            {
                                DropPoolConfig(r);
                            }
                            else
                            {
                                noFlow++;
                                DropPoolConfig(r);
                            }
                            return;
                        }
                        flowed++;
                        if (!r.UdpOk)
                        {
                            udpBlocked++;
                            DropPoolConfig(r);
                            return;
                        }
                        if (!IsConfigAllowed(r))
                        {
                            blocked++;
                            DropPoolConfig(r);
                            return;
                        }
                        string identity = XrayLinkParser.ConfigIdentity(r.OutboundJson);
                        if (identity.Length > 0 && !acceptedConfigs.Add(identity))
                        {
                            duplicatesHere++;
                            return;
                        }
                        if (flowPassed.Count < ConfigSelectionPolicy.PreferredConnectedConfigs)
                        {
                            flowPassed.Add(r);
                            flowPassedHere++;
                        }
                        else
                        {
                            overflowCandidates.Add(r);
                        }
                        int progress = ConnectProgress.Flow(flowPassed.Count);
                        Dispatcher.UIThread.Post(() => SetConnectButtonProgress(progress));
                    }

                    await Task.Run(() => ConnectProbeBatchRunner.RunAsync(
                        pending,
                        ConfigTester.ProbeBatchSize,
                        (batch, token) =>
                        {
                            tested += batch.Count;
                            return ConfigTester.ProbeBatchAsync(
                                batch,
                                _cfg,
                                token,
                                fetchGeo: true,
                                HandleResult,
                                () => ConfigSelectionPolicy.NeedsMoreFlow(flowPassed.Count));
                        },
                        () => ConfigSelectionPolicy.NeedsMoreFlow(flowPassed.Count),
                        ct), ct);

                    int overflowFill = FillFlowFromOverflow();
                    flowPassedHere += overflowFill;
                    if (overflowFill > 0)
                    {
                        CrimsonX.Services.SimpleLogger.Log(
                            $"[Connect] Filled {overflowFill} flow-verified overflow config(s) into the pool.");
                    }
                    bool cacheLike = currentSourceIsPool || sourceRun == -1;
                    bool accepted = cacheLike
                        ? flowPassed.Count >= ConfigSelectionPolicy.PreferredConnectedConfigs
                        : flowPassed.Count >= ConfigSelectionPolicy.MinimumConnectedConfigs;
                    bool moreAfter = pending.Count > 0
                        || (currentSourceIsPool ? poolSourceIndex + 1 : poolSourceIndex) < poolSubscriptions.Count
                        || (currentSourceIsPool ? sourceIndex : sourceIndex + 1) < WorkerSourceCount;
                    string sourceStatus = accepted
                        ? (currentSourceIsPool ? "subscription target reached" : sourceRun == -1 ? "cache target reached" : "source target reached")
                        : !moreAfter
                            ? "all sources exhausted"
                            : cacheLike
                                ? $"need {ConfigSelectionPolicy.PreferredConnectedConfigs - flowPassed.Count} more flowing - moving to the next source"
                                : $"need {ConfigSelectionPolicy.MinimumConnectedConfigs - flowPassed.Count} more flowing - moving to the next source";
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Connect] Source {sourceRunLabel} done in {sourceWatch.Elapsed.TotalSeconds:0.0}s: " +
                        $"tested {tested}, ping {ping}, flow-passed {flowed}, selected {flowPassedHere}, " +
                        $"dropped {noFlow} no-flow, {udpBlocked} UDP-blocked, {blocked} blocked, {duplicatesHere} duplicate-config. {sourceStatus}");
                    if (currentSourceIsPool)
                    {
                        CrimsonX.Services.SimpleLogger.Log(
                            $"[Subscriptions] Finished testing '{currentSourceLabel}': {tested} tested, {flowed} flowed, {flowPassedHere} selected. {sourceStatus}");
                    }
                    if (pending.Count == 0)
                    {
                        if (currentSourceIsPool) poolSourceIndex++;
                        else sourceIndex++;
                        if (!MoreSources()) sourcesExhausted = true;
                    }
                    if (accepted) break;
                }

                if (flowPassed.Count < ConfigSelectionPolicy.MinimumConnectedConfigs)
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Connect] Flow discovery finished: only {flowPassed.Count} config(s) carried payload - " +
                        $"need {ConfigSelectionPolicy.MinimumConnectedConfigs}. Failing.");
                    await Task.Run(FlushDroppedCache);
                    throw new NoFlowingConfigException(CrimsonX.Localization.AppStrings.ToastNoFlowingConfig);
                }

                var speedCandidates = flowPassed.Where(r => !r.SpeedTested).ToList();
                if (speedCandidates.Count > 0)
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Connect] Flow discovery finished: {flowPassed.Count} config(s) passed ping and flow - running the speed test.");
                    await SpeedTestVerifiedAsync(speedCandidates, "final speed test");
                }

                flowPassed.RemoveAll(r => r.SpeedTested && !r.SpeedResponded);
                if (ConfigSelectionPolicy.CanConnect(measured.Count, fallback.Count))
                    break;

                int retryOverflowFill = FillFlowFromOverflow();
                if (retryOverflowFill > 0)
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Connect] Filled {retryOverflowFill} overflow config(s) into the retry pool.");
                }
                if (pending.Count == 0
                    && sourcesExhausted
                    && overflowCandidates.Count == 0
                    && flowPassed.All(r => r.SpeedTested))
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Connect] Speed test finished: only {measured.Count} measured + {fallback.Count} fallback - " +
                        $"need {ConfigSelectionPolicy.MinimumConnectedConfigs}. Failing.");
                    await Task.Run(FlushDroppedCache);
                    throw new NoFlowingConfigException(CrimsonX.Localization.AppStrings.ToastNoFlowingConfig);
                }
            }

            var finalConfigs = ConfigTester.RankVerifiedConfigs(measured.Concat(fallback));
            var workingJson = finalConfigs.Select(x => x.OutboundJson)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (workingJson.Count < ConfigSelectionPolicy.MinimumConnectedConfigs)
            {
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Connect] Only {workingJson.Count} distinct payload-carrying outbound(s) remained - failing.");
                await Task.Run(FlushDroppedCache);
                throw new NoFlowingConfigException(CrimsonX.Localization.AppStrings.ToastNoFlowingConfig);
            }

            var topConfigs = workingJson.Take(2).ToList();
            var normalWarpNodes = new List<WarpEndpoint?>();
            if (warp != null && warp.Active && warp.ConfigEndpoints.Count > 0)
            {
                var verified = await Task.Run(() => VerifyWarpFinalistsAsync(topConfigs, workingJson, warp, ct), ct);
                topConfigs = verified.Configs;
                normalWarpNodes = verified.Nodes;
            }
            int topFallback = finalConfigs.Take(2).Count(x => x.Speed <= 0);
            if (topFallback > 0)
            {
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Connect] WARNING: {topFallback} of the top 2 has no measured speed; " +
                    "using a flow-verified fallback as last resort.");
            }
            CrimsonX.Services.SimpleLogger.Log(
                $"[Connect] Using {finalConfigs.Count} verified config(s): {measured.Count} measured / {fallback.Count} fallback. " +
                $"Top 2 selected; reserve {Math.Max(0, workingJson.Count - 2)}.");

            var leftover = new List<string>();
            while (pending.Count > 0) leftover.Add(pending.Dequeue());
            foreach (var r in overflowCandidates)
            {
                if (!string.IsNullOrWhiteSpace(r.Link)) leftover.Add(r.Link);
            }
            _untestedConfigs = new ConcurrentQueue<string>(leftover.Distinct(StringComparer.Ordinal));
            _backgroundSeedSourceIndex = Math.Min(Math.Max(0, sourceIndex), WorkerSourceCount);
            Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.EngineStart));
            lock (_reservePool)
            {
                _reservePool.Clear();
                _reservePool.AddRange(workingJson.Skip(2));
            }
            await Task.Run(() =>
            {
                FlushDroppedCache();
                var cleanWorkingJson = workingJson.Where(c => !_customOutboundJsons.Contains(c)).ToList();
                CrimsonX.Services.ConfigCache.SaveCache(GetAppPath(@"Data\cache\cache.bin"), cleanWorkingJson);
            });
            if (!await Task.Run(() => XrayPipelineManager.StartXray(topConfigs, _cfg, _cfg.XrayDir, normalWarpNodes)))
            {
                throw new Exception("Xray process failed to start.");
            }
            try { await CrimsonX.Services.ConnectionProfileService.ResolveProtonAutoExitForConnectAsync(_cfg, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
            await CrimsonX.Services.Proton.ProtonExitSource.EnsureExitAsync(_cfg, ct);
            bool chainWanted = CrimsonX.Services.ExitNodeChain.ShouldChain(_cfg);
            if (_cfg.LastXrayMode == "VPN Mode" || chainWanted)
            {
                Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.ExitNode));
                await PrepareExitNodeCredentialsAsync();
                var sbPid = await StartSingBoxAsync(ct);
                if (sbPid == null)
                {
                    if (_cfg.LastXrayMode == "VPN Mode") throw new Exception("Singbox failed to start");
                    CrimsonX.Services.SimpleLogger.Log("[ExitNode] The chain did not start here; the system proxy stays on xray.");
                }
                else
                {
                    _sbPid = sbPid;
                }
            }
            if (!await VerifyFetchedLocationExitAsync(ct))
            {
                if (!await Task.Run(() => XrayPipelineManager.StartXray(topConfigs, _cfg, _cfg.XrayDir, normalWarpNodes)))
                    throw new Exception("Xray process failed to start.");
            }
            if (_cfg.LastXrayMode != "VPN Mode") ApplySystemProxyForMode();
            _state.IsConnected = true;
            _state.SessionStartTime = DateTime.Now;
            CrimsonX.Services.SimpleLogger.Log("[Connect] Connected successfully with Dynamic Configs.");
            StartTunnelWatch();
            StartGeoPing(warmUp: true);
            Dispatcher.UIThread.Post(() => {
                SetConnectButtonProgress(ConnectProgress.Connected);
                UpdateLocalPortUI();
                UpdateLanPortUI();
            });
            StartSessionClock();
            StartStatsPolling();
            CrimsonX.Services.BackgroundTask.Run("connect testing", () => Task.Run(() => StartBackgroundTestingLoop(ct)));
            CrimsonX.Services.BackgroundTask.Run("connect refresh", () => Task.Run(() => StartRefreshTimer(ct)));
        }

    // ── Worker Config Fetching ──

        private static bool IsPoolableSubscriptionConfig(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            if (XrayLinkParser.IsGrpcLink(raw)) return false;
            if (XrayLinkParser.TryParseCustomConfig(raw, out string json) && XrayLinkParser.IsGrpcOutbound(json)) return false;
            return true;
        }

        private async Task<List<string>> FetchSubscriptionPoolConfigsAsync(AppSubscriptionEntry entry, CancellationToken ct)
        {
            string name = string.IsNullOrWhiteSpace(entry.Name)
                ? entry.Kind == SubscriptionKind.Local ? "local subscription" : entry.Url
                : entry.Name;
            List<string> LoadStored() => AppSubscriptionStore.LoadConfigs(entry.Id).Where(IsPoolableSubscriptionConfig).ToList();
            if (entry.Kind == SubscriptionKind.Local)
            {
                var stored = LoadStored();
                SimpleLogger.Log(
                    $"[Subscriptions] '{name}' is local; using {stored.Count} stored config(s) directly (no link refresh).");
                return stored;
            }
            if (!AppSubscriptionStore.IsHttpUrl(entry.Url))
            {
                var stored = LoadStored();
                SimpleLogger.Log($"[Subscriptions] '{name}' has no http(s) link; using {stored.Count} stored config(s).");
                return stored;
            }

            using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            refreshCts.CancelAfter(TimeSpan.FromSeconds(15));
            SimpleLogger.Log($"[Subscriptions] Refreshing online subscription '{name}' before testing it.");
            try
            {
                var result = await SubscriptionFeed.FetchAsync(entry.Url, refreshCts.Token).ConfigureAwait(false);
                if (!result.Ok)
                {
                    var stored = LoadStored();
                    SimpleLogger.Log($"[Subscriptions] '{name}' refresh failed: {result.Error}. Using {stored.Count} stored config(s).");
                    return stored;
                }
                string refreshedName = string.IsNullOrWhiteSpace(entry.Name) ? result.Name : entry.Name;
                if (string.IsNullOrWhiteSpace(refreshedName)) refreshedName = entry.Url;
                var outcome = AppSubscriptionStore.Update(entry.Id, refreshedName, entry.Url, result.Configs, out bool changed);
                bool updated = outcome == SubscriptionUpdateResult.Updated || outcome == SubscriptionUpdateResult.Unchanged;
                var fresh = result.Configs.Where(IsPoolableSubscriptionConfig).ToList();
                if (!updated || fresh.Count == 0)
                {
                    var stored = LoadStored();
                    SimpleLogger.Log($"[Subscriptions] '{name}' refresh had no usable configs. Using {stored.Count} stored config(s).");
                    return stored;
                }
                SimpleLogger.Log(
                    $"[Subscriptions] '{name}' refreshed: {fresh.Count} config(s), {(changed ? "stored list replaced" : "stored list unchanged")}.");
                Dispatcher.UIThread.Post(() => Pages.SettingsPage.Instance?.NotifySubscriptionsChanged());
                return fresh;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                var stored = LoadStored();
                SimpleLogger.Log($"[Subscriptions] '{name}' refresh timed out (15s). Using {stored.Count} stored config(s).");
                return stored;
            }
            catch (Exception ex)
            {
                var stored = LoadStored();
                SimpleLogger.Log($"[Subscriptions] '{name}' refresh error: {ex.Message}. Using {stored.Count} stored config(s).");
                return stored;
            }
        }

        private async Task<string?> ScrapeFastestConfigAsync(CancellationToken ct)
        {
            List<CrimsonX.Services.ConfigTestResult> passedScraped = new List<CrimsonX.Services.ConfigTestResult>();

            async Task TestScrapeSourceAsync(List<string>? configs, string label)
            {
                if (configs == null || configs.Count == 0) return;
                configs = configs.Where(c => !CrimsonX.Services.XrayLinkParser.IsGrpcOutbound(c)
                                          && !CrimsonX.Services.XrayLinkParser.IsGrpcLink(c)).ToList();
                if (!string.IsNullOrWhiteSpace(_cfg.CustomConfig1) && CrimsonX.Services.XrayLinkParser.TryParseCustomConfig(_cfg.CustomConfig1, out string c1Json))
                {
                    configs.RemoveAll(c => c == c1Json || c.Contains(c1Json));
                }
                if (!string.IsNullOrWhiteSpace(_cfg.CustomConfig2) && CrimsonX.Services.XrayLinkParser.TryParseCustomConfig(_cfg.CustomConfig2, out string c2Json))
                {
                    configs.RemoveAll(c => c == c2Json || c.Contains(c2Json));
                }
                if (configs.Count == 0) return;
                CrimsonX.Services.SimpleLogger.Log($"[Connect] Scraping {label}: {configs.Count} config(s).");
                var q = new System.Collections.Concurrent.ConcurrentQueue<string>(configs);
                var tasks = new List<Task<CrimsonX.Services.ConfigTestResult>>();
                while (passedScraped.Count < 4 && q.TryDequeue(out string cfg))
                {
                    tasks.Add(CrimsonX.Services.ConfigTester.TestConfigAsync(cfg, _cfg, ct, fetchGeo: true));
                    if (tasks.Count >= 5 || q.IsEmpty)
                    {
                        var results = await Task.WhenAll(tasks);
                        tasks.Clear();
                        foreach (var r in results)
                        {
                            if (r.Success && r.UdpOk)
                            {
                                if (!IsConfigAllowed(r)) continue;
                                if (passedScraped.Count < 4) passedScraped.Add(r);
                            }
                        }
                    }
                }
            }

            var poolSubscriptions = AppSubscriptionStore.PoolEntries();
            foreach (var sub in poolSubscriptions)
            {
                if (passedScraped.Count >= 4) break;
                ct.ThrowIfCancellationRequested();
                string name = string.IsNullOrWhiteSpace(sub.Name)
                    ? sub.Kind == SubscriptionKind.Local ? "local subscription" : sub.Url
                    : sub.Name;
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Subscriptions] ADD TO THE POOL: {(sub.Kind == SubscriptionKind.Local ? "loading" : "fetching")} " +
                    $"'{name}' ({(sub.Kind == SubscriptionKind.Local ? "local" : "online")}) for the custom-config fallback.");
                var poolConfigs = await FetchSubscriptionPoolConfigsAsync(sub, ct);
                await TestScrapeSourceAsync(poolConfigs,
                    $"subscription '{name}' ({(sub.Kind == SubscriptionKind.Local ? "local" : "online")})");
            }

            int si = -1;
            bool workerAnswered = false;
            while (si < WorkerSourceCount && passedScraped.Count < 4)
            {
                ct.ThrowIfCancellationRequested();
                var configs = si == -1 ? CrimsonX.Services.ConfigCache.LoadCache(GetAppPath(@"Data\cache\cache.bin")) : await FetchConfigsFromWorker(si, ct);
                if (si >= 0 && configs != null && configs.Count > 0) workerAnswered = true;
                await TestScrapeSourceAsync(configs, si == -1 ? "cache" : $"source {si}");
                si++;
            }
            if (passedScraped.Count < 4 && si >= WorkerSourceCount && !workerAnswered)
            {
                ct.ThrowIfCancellationRequested();
                var backups = await FetchFallbackConfigsAsync(ct);
                await TestScrapeSourceAsync(backups, "github backups");
            }
            if (passedScraped.Count == 0) return null;
            Dispatcher.UIThread.Post(() => SetConnectButtonProgress(60));
            Task<CrimsonX.Services.SpeedStabilityResult[]> SpeedTheScrapedAsync() =>
                CrimsonX.Services.ConfigTester.SpeedBatchAsync(
                    passedScraped.Select(r => r.OutboundJson).ToList(),
                    _cfg,
                    ct,
                    verifyFlow: false);
            var customSpeeds = await Task.Run(SpeedTheScrapedAsync);
            var fastest = await Task.Run(() =>
            {
                for (int i = 0; i < passedScraped.Count && i < customSpeeds.Length; i++)
                {
                    CrimsonX.Services.ConfigTester.ApplySpeedResult(passedScraped[i], customSpeeds[i]);
                }
                return CrimsonX.Services.ConfigTester.RankForConnection(passedScraped).FirstOrDefault();
            });
            return fastest?.OutboundJson;
        }

        private static List<string> ShuffledDistinct(IEnumerable<string> items)
        {
            var list = items.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal).ToList();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Shared.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        private static List<string> ShuffledDistinctConfigs(IEnumerable<string> items, HashSet<string> seen)
        {
            var list = new List<string>();
            foreach (string item in items)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                string identity = XrayLinkParser.ConfigIdentity(item);
                if (identity.Length == 0) identity = item.Trim();
                if (!seen.Add(identity)) continue;
                list.Add(item);
            }
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Shared.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        private async Task<List<string>> FetchConfigsFromWorker(int index, CancellationToken ct)
        {
            string[] workers = CrimsonX.Services.AppSecrets.WorkerUrls;
            for (int wi = 0; wi < workers.Length; wi++)
            {
                string worker = workers[wi];
                try
                {
                    string apiUrl = $"{worker}/api/{index}";
                    string newSha = null;
                    try
                    {
                        using var apiReq = new HttpRequestMessage(HttpMethod.Get, apiUrl);
                        apiReq.Headers.UserAgent.ParseAdd("CrimsonX-App/1.0");
                        using var apiResp = await _workerClient.SendAsync(apiReq, ct);
                        if (apiResp.IsSuccessStatusCode)
                        {
                            var data = Newtonsoft.Json.Linq.JObject.Parse(await apiResp.Content.ReadAsStringAsync(ct));
                            newSha = data["sha"]?.ToString();
                        }
                        else
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[Fetch] API worker#{wi}/api/{index} returned {(int)apiResp.StatusCode}");
                        }
                    }
                    catch (Exception ex)
                    {
                        CrimsonX.Services.SimpleLogger.Log($"[Fetch] API worker#{wi}/api/{index} error: {ex.Message}");
                    }
                    string shaPath = GetAppPath($@"Data\cache\worker_sha_{index}.bin");
                    string dataPath = GetAppPath($@"Data\cache\worker_data_{index}.bin");
                    if (!string.IsNullOrEmpty(newSha) && File.Exists(shaPath) && File.Exists(dataPath))
                    {
                        string? oldSha = CrimsonX.Services.ConfigCache.LoadString(shaPath);
                        if (oldSha == newSha)
                        {
                            string? cachedContent = CrimsonX.Services.ConfigCache.LoadString(dataPath);
                            if (!string.IsNullOrEmpty(cachedContent))
                            {
                                var cachedConfigs = XrayLinkParser.ExtractConfigs(cachedContent);
                                if (cachedConfigs.Count > 0) return cachedConfigs;
                            }
                        }
                    }
                    string url = $"{worker}/{index}";
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("CrimsonX-App/1.0");
                    using var resp = await _workerClient.SendAsync(req, ct);
                    if (resp.IsSuccessStatusCode)
                    {
                        string content = await resp.Content.ReadAsStringAsync(ct);
                        if (!string.IsNullOrEmpty(newSha))
                        {
                            CrimsonX.Services.ConfigCache.SaveString(shaPath, newSha);
                            CrimsonX.Services.ConfigCache.SaveString(dataPath, content);
                        }
                        CrimsonX.Services.SimpleLogger.Log($"[Fetch] worker#{wi}/{index} schemes: {XrayLinkParser.DescribeSchemes(content)}");
                        var configs = XrayLinkParser.ExtractConfigs(content);
                        if (configs.Count > 0) return configs;
                    }
                    else
                    {
                        CrimsonX.Services.SimpleLogger.Log($"[Fetch] Data worker#{wi}/{index} returned {(int)resp.StatusCode}");
                    }
                }
                catch (Exception ex)
                {
                    CrimsonX.Services.SimpleLogger.LogFirst($"fetch-error|{ex.Message}", $"[Fetch] Data worker#{wi}/{index} error: {ex.Message}");
                }
            }
            return new List<string>();
        }

        private async Task<List<string>> FetchFallbackConfigsAsync(CancellationToken ct)
        {
            if (_fallbackConfigs != null) return new List<string>(_fallbackConfigs);
            var merged = new List<string>();
            foreach (string url in CrimsonX.Services.AppSecrets.FallbackConfigUrls)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var result = await CrimsonX.Services.SubscriptionFeed.FetchAsync(url, ct).ConfigureAwait(false);
                    if (!result.Ok)
                    {
                        CrimsonX.Services.SimpleLogger.Log($"[Fetch] GitHub backup failed: {result.Error}");
                        continue;
                    }
                    int added = 0;
                    foreach (string config in result.Configs)
                    {
                        if (string.IsNullOrWhiteSpace(config) || merged.Contains(config)) continue;
                        merged.Add(config);
                        added++;
                    }
                    CrimsonX.Services.SimpleLogger.Log($"[Fetch] GitHub backup '{result.Name}': {added} config(s).");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    CrimsonX.Services.SimpleLogger.Log($"[Fetch] GitHub backup error: {ex.Message}");
                }
            }
            _fallbackConfigs = new List<string>(merged);
            return merged;
        }

        internal Task<List<string>> FetchGithubBackupConfigsAsync(CancellationToken ct) => FetchFallbackConfigsAsync(ct);

    // ── Background Testing Loop ──

        private void SeedCachedConfigsForValidation()
        {
            var known = CrimsonX.Services.ConfigCache.LoadCache(GetAppPath(@"Data\cache\cache.bin"))
                .Where(c => !string.IsNullOrWhiteSpace(c) && !_customOutboundJsons.Contains(c))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            _validateConfigs = new ConcurrentQueue<string>(known);
            if (known.Count > 0)
                CrimsonX.Services.SimpleLogger.Log($"[Connect] Validating {known.Count} cached config(s) from this session.");
        }

        private async Task StartBackgroundTestingLoop(CancellationToken ct)
        {
            try
            {
                int sourceIndex = _backgroundSeedSourceIndex;
                bool pausedForFullCache = false;
                while (!ct.IsCancellationRequested && _state.IsConnected)
                {
                    if (_cfg.DisableBackgroundChecks)
                    {
                        await Task.Delay(5000, ct);
                        continue;
                    }
                    if (_validateConfigs.TryDequeue(out string known))
                    {
                        var knownRes = await Task.Run(
                            () => ConfigTester.TestConfigAsync(known, _cfg, ct, fetchGeo: true, verifyFlow: true, logEachFlowPass: false), ct);
                        if (knownRes.Success && knownRes.UdpOk && knownRes.Flowed && IsConfigAllowed(knownRes))
                        {
                            lock (_reservePool)
                            {
                                if (!_reservePool.Contains(knownRes.OutboundJson)) _reservePool.Add(knownRes.OutboundJson);
                            }
                        }
                        else if (!knownRes.Flowed && !string.IsNullOrWhiteSpace(knownRes.OutboundJson))
                        {
                            CrimsonX.Services.ConfigCache.RemoveFromCache(GetAppPath(@"Data\cache\cache.bin"), knownRes.OutboundJson);
                            lock (_reservePool) { _reservePool.Remove(knownRes.OutboundJson); }
                        }
                        await Task.Delay(5000, ct);
                        continue;
                    }
                    string cachePath = GetAppPath(@"Data\cache\cache.bin");
                    int cachedWorking = CrimsonX.Services.ConfigCache.Count(cachePath);
                    if (cachedWorking >= CrimsonX.Services.ConfigCache.WorkingLimit)
                    {
                        if (!pausedForFullCache)
                        {
                            pausedForFullCache = true;
                            CrimsonX.Services.SimpleLogger.Log(
                                $"[Connect] Working cache is full ({cachedWorking}); background testing paused until the next connect.");
                        }
                        await Task.Delay(5000, ct);
                        continue;
                    }
                    pausedForFullCache = false;
                    if (_untestedConfigs.IsEmpty && sourceIndex < WorkerSourceCount)
                    {
                        try
                        {
                            var newConfigs = await Task.Run(() => FetchConfigsFromWorker(sourceIndex, ct), ct);
                            foreach (var c in ShuffledDistinct(newConfigs))
                            {
                                _untestedConfigs.Enqueue(c);
                            }
                        }
                        catch { }
                        sourceIndex++;
                    }
                    if (_untestedConfigs.TryDequeue(out string cfg))
                    {
                        var res = await Task.Run(
                            () => ConfigTester.TestConfigAsync(cfg, _cfg, ct, fetchGeo: true, verifyFlow: true, logEachFlowPass: false), ct);
                        if (res.Success && res.UdpOk && res.Flowed && IsConfigAllowed(res))
                        {
                            lock (_reservePool)
                            {
                                if (!_reservePool.Contains(res.OutboundJson))
                                {
                                    _reservePool.Add(res.OutboundJson);
                                    var allWorking = new List<string>(XrayPipelineManager.ActiveOutbounds);
                                    allWorking.AddRange(_reservePool);
                                    var cleanWorking = allWorking.Where(c => !_customOutboundJsons.Contains(c)).ToList();
                                    CrimsonX.Services.ConfigCache.SaveCache(GetAppPath(@"Data\cache\cache.bin"), cleanWorking);
                                }
                            }
                        }
                        else if (!res.Flowed && !string.IsNullOrWhiteSpace(res.OutboundJson))
                        {
                            CrimsonX.Services.ConfigCache.RemoveFromCache(GetAppPath(@"Data\cache\cache.bin"), res.OutboundJson);
                            lock (_reservePool) { _reservePool.Remove(res.OutboundJson); }
                        }
                        await Task.Delay(5000, ct);
                    }
                    else
                    {
                        await Task.Delay(5000, ct);
                    }
                }
            }
            catch { }
        }

    // ── Periodic Refresh & Seamless Swap ──

        private static async Task<bool> ExitsWithinAsync(CancellationToken ct, global::System.Diagnostics.Process process, int windowMs)
        {
            int deadline = Environment.TickCount + windowMs;
            while (Environment.TickCount < deadline)
            {
                if (HasExited(process)) return true;
                try { await Task.Delay(150, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return HasExited(process); }
            }
            return HasExited(process);
        }

        private static bool HasExited(global::System.Diagnostics.Process process)
        {
            try { return process.HasExited; } catch { return true; }
        }

        private static int ExitCodeOf(global::System.Diagnostics.Process process)
        {
            try { return process.ExitCode; } catch { return -1; }
        }

        // ── Exit node (an OpenVPN / WireGuard config chained inside the sing-box instance) ──

        private const int ExitNodeTimeoutSeconds = 20;

        private async Task PrepareExitNodeCredentialsAsync()
        {
            if (!CrimsonX.Services.ExitNodeChain.ShouldChain(_cfg)) return;
            if (!CrimsonX.Services.TunnelConfigParser.TryParse(_cfg.V2rayChainJson, out var tunnel) || tunnel?.Endpoint == null)
                return;
            if (await CrimsonX.Services.TunnelCredentialResolver.ApplyAsync(tunnel)) return;
            CrimsonX.Services.SimpleLogger.Log("[ExitNode] No OpenVPN credentials were provided; the exit node is skipped.");
            Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastTunnelNeedsCredentials, ToastKind.Error));
        }

        private async Task<bool> AwaitExitNodeEstablishedAsync(global::System.Diagnostics.Process? singBox, CancellationToken ct, int timeoutSeconds = ExitNodeTimeoutSeconds)
        {
            if (!CrimsonX.Services.ExitNodeChain.ShouldChain(_cfg)) return true;
            bool auth = _cfg.AllowLanConnections
                && _cfg.EnableLanAuth
                && !string.IsNullOrWhiteSpace(_cfg.LanAuthUsername)
                && !string.IsNullOrWhiteSpace(_cfg.LanAuthPassword);
            var started   = DateTime.UtcNow;
            var lastToast = started;
            bool loggedFailure = false;
            while (!ct.IsCancellationRequested)
            {
                var probe = await CrimsonX.Services.TunnelHopProbe.ProbeAsync(
                    CrimsonX.Services.ExitNodeChain.ProxyPort, 4000, ct,
                    auth ? _cfg.LanAuthUsername : "", auth ? _cfg.LanAuthPassword : "");
                if (probe.Ok)
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[ExitNode] established after {(int)(DateTime.UtcNow - started).TotalMilliseconds} ms via {probe.Target} (hop reply in {probe.Ms} ms)");
                    return true;
                }
                if (!loggedFailure)
                {
                    loggedFailure = true;
                    CrimsonX.Services.SimpleLogger.Log($"[ExitNode] the first probe through the chain failed: {probe.Error}");
                }
                if (ct.IsCancellationRequested)
                {
                    CrimsonX.Services.SimpleLogger.Log("[ExitNode] the connect was cancelled while the exit node was starting.");
                    return false;
                }
                if (singBox != null && HasExited(singBox))
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[ExitNode] the sing-box instance exited (code {ExitCodeOf(singBox)}) while the exit node was chained - a disconnect or a newer connect may have replaced it; see the [sing-box.exe] lines above.");
                    return false;
                }
                if ((DateTime.UtcNow - started).TotalSeconds >= timeoutSeconds)
                {
                    CrimsonX.Services.SimpleLogger.Log($"[ExitNode] the exit node did not come up: {probe.Error}");
                    return false;
                }
                if ((DateTime.UtcNow - lastToast).TotalSeconds >= 15)
                {
                    lastToast = DateTime.UtcNow;
                    Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastStillConnecting));
                }
                try { await Task.Delay(750, ct); } catch { break; }
            }
            return false;
        }

        private async Task<bool> VerifyFetchedLocationExitAsync(CancellationToken ct)
        {
            if (!_cfg.EnableV2rayChain) return true;
            if (CrimsonX.Services.ExitNodeChain.Plane(_cfg) != CrimsonX.Services.ExitNodeChain.ExitNodePlane.XrayOutbound) return true;
            if (!string.Equals(_cfg.ExitNodeSource, "DEFAULT", StringComparison.OrdinalIgnoreCase)) return true;
            string country = _cfg.ExitNodeCountry ?? "";
            if (country.Length == 0 || string.Equals(country, "AUTO", StringComparison.OrdinalIgnoreCase)) return true;
            Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.ExitNode));
            if (await CrimsonX.Services.ExitNodeVerifier.VerifyAsync(CrimsonX.Services.ExitNodeChain.DisplayPort(_cfg), ct))
            {
                CrimsonX.Services.SimpleLogger.Log("[ExitNode] the fetched location answered both probes.");
                return true;
            }
            if (ct.IsCancellationRequested) return false;
            CrimsonX.Services.SimpleLogger.Log("[ExitNode] the fetched location did not answer both probes; falling back to AUTO.");
            CrimsonX.Services.CountryExitFeed.SelectAuto(_cfg);
            RequestConfigSave();
            Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastExitNodeLocationFailed, ToastKind.Error));
            return false;
        }

        private async Task<int?> StartSingBoxAsync(CancellationToken ct, CrimsonX.Models.AppConfig? runtimeConfig = null)
            => await StartOrRestartSingBoxVerifiedAsync(killRunning: false, ExitNodeTimeoutSeconds, ct, runtimeConfig) ? _sbPid : null;

        internal async Task ConnectDummyXrayAsync()
        {
            if (_state.IsConnected || _state.IsEngineRunning || _state.IsReconnecting)
            {
                ShowToast(CrimsonX.Localization.AppStrings.ToastDummyXrayBusy, ToastKind.Info);
                return;
            }
            if (_cfg.EnableAdapterBinding && !string.IsNullOrWhiteSpace(_cfg.SelectedAdapterName))
            {
                bool exists = false;
                foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.Name == _cfg.SelectedAdapterName
                        && adapter.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    ShowToast(CrimsonX.Localization.AppStrings.ToastAdapterNotAvailable, ToastKind.Error);
                    return;
                }
            }
            CrimsonX.Services.TunProfile.ResetInterfaceName();
            DummyXrayActive = true;
            CrimsonX.Pages.SettingsPage.Instance?.RefreshDummyXrayButton();
            lock (_pipelineCtsLock)
            {
                _pipelineCts?.Cancel();
                _pipelineCts?.Dispose();
                _pipelineCts = new CancellationTokenSource();
            }
            var ct = _pipelineCts.Token;
            try
            {
                _state.IsEngineRunning = true;
                _state.AbortBoot = false;
                _state.IsConnected = false;
                Dispatcher.UIThread.Post(() =>
                {
                    ResetConnectProgressBaseline();
                    SetConnectButtonProgress(ConnectProgress.Starting);
                    CrimsonX.Pages.SettingsPage.Instance?.RefreshDummyXrayButton();
                });
                await UpdateLanIpAsync();
                await CrimsonX.Services.SystemDnsService.ApplyAsync(_cfg);
                Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.Preparing));
                ProxyService.SetSystemProxy(false);
                if (_cfg.EnableAppRules && string.Equals(_cfg.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase))
                {
                    string rulesError = "";
                    bool rulesStarted = await Task.Run(() => CrimsonX.Services.AppRulesSingboxBuilder.EnsureRuleTunnels(_cfg, ct, out rulesError), ct);
                    if (!rulesStarted && !ct.IsCancellationRequested)
                        Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Services.TunnelFailureText.Friendly(rulesError), ToastKind.Error));
                }
                else
                {
                    CrimsonX.Services.TunnelEngine.Stop(CrimsonX.Services.TunnelEngine.GroupRules);
                }
                string? clientOutbound = await Task.Run(() => CrimsonX.Services.DummyXrayServer.StartAsync(_cfg, ct), ct);
                if (string.IsNullOrWhiteSpace(clientOutbound))
                    throw new Exception("Dummy Xray server failed to start.");
                var dummyConfig = _cfg.CreateDummyRuntimeConfig();
                Dispatcher.UIThread.Post(() => SetConnectButtonProgress(ConnectProgress.EngineStart));
                if (!await Task.Run(() => CrimsonX.Services.XrayPipelineManager.StartXray(
                        new List<string> { clientOutbound! }, dummyConfig, _cfg.XrayDir, null, false), ct))
                    throw new Exception("Xray process failed to start.");
                if (string.Equals(dummyConfig.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase))
                {
                    int? sbPid = await StartSingBoxAsync(ct, dummyConfig);
                    if (sbPid == null) throw new Exception("Singbox failed to start");
                    _sbPid = sbPid;
                }
                else
                {
                    ApplySystemProxyForMode();
                }
                _state.IsConnected = true;
                _state.SessionStartTime = DateTime.Now;
                StartTunnelWatch();
                StartGeoPing(warmUp: true);
                Dispatcher.UIThread.Post(() =>
                {
                    SetConnectButtonProgress(ConnectProgress.Connected);
                    UpdateLocalPortUI();
                    UpdateLanPortUI();
                    CrimsonX.Pages.SettingsPage.Instance?.RefreshDummyXrayButton();
                    ShowToast(CrimsonX.Localization.AppStrings.ToastDummyXrayConnected, ToastKind.Success);
                    if (_cfg.EnableAdapterBinding && string.IsNullOrEmpty(CrimsonX.Services.DummyXrayServer.AppliedAdapterIp))
                        ShowToast(CrimsonX.Localization.AppStrings.ToastDummyXrayBindFallback, ToastKind.Info);
                });
                StartSessionClock();
                StartStatsPolling();
                CrimsonX.Services.SimpleLogger.Log("[Connect] Connected with the dummy Xray config.");
            }
            catch (OperationCanceledException)
            {
                StopAllEngines();
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
                StopAllEngines();
                Dispatcher.UIThread.Post(() => ShowToast(
                    CrimsonX.Localization.AppStrings.ToastEngineStartFailedPrefix + ex.Message, ToastKind.Error));
            }
        }

        private async Task AwaitTunnelEstablishedAsync(
            List<(int Slot, CrimsonX.Services.TunnelParseResult Tunnel, string AdapterName, string AdapterIp)> tunnels,
            CancellationToken ct)
    {
        var pending = new List<(CrimsonX.Services.TunnelParseResult Tunnel, string AdapterName, int Slot)>();
        foreach (var item in tunnels)
        {
            int? port = CrimsonX.Services.TunnelEngine.PortForId(CrimsonX.Services.TunnelEngine.GroupCustom,
                CustomSlotId(item.Slot, CrimsonX.Services.TunnelConfigParser.KeyOf(item.Tunnel.Raw, item.AdapterName)));
            if (port != null) pending.Add((item.Tunnel, item.AdapterName, item.Slot));
        }
        if (pending.Count == 0) return;
        var started = DateTime.UtcNow;
        var lastToast = started;
        while (pending.Count > 0 && !ct.IsCancellationRequested)
        {
            foreach (var item in pending.ToList())
            {
                int? port = CrimsonX.Services.TunnelEngine.PortForId(CrimsonX.Services.TunnelEngine.GroupCustom,
                    CustomSlotId(item.Slot, CrimsonX.Services.TunnelConfigParser.KeyOf(item.Tunnel.Raw, item.AdapterName)));
                if (port == null) continue;
                var probe = await CrimsonX.Services.TunnelHopProbe.ProbeAsync(port.Value, 4000, ct);
                if (!probe.Ok) continue;
                CrimsonX.Services.SimpleLogger.Log($"[Tunnel] established '{item.Tunnel.Label}' via 127.0.0.1:{port.Value} using {probe.Target} after {(int)(DateTime.UtcNow - started).TotalMilliseconds} ms (hop reply in {probe.Ms} ms)");
                pending.Remove(item);
            }
            if (pending.Count == 0) break;
            if ((DateTime.UtcNow - lastToast).TotalSeconds >= 15)
            {
                lastToast = DateTime.UtcNow;
                Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastStillConnecting));
            }
            try { await Task.Delay(750, ct); }
            catch { break; }
        }
    }

    private async Task StartRefreshTimer(CancellationToken ct)
    {
            try
            {
                string[] lastShas = new string[WorkerSourceCount];
                string[] workers = CrimsonX.Services.AppSecrets.WorkerUrls;
                while (!ct.IsCancellationRequested && _state.IsConnected)
                {
                    await Task.Delay(TimeSpan.FromHours(1), ct);
                    if (_cfg.DisableRefreshTimer) continue;
                    bool apiSuccess = false;
                    try
                    {
                        for (int i = 0; i < WorkerSourceCount; i++)
                        {
                            ct.ThrowIfCancellationRequested();
                            string newSha = null;
                            for (int wi = 0; wi < workers.Length; wi++)
                            {
                                string workerUrl = workers[wi];
                                try
                                {
                                    string url = $"{workerUrl}/api/{i}";
                                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                                    req.Headers.UserAgent.ParseAdd("CrimsonX-App/1.0");
                                    using var resp = await _workerClient.SendAsync(req, ct);
                                    if (resp.IsSuccessStatusCode)
                                    {
                                        string json = await resp.Content.ReadAsStringAsync(ct);
                                        var data = Newtonsoft.Json.Linq.JObject.Parse(json);
                                        newSha = data["sha"]?.ToString();
                                        apiSuccess = true;
                                        break;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    CrimsonX.Services.SimpleLogger.Log($"[RefreshTimer] SHA check failed for worker#{wi}/api/{i}: {ex.Message}");
                                }
                            }
                            if (newSha != null && newSha != lastShas[i])
                            {
                                lastShas[i] = newSha;
                                var newConfigs = await Task.Run(() => FetchConfigsFromWorker(i, ct), ct);
                                foreach (var c in ShuffledDistinct(newConfigs)) _untestedConfigs.Enqueue(c);
                            }
                        }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex)
                    {
                        CrimsonX.Services.SimpleLogger.Log($"[RefreshTimer] API fetch loop error: {ex.Message}");
                    }
                    if (!apiSuccess)
                    {
                        CrimsonX.Services.SimpleLogger.Log("[RefreshTimer] All workers failed to respond. Skipping active config watchdog test.");
                        continue;
                    }
                    try
                    {
                        CrimsonX.Services.SimpleLogger.Log("[RefreshTimer] Starting watchdog ping test for active configs...");
                        var activeConfigs = new List<string>(XrayPipelineManager.ActiveOutbounds);
                        var activeTasks = activeConfigs.Select(async cfgStr =>
                        {
                            ct.ThrowIfCancellationRequested();
                            var res = await Task.Run(
                                () => ConfigTester.TestConfigAsync(cfgStr, _cfg, ct, isWatchdog: true, fetchGeo: true, isActiveWatchdog: true, verifyFlow: true, logEachFlowPass: false), ct);
                            bool isBlocked = !IsConfigAllowed(res);
                            if (!res.Success || !res.UdpOk || !res.Flowed || isBlocked)
                            {
                                if (_customOutboundJsons.Contains(cfgStr))
                                {
                                    if (_cfg.DebugMode)
                                        CrimsonX.Services.SimpleLogger.Log("[RefreshTimer] Custom config failed the watchdog ping and will not be replaced.");
                                    return cfgStr;
                                }
                                CrimsonX.Services.ConfigCache.RemoveFromCache(GetAppPath(@"Data\cache\cache.bin"), cfgStr);
                                lock (_reservePool) { _reservePool.Remove(cfgStr); }
                                return null;
                            }
                            return cfgStr;
                        });
                        var activeResults = await Task.WhenAll(activeTasks);
                        var workingActive = activeResults.Where(x => x != null).ToList();
                        int needed = Math.Max(2 - workingActive.Count, 0);
                        if (!CrimsonX.Services.CustomConfigSelection.AutoActive(_cfg) && _customOutboundJsons.Count > 0)
                            needed = 0;
                        CrimsonX.Services.SimpleLogger.Log($"[RefreshTimer] Watchdog finished. {workingActive.Count} passed. Replacements needed: {needed}");
                        if (needed > 0)
                        {
                            CrimsonX.Services.SimpleLogger.Log($"[RefreshTimer] Initiating 5-by-5 batch test to find {needed} replacements...");
                            int targetPassedCount = (needed == 1) ? 4 : 5;
                            var candidatesToTest = new List<string>();
                            lock (_reservePool)
                            {
                                foreach (var c in _reservePool.Where(x => !workingActive.Contains(x)))
                                    candidatesToTest.Add(c);
                            }
                            while (_untestedConfigs.TryDequeue(out string c))
                            {
                                candidatesToTest.Add(c);
                            }
                            var configsToTest = new Queue<string>(ShuffledDistinct(candidatesToTest));
                            var passedConfigs = new List<ConfigTestResult>();
                            var testingTasks = new List<Task<ConfigTestResult>>();
                            while (passedConfigs.Count < targetPassedCount && configsToTest.TryDequeue(out string cfg))
                            {
                                ct.ThrowIfCancellationRequested();
                                testingTasks.Add(Task.Run(
                                    () => ConfigTester.TestConfigAsync(cfg, _cfg, ct, isWatchdog: true, fetchGeo: true, verifyFlow: true, logEachFlowPass: false), ct));
                                if (testingTasks.Count >= 5 || configsToTest.Count == 0)
                                {
                                    var results = await Task.WhenAll(testingTasks);
                                    testingTasks.Clear();
                                    foreach (var r in results)
                                    {
                                        if (r.Success && r.UdpOk && r.Flowed)
                                        {
                                            if (!IsConfigAllowed(r)) continue;
                                            passedConfigs.Add(r);
                                        }
                                        else
                                        {
                                            string badLink = !string.IsNullOrWhiteSpace(r.OutboundJson) ? r.OutboundJson : (r.Link ?? "");
                                            if (badLink.Length > 0)
                                            {
                                                CrimsonX.Services.ConfigCache.RemoveFromCache(GetAppPath(@"Data\cache\cache.bin"), badLink);
                                                lock (_reservePool) { _reservePool.Remove(badLink); }
                                            }
                                        }
                                    }
                                    if (passedConfigs.Count >= targetPassedCount) break;
                                }
                            }
                            while (configsToTest.TryDequeue(out string c))
                            {
                                _untestedConfigs.Enqueue(c);
                            }
                            if (passedConfigs.Count > 0)
                            {
                                var batchSpeeds = await ConfigTester.SpeedBatchAsync(
                                    passedConfigs.Select(c => c.OutboundJson).ToList(), _cfg, ct);
                                for (int i = 0; i < passedConfigs.Count && i < batchSpeeds.Length; i++)
                                {
                                    ConfigTester.ApplySpeedResult(passedConfigs[i], batchSpeeds[i]);
                                }
                                var speedTestedConfigs = ConfigTester.RankVerifiedConfigs(passedConfigs);
                                var replacements = speedTestedConfigs.Take(needed).Select(x => x.OutboundJson).ToList();
                                if (replacements.Count == 0)
                                {
                                    CrimsonX.Services.SimpleLogger.Log(
                                        $"[RefreshTimer] No flow-verified replacement was found; keeping the current {workingActive.Count} active config(s).");
                                }
                                else
                                {
                                    if (replacements.Count < needed)
                                    {
                                        CrimsonX.Services.SimpleLogger.Log(
                                            $"[RefreshTimer] Only {replacements.Count} of {needed} flow-verified replacement(s) were found; " +
                                            "swapping the available ones.");
                                    }
                                    var finalNewOutbounds = new List<string>(workingActive);
                                    finalNewOutbounds.AddRange(replacements);
                                    await XrayPipelineManager.SwapOutboundsAsync(finalNewOutbounds, _cfg, _cfg.XrayDir);
                                    lock (_reservePool)
                                    {
                                        foreach (var unused in speedTestedConfigs.Skip(replacements.Count))
                                        {
                                            if (!_reservePool.Contains(unused.OutboundJson))
                                                _reservePool.Add(unused.OutboundJson);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex)
                    {
                        CrimsonX.Services.SimpleLogger.Log($"[RefreshTimer] Watchdog swap error: {ex.Message}");
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log($"[RefreshTimer] Fatal error: {ex.Message}");
            }
        }
    }
}
