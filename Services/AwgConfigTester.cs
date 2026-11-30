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
    public static class AwgConfigTester
    {
        public static async Task<ConfigTestResult> TestAsync(TunnelParseResult tunnel, AppConfig cfg, string adapterName, string adapterIp, CancellationToken ct)
        {
            var res = new ConfigTestResult { Link = tunnel?.Raw ?? "" };
            if (tunnel == null || tunnel.Endpoint == null)
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "this is not an AmneziaWG config";
                return res;
            }
            string sbDir = cfg?.SbDir ?? "";
            if (sbDir.Length == 0)
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "sing-box's folder is not set";
                return res;
            }
            string engine = TunnelEngine.EngineExe(cfg, true, sbDir);
            if (string.IsNullOrWhiteSpace(engine) || !File.Exists(engine))
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "the AmneziaWG engine (amnezia-box.exe) is not installed";
                return res;
            }
            return await EngineProbe.RunAsync(res.Link, sbDir, engine, "amnezia-box",
                port => BuildProbeConfig(tunnel, adapterName, adapterIp, port), ct).ConfigureAwait(false);
        }

        internal static JObject BuildProbeConfig(TunnelParseResult tunnel, string adapterName, string adapterIp, int listenPort)
        {
            var endpoint = (JObject)tunnel.Endpoint.DeepClone();
            endpoint.Remove("detour");
            TunnelHostRepair.Apply(endpoint, TunnelResolver.SourceFor(adapterName, adapterIp));
            TunnelConfigParser.WithTag(endpoint, "awg", adapterName, adapterIp);
            return new JObject
            {
                ["log"] = new JObject { ["level"] = "fatal", ["timestamp"] = false },
                ["dns"] = new JObject
                {
                    ["servers"] = new JArray
                    {
                        new JObject { ["type"] = "udp", ["tag"] = "dns-direct", ["server"] = "8.8.8.8" }
                    },
                    ["strategy"] = "prefer_ipv4",
                    ["final"] = "dns-direct"
                },
                ["inbounds"] = new JArray
                {
                    new JObject { ["type"] = "mixed", ["tag"] = "in", ["listen"] = "127.0.0.1", ["listen_port"] = listenPort }
                },
                ["endpoints"] = new JArray { endpoint },
                ["outbounds"] = new JArray
                {
                    new JObject { ["type"] = "direct", ["tag"] = "direct" }
                },
                ["route"] = new JObject
                {
                    ["rules"] = new JArray
                    {
                        new JObject { ["inbound"] = new JArray("in"), ["action"] = "route", ["outbound"] = "awg" }
                    },
                    ["final"] = "direct",
                    ["default_domain_resolver"] = new JObject { ["server"] = "dns-direct" }
                }
            };
        }
    }
}
