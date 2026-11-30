/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public static class SingboxConfigTester
    {
        public static async Task<ConfigTestResult> TestAsync(string raw, AppConfig cfg, string adapterName, string adapterIp, CancellationToken ct)
        {
            var res = new ConfigTestResult { Link = raw };
            if (string.IsNullOrWhiteSpace(raw)) { res.Kind = ConfigPingKind.Rejected; res.Reason = "no config to probe"; return res; }
            string sbDir = cfg?.SbDir ?? "";
            if (sbDir.Length == 0) { res.Kind = ConfigPingKind.Rejected; res.Reason = "sing-box's folder is not set"; return res; }
            if (TunnelConfigParser.TryParse(raw, out var openVpn) && TunnelTcpProbe.IsOpenVpn(openVpn))
            {
                var tcp = await Task.Run(() => TunnelTcpProbe.Probe(openVpn, adapterIp, TunnelTcpProbe.DefaultTimeoutMs));
                string route = TunnelTcpProbe.RouteText(adapterIp);
                bool tunnelActive = XrayPipelineManager.ActiveOutbounds.Count > 0;
                if (tcp.Ok)
                {
                    return new ConfigTestResult
                    {
                        Link = raw, Success = true, Ping = tcp.Ms,
                        Kind = ConfigPingKind.Ok, IsTcpPing = true
                    };
                }
                string hint = tunnelActive ? " (a session is up, so the probe may be captured by the active tunnel)" : "";
                return new ConfigTestResult
                {
                    Link = raw, Success = false, TimedOut = tcp.TimedOut,
                    Kind = tcp.TimedOut ? ConfigPingKind.TimedOut : ConfigPingKind.Rejected,
                    Reason = tcp.Error, IsTcpPing = true
                };
            }
            if (!SingboxLinkParser.TryParseLink(raw, out string outboundJson, out _))
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "this link could not be read as a sing-box outbound";
                return res;
            }
            res.OutboundJson = outboundJson;
            return await RunOutboundProbeAsync(cfg, outboundJson, raw, sbDir, adapterName, adapterIp, ct).ConfigureAwait(false);
        }

        public static async Task<ConfigTestResult> TestOutboundAsync(string singboxOutboundJson, AppConfig cfg, string adapterName, string adapterIp, CancellationToken ct)
        {
            var res = new ConfigTestResult { Link = singboxOutboundJson };
            if (string.IsNullOrWhiteSpace(singboxOutboundJson))
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "no outbound to probe";
                return res;
            }
            string sbDir = cfg?.SbDir ?? "";
            if (sbDir.Length == 0)
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "sing-box's folder is not set";
                return res;
            }
            return await RunOutboundProbeAsync(cfg, singboxOutboundJson, singboxOutboundJson, sbDir, adapterName, adapterIp, ct).ConfigureAwait(false);
        }

        private static async Task<ConfigTestResult> RunOutboundProbeAsync(AppConfig cfg, string outboundJson, string link, string sbDir, string adapterName, string adapterIp, CancellationToken ct)
        {
            ConfigTestResult res;
            try
            {
                var outbound = SingboxLinkParser.WithTagAndDial(
                    JObject.Parse(outboundJson), "proxy", adapterName, adapterIp);
                DpiBypass.ApplyToSingboxOutbound(outbound, cfg);
                string exe = MainWindow.Instance?.GetAppPath(@"Data\sing_box\sing-box.exe")
                          ?? Path.Combine(sbDir, "sing-box.exe");
                res = await EngineProbe.RunAsync(
                    link, sbDir, exe, "sing-box", port => BuildProbeConfig(outbound, port), ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                res = new ConfigTestResult { Link = link, Kind = ConfigPingKind.Rejected, Reason = ex.Message };
            }
            res.OutboundJson = outboundJson;
            return res;
        }

        private static JObject BuildProbeConfig(JObject outbound, int port)
        {
            return new JObject
            {
                ["log"] = new JObject { ["level"] = "fatal" },
                ["dns"] = new JObject
                {
                    ["servers"] = new JArray
                    {
                        new JObject { ["tag"] = "dns_direct", ["type"] = "udp", ["server"] = "8.8.8.8" }
                    },
                    ["strategy"] = "prefer_ipv4"
                },
                ["inbounds"] = new JArray
                {
                    new JObject { ["type"] = "mixed", ["tag"] = "in", ["listen"] = "127.0.0.1", ["listen_port"] = port }
                },
                ["outbounds"] = new JArray
                {
                    outbound,
                    new JObject { ["type"] = "direct", ["tag"] = "direct" }
                },
                ["route"] = new JObject
                {
                    ["rules"] = new JArray { new JObject { ["action"] = "sniff" } },
                    ["final"] = "proxy",
                    ["default_domain_resolver"] = new JObject { ["server"] = "dns_direct" }
                }
            };
        }

    }
}
