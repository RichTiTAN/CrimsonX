/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public static class CustomConfigPinger
    {
        public static async Task<ConfigTestResult> ProbeAsync(string raw, AppConfig cfg, string adapterName, string adapterIp, CancellationToken ct, bool useConfiguredAdapter = true)
        {
            string text = (raw ?? "").Trim();
            if (text.Length == 0 || cfg == null) return new ConfigTestResult { Link = raw ?? "" };
            if (useConfiguredAdapter && string.IsNullOrWhiteSpace(adapterName) && string.IsNullOrWhiteSpace(adapterIp))
                (adapterName, adapterIp) = XrayConfigWriter.ProbeAdapter(cfg);
            string bindIp = !string.IsNullOrWhiteSpace(adapterIp)
                ? adapterIp.Trim()
                : useConfiguredAdapter ? XrayConfigWriter.ProbeSendThrough(cfg) : "";
            bool tunnelRead = TunnelConfigParser.TryParse(text, out var tunnel) && tunnel != null;
            if (tunnelRead && tunnel.RequiresAwg)
                return await AwgConfigTester.TestAsync(tunnel, cfg, adapterName, adapterIp, ct).ConfigureAwait(false);
            if (tunnelRead && TunnelTcpProbe.IsTcpProbeKind(tunnel))
            {
                var tcp = await Task.Run(() => TunnelTcpProbe.Probe(tunnel, bindIp, TunnelTcpProbe.DefaultTimeoutMs), ct).ConfigureAwait(false);
                string route = TunnelTcpProbe.RouteText(bindIp);
                if (tcp.Ok)
                {
                    return new ConfigTestResult { Link = text, Success = true, Ping = tcp.Ms };
                }
                bool tunnelActive = XrayPipelineManager.ActiveOutbounds.Count > 0;
                string hint = tunnelActive ? " (a session is up, so the probe may be captured by the active tunnel)" : "";
                return new ConfigTestResult { Link = text, Success = false, TimedOut = tcp.TimedOut };
            }
            if (ConfigConverter.TryXrayChain(text, out var chainHops, out _, out _) && chainHops.Count > 1)
            {
                string chainDoc = ApplyBindAddress(ConfigConverter.BuildXrayChain(chainHops), bindIp);
                var chainResult = await ConfigTester.TestTcpOnlyAsync(chainDoc, cfg, ct, bindIp, probeAttempts: 1, useConfiguredAdapter: useConfiguredAdapter).ConfigureAwait(false);
                chainResult.Link = text;
                return chainResult;
            }
            string xrayJson = XrayDocumentFor(text);
            if (xrayJson.Length > 0)
            {
                var xrayResult = await ConfigTester.TestTcpOnlyAsync(ApplyBindAddress(xrayJson, bindIp), cfg, ct, bindIp, probeAttempts: 1, useConfiguredAdapter: useConfiguredAdapter).ConfigureAwait(false);
                xrayResult.Link = text;
                if (xrayResult.Success) return xrayResult;
                if (xrayResult.Kind == ConfigPingKind.Slow) return xrayResult;
                if (tunnelRead && TunnelTcpProbe.IsWireGuard(tunnel))
                    return await TcpFallbackAsync(tunnel, xrayResult, bindIp, ct).ConfigureAwait(false);
                if (ConfigConverter.TrySingboxOutbound(text, out string sbOutbound, out _, out _) && sbOutbound.Length > 0)
                {
                    var sbResult = await SingboxConfigTester.TestOutboundAsync(sbOutbound, cfg, adapterName, adapterIp, ct).ConfigureAwait(false);
                    if (sbResult.Success)
                    {
                        sbResult.Reason = xrayResult.Reason;
                        return sbResult;
                    }
                    xrayResult.Reason = xrayResult.Reason.Length > 0 ? xrayResult.Reason : sbResult.Reason;
                    return xrayResult;
                }
                return xrayResult;
            }
            return await SingboxConfigTester.TestAsync(text, cfg, adapterName, adapterIp, ct).ConfigureAwait(false);
        }

        public static string XrayDocumentFor(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length == 0) return "";
            if (ConfigConverter.IsXrayOutbound(value)) return value;
            string fromLink = LinkDocument(value);
            bool singboxReads = ConfigConverter.TryConvert(value, out string converted, out _, out _);
            if (fromLink.Length > 0 && (!singboxReads || CarriesFinalMask(fromLink))) return fromLink;
            return singboxReads ? converted : "";
        }

        private static string LinkDocument(string value)
            => value.StartsWith("{", StringComparison.Ordinal)
                ? ""
                : XrayLinkParser.TryParseCustomConfig(value, out string doc) ? doc : "";

        private static bool CarriesFinalMask(string xrayDoc)
        {
            try
            {
                var outbound = JObject.Parse(xrayDoc)["outbounds"]?[0] as JObject;
                return FinalMask.FromStream(outbound?["streamSettings"] as JObject) != null;
            }
            catch { return false; }
        }

        private static async Task<ConfigTestResult> TcpFallbackAsync(TunnelParseResult tunnel, ConfigTestResult xrayResult, string bindIp, CancellationToken ct)
        {
            var tcp = await Task.Run(() => TunnelTcpProbe.Probe(tunnel, bindIp, TunnelTcpProbe.DefaultTimeoutMs), ct).ConfigureAwait(false);
            string route = TunnelTcpProbe.RouteText(bindIp);
            if (tcp.Ok)
            {
                return new ConfigTestResult
                {
                    Link = tunnel.Raw, Success = true, Ping = tcp.Ms,
                    Kind = ConfigPingKind.Ok, IsTcpPing = true, Reason = xrayResult.Reason
                };
            }
            return new ConfigTestResult
            {
                Link = tunnel.Raw,
                Success = false,
                TimedOut = tcp.TimedOut || xrayResult.TimedOut,
                Kind = tcp.TimedOut || xrayResult.TimedOut ? ConfigPingKind.TimedOut : ConfigPingKind.Rejected,
                Reason = xrayResult.Reason.Length > 0 ? xrayResult.Reason : tcp.Error,
                EngineLog = xrayResult.EngineLog,
                IsTcpPing = true
            };
        }

        private static string ApplyBindAddress(string xrayJson, string bindIp)
        {
            if (string.IsNullOrWhiteSpace(bindIp)) return xrayJson;
            try
            {
                var root = JObject.Parse(xrayJson);
                var list = root["outbounds"] as JArray;
                var outbound = list?.OfType<JObject>().LastOrDefault();
                if (outbound == null || XrayLinkParser.IsLocalOutbound(outbound)) return xrayJson;
                AdapterBindings.ApplyXrayBinding(outbound, AdapterBindings.ResolveFromIp(bindIp));
                return root.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch
            {
                return xrayJson;
            }
        }
    }
}
