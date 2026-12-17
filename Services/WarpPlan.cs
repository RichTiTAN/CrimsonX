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

namespace CrimsonX.Services
{
    public static class WarpProtocols
    {
        public const string MasqueH2 = "masque-h2";
        public const string MasqueH3 = "masque-h3";
        public const string Wg = "wg";
        public const string Gool = "gool";
        public const string GoolClassic = "gool-classic";
        public const string Mim = "mim";

        public static readonly string[] All = { MasqueH2, MasqueH3, Wg, Gool, GoolClassic, Mim };

        public const string DefaultSni = "chatgpt.com";

        public const string UsqueDefaultSni = "chatgpt.com";

        public static readonly string[] Families = { "v4", "v6", "dual" };

        public const string DefaultFamily = "dual";

        public static string NormaliseFamily(string? value)
        {
            string text = (value ?? "").Trim().ToLowerInvariant();
            if (string.Equals(text, "v4", StringComparison.Ordinal)) return "v4";
            if (string.Equals(text, "v6", StringComparison.Ordinal)) return "v6";
            if (string.Equals(text, "dual", StringComparison.Ordinal)) return "dual";
            return DefaultFamily;
        }

        public static string ResolveFamily(AppConfig? config)
            => config?.WarpFamilyChosen == true ? NormaliseFamily(config.WarpFamily) : DefaultFamily;

        public static bool UsesMasque(string? value)
        {
            string protocol = Normalise(value);
            return string.Equals(protocol, MasqueH2, StringComparison.Ordinal)
                || string.Equals(protocol, MasqueH3, StringComparison.Ordinal)
                || string.Equals(protocol, Mim, StringComparison.Ordinal);
        }

        public static bool IsValidSni(string? value)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0 || text.Length > 253) return false;
            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c) || c == '.' || c == '-') continue;
                return false;
            }
            return true;
        }

        public static string ResolveSni(AppConfig? config, string? engine = null)
        {
            string custom = (config?.WarpSni ?? "").Trim();
            if (config?.WarpSniCustom == true && IsValidSni(custom)) return custom;
            return WarpEngines.UsesUsque(engine ?? WarpEngines.Resolve(config)) ? UsqueDefaultSni : DefaultSni;
        }

        public static string Normalise(string? value)
        {
            string text = (value ?? "").Trim().ToLowerInvariant();
            foreach (string protocol in All)
            {
                if (string.Equals(protocol, text, StringComparison.Ordinal)) return protocol;
            }
            return MasqueH2;
        }

        public static string ForEngine(string? protocol, string? engine)
        {
            string value = Normalise(protocol);
            if (!WarpEngines.UsesUsque(engine)) return value;
            return string.Equals(value, MasqueH3, StringComparison.Ordinal) ? MasqueH3 : MasqueH2;
        }

        public static List<string> Args(string? value)
        {
            switch (Normalise(value))
            {
                case MasqueH3: return new List<string> { "--masque", "--h3" };
                case Wg: return new List<string> { "--wg" };
                case Gool: return new List<string> { "--gool" };
                case GoolClassic: return new List<string> { "--gool-classic" };
                case Mim: return new List<string> { "--mim" };
                default: return new List<string> { "--masque", "--h2" };
            }
        }
    }

    public static class WarpEngines
    {
        public const string Aether = "aether";
        public const string Usque = "usque";

        public static readonly string[] All = { Aether, Usque };

        public static string Normalise(string? value)
        {
            string text = (value ?? "").Trim().ToLowerInvariant();
            foreach (string engine in All)
            {
                if (string.Equals(engine, text, StringComparison.Ordinal)) return engine;
            }
            return Usque;
        }

        public static string Resolve(AppConfig? config)
            => config?.WarpEngineChosen == true ? Normalise(config.WarpEngine) : Usque;

        public static bool UsesUsque(string? value) => string.Equals(Normalise(value), Usque, StringComparison.Ordinal);

        public static string Label(string? value) => UsesUsque(value) ? Usque : Aether;
    }

    public sealed class WarpEndpoint
    {
        public string Tag { get; init; } = "";

        public string AdapterName { get; init; } = "";

        public string AdapterIp { get; init; } = "";

        public string AdapterIp4 { get; init; } = "";

        public string AdapterIp6 { get; init; } = "";

        public string Family { get; init; } = "v4";

        public string Sni { get; init; } = "";

        public int MasqueConnections { get; init; } = 1;

        public string InstanceKey { get; init; } = "default";

        public int SocksPort { get; set; }

        public int ShimPort { get; set; }

        public int ObfuscationPort { get; set; }

        public bool FragmentTls { get; set; }

        public string AetherOpener { get; set; } = "";

        public string DpiPreset { get; set; } = DpiBypass.Balanced;

        public string InstanceDir { get; set; } = "";

        public bool Started { get; set; }

        public bool IsDefault => AdapterIp.Length == 0;

        public string SocksHostPort => "127.0.0.1:" + SocksPort;

        public string ProxyUrl => "socks5://127.0.0.1:" + SocksPort;

        public string UpstreamUrl => ShimPort > 0 ? "socks5://127.0.0.1:" + ShimPort : "";

        public string Key => IsDefault ? "default" : AdapterIp + "|" + AdapterName;
    }

    public sealed class WarpPlan
    {
        public bool Active { get; init; }

        public string Engine { get; init; } = WarpEngines.Usque;

        public string Protocol { get; init; } = WarpProtocols.MasqueH2;

        public string Family { get; init; } = "v4";

        public string Sni { get; init; } = WarpProtocols.DefaultSni;

        public int MasqueConnections { get; init; } = 1;

        public List<WarpEndpoint> Endpoints { get; } = new();

        public List<WarpEndpoint> Copies { get; } = new();

        public List<WarpEndpoint> ConfigEndpoints { get; } = new();

        public List<WarpEndpoint> StartNow { get; } = new();

        public Dictionary<int, WarpEndpoint> Slots { get; } = new();

        public Dictionary<string, WarpEndpoint> Nodes { get; } = new(StringComparer.Ordinal);

        public WarpEndpoint? Default { get; set; }

        public string FallbackReason { get; set; } = "";

        public bool LoadBalanced => Copies.Count > 1;

        public WarpEndpoint? ForSlot(int slot)
            => Slots.TryGetValue(slot, out var endpoint) ? endpoint : null;

        public WarpEndpoint? ForAdapter(string? name, string? ip)
        {
            string address = (ip ?? "").Trim();
            if (address.Length == 0) return null;
            string adapter = (name ?? "").Trim();
            foreach (var endpoint in Endpoints)
            {
                if (!string.Equals(endpoint.AdapterIp, address, StringComparison.OrdinalIgnoreCase)) continue;
                if (adapter.Length == 0 || string.Equals(endpoint.AdapterName, adapter, StringComparison.OrdinalIgnoreCase))
                    return endpoint;
            }
            return null;
        }

        public string? TagForNode(string? json)
            => !string.IsNullOrWhiteSpace(json) && Nodes.TryGetValue(json!, out var endpoint) ? endpoint.Tag : null;

        public void RememberNode(string? json, WarpEndpoint? endpoint)
        {
            if (endpoint != null && !string.IsNullOrWhiteSpace(json)) Nodes[json!] = endpoint;
        }

        public static string Slug(string? text)
        {
            var builder = new System.Text.StringBuilder();
            foreach (char c in (text ?? "").Trim())
            {
                if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
                else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
            }
            string value = builder.ToString().Trim('-');
            return value.Length == 0 ? "default" : value;
        }
    }

    public static class WarpPlanBuilder
    {
        public static WarpPlan Build(
            AppConfig? config,
            Func<string, bool>? isAvailable = null,
            Func<string, string, AdapterBinding>? resolveAdapter = null)
        {
            string engine = WarpEngines.Resolve(config);
            string protocol = WarpProtocols.ForEngine(config?.WarpProtocol, engine);
            string family = WarpProtocols.ResolveFamily(config);
            string sni = WarpProtocols.ResolveSni(config, engine);
            int connections = Math.Clamp(config?.WarpConnections ?? 1, 1, 8);
            if (config == null || !config.EnableWarp)
                return new WarpPlan { Active = false, Engine = engine, Protocol = protocol, Family = family, Sni = sni, MasqueConnections = connections };

            var plan = new WarpPlan { Active = true, Engine = engine, Protocol = protocol, Family = family, Sni = sni, MasqueConnections = connections };
            var check = isAvailable ?? AdapterBindings.IsAddressAvailable;
            var resolve = resolveAdapter ?? AdapterBindings.Resolve;
            var byKey = new Dictionary<string, WarpEndpoint>(StringComparer.OrdinalIgnoreCase);
            int next = 0;

            WarpEndpoint NewDefault(string tag, string instanceKey)
            {
                var endpoint = new WarpEndpoint
                {
                    Tag = tag,
                    Family = family,
                    Sni = sni,
                    MasqueConnections = connections,
                    InstanceKey = instanceKey
                };
                plan.Endpoints.Add(endpoint);
                return endpoint;
            }

            WarpEndpoint DefaultEndpoint()
            {
                if (byKey.TryGetValue("default", out var hit)) return hit;
                var endpoint = NewDefault("cx-warp-default", "default");
                byKey["default"] = endpoint;
                return endpoint;
            }

            (string primary, string v4, string v6, string endpointFamily) PickAddress(AdapterBinding binding)
            {
                bool has4 = binding.Ipv4.Length > 0;
                bool has6 = binding.Ipv6.Length > 0;
                string v4 = has4 ? binding.Ipv4 : "";
                string v6 = has6 ? binding.Ipv6 : "";
                if (family == "v6")
                {
                    if (has6) return (v6, v4, v6, "v6");
                    if (has4) plan.FallbackReason = "family";
                    return (v4, v4, v6, has4 ? "dual" : "v6");
                }
                if (family == "v4")
                    return has4 ? (v4, v4, v6, "v4") : (v6, v4, v6, "v6");
                if (has4 && has6) return (v4, v4, v6, "dual");
                return has4 ? (v4, v4, v6, "v4") : (v6, v4, v6, "v6");
            }

            WarpEndpoint AdapterEndpoint(string tag, AdapterBinding binding, string instanceKey, bool dedupe = true)
            {
                var picked = PickAddress(binding);
                string ip = picked.primary;
                string name = (binding.Name ?? "").Trim();
                if (ip.Length == 0 || string.Equals(name, TunProfile.InterfaceName, StringComparison.OrdinalIgnoreCase))
                    return dedupe ? DefaultEndpoint() : NewDefault(tag, instanceKey);
                string key = ip + "|" + name;
                if (dedupe && byKey.TryGetValue(key, out var hit)) return hit;
                var endpoint = new WarpEndpoint
                {
                    Tag = tag,
                    AdapterName = name,
                    AdapterIp = ip,
                    AdapterIp4 = picked.v4,
                    AdapterIp6 = picked.v6,
                    Family = picked.endpointFamily,
                    Sni = sni,
                    MasqueConnections = connections,
                    InstanceKey = instanceKey
                };
                if (dedupe) byKey[key] = endpoint;
                plan.Endpoints.Add(endpoint);
                return endpoint;
            }

            if (XrayConfigWriter.UsesPerConfigAdapters(config))
            {
                foreach (int slot in new[] { 1, 2 })
                {
                    if (!CustomConfigSelection.IsSlotActive(config, slot)) continue;
                    string raw = slot == 1 ? config.CustomConfig1 : config.CustomConfig2;
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var (name, ip) = XrayConfigWriter.CustomConfigAdapter(config, slot);
                    WarpEndpoint endpoint;
                    if (ip.Length > 0 && check(ip))
                    {
                        endpoint = AdapterEndpoint(
                            "cx-warp-slot" + slot,
                            resolve(name, ip),
                            "slot" + slot,
                            dedupe: false);
                    }
                    else
                    {
                        if (ip.Length > 0) plan.FallbackReason = "adapter";
                        endpoint = NewDefault("cx-warp-slot" + slot, "slot" + slot);
                    }
                    plan.Slots[slot] = endpoint;
                    plan.StartNow.Add(endpoint);
                }
                if (plan.Slots.Count == 0)
                {
                    plan.Default = DefaultEndpoint();
                    plan.StartNow.Add(plan.Default);
                }
                else
                {
                    plan.Default = plan.Slots.Values.FirstOrDefault();
                }
                return plan;
            }

            if (config.EnableLoadBalanceAdapters)
            {
                foreach (string pick in config.LoadBalanceAdapters ?? new List<string>())
                {
                    var (name, ip) = XrayConfigWriter.SplitAdapter(pick);
                    if (ip.Length == 0 || !check(ip)) continue;
                    var binding = resolve(name, ip);
                    string address = PickAddress(binding).primary;
                    if (address.Length == 0 || string.Equals(binding.Name, TunProfile.InterfaceName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var endpoint = AdapterEndpoint("cx-warp-" + (++next), binding, "adapter-" + WarpPlan.Slug(address));
                    if (!plan.Copies.Contains(endpoint)) plan.Copies.Add(endpoint);
                }
                if (plan.Copies.Count > 0)
                {
                    plan.Default = plan.Copies[0];
                    plan.StartNow.AddRange(plan.Copies);
                    return plan;
                }
                plan.FallbackReason = "load-balance";
                plan.Default = DefaultEndpoint();
                plan.StartNow.Add(plan.Default);
                return plan;
            }

            AdapterBinding selectedBinding = AdapterBinding.Empty;
            if (config.EnableAdapterBinding && !string.IsNullOrWhiteSpace(config.SelectedAdapterIp))
            {
                string name = config.SelectedAdapterName ?? "";
                string ip = (config.SelectedAdapterIp ?? "").Trim();
                if (check(ip)) selectedBinding = resolve(name, ip);
                else plan.FallbackReason = "adapter";
            }

            for (int i = 0; i < 2; i++)
            {
                string tag = i == 0 ? "cx-warp-a" : "cx-warp-b";
                string instanceKey = i == 0 ? "config-a" : "config-b";
                var endpoint = selectedBinding.HasAny
                    ? AdapterEndpoint(tag, selectedBinding, instanceKey, dedupe: false)
                    : NewDefault(tag, instanceKey);
                plan.ConfigEndpoints.Add(endpoint);
            }
            if (selectedBinding.HasAny && plan.ConfigEndpoints.All(endpoint => endpoint.IsDefault))
                plan.FallbackReason = "adapter";
            plan.Default = plan.ConfigEndpoints[0];
            plan.StartNow.AddRange(plan.ConfigEndpoints);
            return plan;
        }
    }
}
