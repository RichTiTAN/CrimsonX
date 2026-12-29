/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Linq;
using CrimsonX.Models;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public sealed class DpiRelayPlan
    {
        public int MaxChunks { get; init; }
        public int MaxSplits { get; init; }
        public int DelayMs { get; init; }
        public bool SplitServerName { get; init; } = true;
    }

    public static class DpiBypass
    {
        public const string Light = "light";

        public const string Balanced = "balanced";

        public const string Strong = "strong";

        public const string Turn = "turn";

        public static readonly string[] Presets = { Light, Balanced, Strong, Turn };

        private const string MaskKey = "finalmask";

        private const string WarpHopPrefix = "cx-warp-";

        public static string NormalizePreset(string preset)
        {
            switch ((preset ?? "").Trim().ToLowerInvariant())
            {
                case Light: return Light;
                case Strong: return Strong;
                case Turn: return Turn;
                default: return Balanced;
            }
        }

        public static bool Enabled(AppConfig config) => config != null && config.EnableDpiBypass;

        public static bool TurnReady(AppConfig? config)
        {
            string username = (config?.TurnUsername ?? "").Trim();
            string password = (config?.TurnPassword ?? "").Trim();
            if (username.Length == 0 || password.Length == 0) return false;
            foreach (string entry in (config?.TurnServers ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Trim().Length > 0) return true;
            }
            return false;
        }

        public static string FallbackPreset(AppConfig? config)
        {
            string preset = NormalizePreset(config?.DpiBypassFallbackPreset);
            return preset == Turn ? Balanced : preset;
        }

        public static string Preset(AppConfig? config)
        {
            string preset = NormalizePreset(config?.DpiBypassPreset);
            if (preset == Turn && !TurnReady(config)) return FallbackPreset(config);
            return preset;
        }

        public static bool IsStrongPreset(string? preset)
            => string.Equals(NormalizePreset(preset ?? ""), Strong, StringComparison.Ordinal);

        private static bool IsWarpHop(string? tag)
            => !string.IsNullOrEmpty(tag) && tag!.Trim().StartsWith(WarpHopPrefix, StringComparison.Ordinal);

        public static bool ApplyToXrayOutbound(JObject outbound, AppConfig config)
        {
            if (!Enabled(config)) return false;
            if (FinalMask.FromStream(outbound) != null) return false;
            if (outbound["streamSettings"] is not JObject stream) return false;
            if (IsWarpHop(stream["sockopt"]?["dialerProxy"]?.ToString())) return false;
            string preset = Preset(config);
            if (preset == Turn)
            {
                if (!XrayCarriesUdp(outbound)) return false;
                var turn = TurnMask(config);
                if (turn == null) return false;
                stream[MaskKey] = turn;
                return true;
            }
            if (!XrayCarriesTls(outbound)) return false;
            stream[MaskKey] = XrayMask(preset);
            return true;
        }

        public static string ApplyToXrayDocumentText(string document, AppConfig config)
        {
            if (!Enabled(config) || string.IsNullOrWhiteSpace(document)) return document ?? "";
            try
            {
                var root = JObject.Parse(document);
                if (root["outbounds"] is not JArray outbounds) return document;
                var localHops = new HashSet<string>(StringComparer.Ordinal);
                foreach (var outbound in outbounds.OfType<JObject>())
                {
                    if (XrayLinkParser.IsLocalOutbound(outbound))
                        localHops.Add(outbound["tag"]?.ToString() ?? "");
                }
                int applied = 0;
                foreach (var outbound in outbounds.OfType<JObject>())
                {
                    string dialer = outbound["streamSettings"]?["sockopt"]?["dialerProxy"]?.ToString() ?? "";
                    if (dialer.Length > 0 && localHops.Contains(dialer)) continue;
                    if (ApplyToXrayOutbound(outbound, config)) applied++;
                }
                return applied == 0 ? document : root.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch
            {
                return document;
            }
        }

        public static bool XrayCarriesTls(JObject outbound)
        {
            if (outbound == null) return false;
            if (XrayLinkParser.IsLocalOutbound(outbound)) return false;
            string protocol = (outbound["protocol"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (protocol == "freedom" || protocol == "blackhole" || protocol == "block" || protocol == "dns") return false;
            if (outbound["streamSettings"] is not JObject stream) return false;
            string security = (stream["security"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (security != "tls" && security != "reality" && security != "xtls") return false;
            string method = StreamProfile.Normalize(StreamSettings.MethodOf(stream));
            if (method == "kcp" || method == "hysteria" || method == "masque") return false;
            if (method == "xhttp" || method == "xdrive")
            {
                if (StreamSettings.AlpnOf(stream).Any(alpn => alpn.IndexOf("h3", StringComparison.OrdinalIgnoreCase) >= 0))
                    return false;
            }
            return true;
        }

        public static bool XrayCarriesUdp(JObject outbound)
        {
            if (outbound == null) return false;
            if (XrayLinkParser.IsLocalOutbound(outbound)) return false;
            string protocol = (outbound["protocol"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (protocol == "freedom" || protocol == "blackhole" || protocol == "block" || protocol == "dns") return false;
            if (outbound["streamSettings"] is not JObject stream) return false;
            return StreamProfile.FromStream(stream).Carrier == LinkCarrier.UdpLike;
        }

        internal static JObject XrayMask(string preset)
        {
            var tcp = new JArray(FragmentMask(NormalizePreset(preset)));
            return new JObject { ["tcp"] = tcp };
        }

        internal static JObject TurnMask(AppConfig config)
        {
            if (!TurnReady(config)) return null;
            string username = (config?.TurnUsername ?? "").Trim();
            string password = (config?.TurnPassword ?? "").Trim();
            var servers = new JArray();
            foreach (string entry in (config?.TurnServers ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string server = entry.Trim();
                if (server.Length == 0) continue;
                servers.Add(new JObject
                {
                    ["server"] = server,
                    ["username"] = username,
                    ["password"] = password
                });
            }
            if (servers.Count == 0) return null;
            return new JObject
            {
                ["udp"] = new JArray(new JObject
                {
                    ["type"] = "turn",
                    ["settings"] = new JObject { ["servers"] = servers }
                })
            };
        }

        private static JObject FragmentMask(string preset)
        {
            string[] lengths;
            string[] delays;
            string maxSplit;
            switch (preset)
            {
                case Light:
                    lengths = new[] { "1-3" };
                    delays = new[] { "0-1" };
                    maxSplit = "2-4";
                    break;
                case Strong:
                    lengths = new[] { "1-3", "6-8", "10-20" };
                    delays = new[] { "2-5" };
                    maxSplit = "6-12";
                    break;
                default:
                    lengths = new[] { "1-3", "6-8" };
                    delays = new[] { "1-2" };
                    maxSplit = "4-8";
                    break;
            }
            return new JObject
            {
                ["type"] = "fragment",
                ["settings"] = new JObject
                {
                    ["packets"] = "tlshello",
                    ["lengths"] = new JArray(lengths),
                    ["delays"] = new JArray(delays),
                    ["maxSplit"] = maxSplit
                }
            };
        }

        public static int ApplyToSingboxDocument(JObject document, AppConfig config)
        {
            if (document == null || !Enabled(config)) return 0;
            int applied = 0;
            if (document["outbounds"] is JArray outbounds)
            {
                var localHops = new HashSet<string>(StringComparer.Ordinal);
                foreach (var outbound in outbounds.OfType<JObject>())
                {
                    if (IsLocalSingboxHop(outbound))
                        localHops.Add(outbound["tag"]?.ToString() ?? "");
                }
                foreach (var outbound in outbounds.OfType<JObject>())
                {
                    string detour = outbound["detour"]?.ToString() ?? "";
                    if (detour.Length > 0 && localHops.Contains(detour)) continue;
                    if (ApplyToSingboxOutbound(outbound, config)) applied++;
                }
            }
            return applied;
        }

        private static bool IsLocalSingboxHop(JObject outbound)
        {
            if (outbound == null) return false;
            if (!string.Equals(outbound["type"]?.ToString() ?? "", "socks", StringComparison.OrdinalIgnoreCase)) return false;
            string server = (outbound["server"]?.ToString() ?? "").Trim();
            return server == "127.0.0.1" || server == "localhost" || server == "::1";
        }

        public static bool ApplyToSingboxOutbound(JObject outbound, AppConfig config)
        {
            if (outbound == null || !Enabled(config)) return false;
            if (IsWarpHop(outbound["detour"]?.ToString())) return false;
            string type = (outbound["type"]?.ToString() ?? "").Trim().ToLowerInvariant();
            switch (type)
            {
                case "":
                case "direct":
                case "block":
                case "dns":
                case "selector":
                case "urltest":
                case "wireguard":
                case "awg":
                case "openvpn-client":
                case "hysteria":
                case "hysteria2":
                case "tuic":
                    return false;
            }
            if (outbound["tls"] is not JObject tls) return false;
            if (tls["enabled"] != null && !tls["enabled"]!.ToObject<bool>()) return false;
            if (tls["fragment"] != null || tls["record_fragment"] != null) return false;
            ApplySingboxTls(tls, Preset(config));
            return true;
        }

        internal static void ApplySingboxTls(JObject tls, string preset)
        {
            if (tls == null) return;
            switch (NormalizePreset(preset))
            {
                case Light:
                    tls["record_fragment"] = true;
                    break;
                case Strong:
                    tls["fragment"] = true;
                    tls["record_fragment"] = true;
                    tls["fragment_fallback_delay"] = "500ms";
                    break;
                default:
                    tls["fragment"] = true;
                    tls["fragment_fallback_delay"] = "300ms";
                    break;
            }
        }

        public static DpiRelayPlan RelayPlan(string preset)
        {
            switch (NormalizePreset(preset))
            {
                case Light:
                    return new DpiRelayPlan { MaxChunks = 2, MaxSplits = 1, DelayMs = 0 };
                case Strong:
                    return new DpiRelayPlan { MaxChunks = 12, MaxSplits = 6, DelayMs = 2 };
                default:
                    return new DpiRelayPlan { MaxChunks = 6, MaxSplits = 3, DelayMs = 1 };
            }
        }
    }
}
