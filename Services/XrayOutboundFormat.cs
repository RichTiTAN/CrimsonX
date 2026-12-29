/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public static class XrayOutboundFormat
    {
        private static readonly string[] NestedProtocols = { "vless", "vmess", "trojan", "shadowsocks", "socks", "http" };

        private static readonly string[] MultiplexKeys = { "maxInnerConns", "xudpMaxInnerConns", "xudpProxyUDP443", "maxReuseTimes", "xudpMaxReuseTimes" };

        public static JObject BlockOutbound(string tag, bool httpReply)
        {
            var rule = new JObject
            {
                ["action"] = "block",
                ["logLevel"] = "none"
            };
            if (httpReply) rule["reply"] = new JObject { ["type"] = "http" };
            return new JObject
            {
                ["tag"] = tag,
                ["protocol"] = "freedom",
                ["settings"] = new JObject { ["firewall"] = new JArray(rule) }
            };
        }

        public static bool ApplyMultiplex(JObject settings, JToken source)
        {
            if (settings == null || source == null || source.Type == JTokenType.Null) return false;
            JObject map = source as JObject;
            if (map == null)
            {
                try { map = JObject.Parse(source.ToString()); }
                catch { return false; }
            }
            var multiplex = new JObject();
            for (int i = 0; i < MultiplexKeys.Length; i++)
            {
                string key = MultiplexKeys[i];
                var token = map[key];
                if (token == null || token.Type == JTokenType.Null) continue;
                if (key == "xudpProxyUDP443")
                {
                    string mode = token.ToString().Trim().ToLowerInvariant();
                    if (mode == "reject" || mode == "allow" || mode == "skip") multiplex[key] = mode;
                    continue;
                }
                if (int.TryParse(token.ToString(), out int value) && value > 0) multiplex[key] = value;
            }
            if (multiplex.Count == 0) return false;
            settings["multiplex"] = multiplex;
            return true;
        }


        public static bool IsLegacy(JObject outbound)
        {
            if (outbound == null) return false;
            if (outbound["mux"] != null) return true;
            if (IsBlock(outbound["protocol"])) return true;
            if (outbound["settings"] is not JObject settings) return false;
            if (settings["vnext"] is JArray || settings["servers"] is JArray) return true;
            return (outbound["protocol"]?.ToString() ?? "").Trim().ToLowerInvariant() == "freedom"
                && settings["finalRules"] != null;
        }

        public static bool Normalize(JObject outbound)
        {
            if (outbound == null) return false;
            bool changed = false;
            string protocol = (outbound["protocol"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (IsBlock(protocol))
            {
                changed |= ConvertBlock(outbound);
                protocol = "freedom";
            }
            if (outbound["settings"] is JObject settings)
            {
                if (protocol == "freedom") changed |= RenameFinalRules(settings);
                changed |= Flatten(protocol, settings);
                changed |= LiftMux(outbound, settings, protocol);
            }
            else if (outbound["mux"] != null)
            {
                outbound.Remove("mux");
                changed = true;
            }
            return changed;
        }

        public static bool NormalizeDocument(JObject root)
        {
            if (root == null) return false;
            if (root["outbounds"] is JArray outbounds)
            {
                bool changed = false;
                foreach (var outbound in outbounds.OfType<JObject>()) changed |= Normalize(outbound);
                return changed;
            }
            return root["protocol"] != null && Normalize(root);
        }

        public static string EndpointAddress(JObject outbound)
            => Endpoint(outbound).Address;

        public static (string Address, int Port) Endpoint(JObject outbound)
        {
            if (outbound == null) return ("", 0);
            string address = "";
            int port = 0;
            if (outbound["settings"] is JObject settings)
            {
                var node = (settings["vnext"] as JArray)?.OfType<JObject>().FirstOrDefault()
                        ?? (settings["servers"] as JArray)?.OfType<JObject>().FirstOrDefault();
                if (node != null)
                {
                    address = node["address"]?.ToString() ?? "";
                    port = IntOf(node["port"], 0);
                }
                if (address.Length == 0 && settings["peers"] is JArray peers)
                {
                    var peer = peers.OfType<JObject>().FirstOrDefault();
                    address = peer?["address"]?.ToString() ?? "";
                    if (address.Length == 0) SplitEndpoint(peer?["endpoint"]?.ToString() ?? "", out address, out port);
                    if (port == 0) port = IntOf(peer?["port"], 0);
                }
                if (address.Length == 0)
                {
                    address = settings["address"]?.ToString() ?? "";
                    if (address.Length == 0) address = settings["server"]?.ToString() ?? "";
                    if (port == 0) port = IntOf(settings["port"], 0);
                }
            }
            if (address.Length == 0)
            {
                address = outbound["server"]?.ToString() ?? "";
                if (address.Length == 0) address = outbound["address"]?.ToString() ?? "";
                if (port == 0) port = IntOf(outbound["server_port"], 0);
            }
            return (address.Trim(), port);
        }

        private static bool IsBlock(JToken protocol)
        {
            string value = (protocol?.ToString() ?? "").Trim().ToLowerInvariant();
            return value == "blackhole" || value == "block";
        }

        private static bool IsNested(string protocol)
        {
            for (int i = 0; i < NestedProtocols.Length; i++)
            {
                if (string.Equals(NestedProtocols[i], protocol, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool ConvertBlock(JObject outbound)
        {
            var response = outbound["settings"] is JObject old ? old["response"] as JObject : null;
            var rule = new JObject
            {
                ["action"] = "block",
                ["logLevel"] = "none"
            };
            string responseType = (response?["type"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (responseType == "http")
            {
                rule["reply"] = new JObject { ["type"] = "http" };
            }
            else if (responseType == "custom")
            {
                var reply = new JObject { ["type"] = "custom" };
                if (response?["customResponseData"] != null)
                    reply["customResponseData"] = response["customResponseData"]!.DeepClone();
                rule["reply"] = reply;
            }
            outbound["protocol"] = "freedom";
            outbound["settings"] = new JObject { ["firewall"] = new JArray(rule) };
            outbound.Remove("mux");
            return true;
        }

        private static bool RenameFinalRules(JObject settings)
        {
            if (settings["finalRules"] == null) return false;
            if (settings["firewall"] == null) settings["firewall"] = settings["finalRules"]!.DeepClone();
            settings.Remove("finalRules");
            return true;
        }

        private static bool Flatten(string protocol, JObject settings)
        {
            if (!IsNested(protocol)) return false;
            bool changed = false;
            if (settings["vnext"] is JArray vnext)
            {
                if (vnext.Count > 0 && vnext[0] is JObject node) CopyNode(node, settings, protocol);
                settings.Remove("vnext");
                changed = true;
            }
            if (settings["servers"] is JArray servers)
            {
                if (servers.Count > 0 && servers[0] is JObject node) CopyNode(node, settings, protocol);
                settings.Remove("servers");
                changed = true;
            }
            return changed;
        }

        private static void CopyNode(JObject node, JObject settings, string protocol)
        {
            if (node["address"] != null && settings["address"] == null) settings["address"] = node["address"]!.DeepClone();
            if (node["port"] != null && settings["port"] == null) settings["port"] = node["port"]!.DeepClone();
            if (protocol == "trojan")
            {
                if (node["password"] != null) settings["password"] = node["password"]!.DeepClone();
                return;
            }
            if (protocol == "shadowsocks")
            {
                if (node["method"] != null) settings["method"] = node["method"]!.DeepClone();
                if (node["password"] != null) settings["password"] = node["password"]!.DeepClone();
                return;
            }
            var user = (node["users"] as JArray)?.OfType<JObject>().FirstOrDefault();
            if (protocol == "vless")
            {
                if (user?["id"] != null) settings["id"] = user["id"]!.DeepClone();
                string encryption = user?["encryption"]?.ToString() ?? "";
                settings["encryption"] = encryption.Length > 0 ? encryption : "none";
                string flow = user?["flow"]?.ToString() ?? "";
                if (flow.Length > 0) settings["flow"] = flow;
                CopyUserFields(settings, user);
                return;
            }
            if (protocol == "vmess")
            {
                if (user?["id"] != null) settings["id"] = user["id"]!.DeepClone();
                string security = user?["security"]?.ToString() ?? "";
                settings["security"] = security.Length > 0 ? security : "auto";
                CopyUserFields(settings, user);
                return;
            }
            string username = FirstOf(user?["user"], user?["username"]);
            string password = FirstOf(user?["pass"], user?["password"]);
            if (username.Length > 0) settings["user"] = username;
            if (password.Length > 0) settings["pass"] = password;
            CopyUserFields(settings, user);
        }

        private static void CopyUserFields(JObject settings, JObject user)
        {
            if (user == null) return;
            if (user["level"] != null && settings["level"] == null) settings["level"] = user["level"]!.DeepClone();
            string email = user["email"]?.ToString() ?? "";
            if (email.Length > 0 && settings["email"] == null) settings["email"] = email;
        }

        private static bool LiftMux(JObject outbound, JObject settings, string protocol)
        {
            if (outbound["mux"] == null) return false;
            var mux = outbound["mux"] as JObject;
            outbound.Remove("mux");
            if (mux == null || settings == null || settings["multiplex"] != null) return true;
            if (protocol != "vless" && protocol != "vmess") return true;
            bool enabled = mux["enabled"] == null || mux["enabled"]!.Type != JTokenType.Boolean || mux["enabled"]!.Value<bool>();
            int concurrency = IntOf(mux["concurrency"], 0);
            if (!enabled || concurrency < 0) return true;
            var multiplex = new JObject { ["maxInnerConns"] = concurrency > 0 ? concurrency : 8 };
            int xudp = IntOf(mux["xudpConcurrency"], 0);
            if (xudp > 0) multiplex["xudpMaxInnerConns"] = xudp;
            string udp443 = mux["xudpProxyUDP443"]?.ToString() ?? "";
            if (udp443.Length > 0) multiplex["xudpProxyUDP443"] = udp443;
            settings["multiplex"] = multiplex;
            return true;
        }

        internal static string BracketedHost(string? host)
            => host != null && host.Contains(':') && !host.StartsWith("[", StringComparison.Ordinal)
                ? "[" + host + "]"
                : host ?? string.Empty;

        internal static bool IsIpv6Literal(string host)
        {
            if (string.IsNullOrEmpty(host) || host.IndexOf(':') < 0) return false;
            return IPAddress.TryParse(host, out IPAddress ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
        }

        private static void SplitEndpoint(string endpoint, out string address, out int port)
        {
            address = "";
            port = 0;
            if (string.IsNullOrWhiteSpace(endpoint)) return;
            string text = endpoint.Trim();
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                int close = text.IndexOf(']');
                if (close > 0)
                {
                    address = text.Substring(1, close - 1);
                    string rest = text.Substring(close + 1);
                    if (rest.StartsWith(":", StringComparison.Ordinal)) port = IntOf(rest.Substring(1), 0);
                    return;
                }
            }
            int colon = text.LastIndexOf(':');
            if (colon > 0)
            {
                int parsed = IntOf(text.Substring(colon + 1), 0);
                if (parsed > 0 && (text.IndexOf(':', 0, colon) < 0 || IsIpv6Literal(text.Substring(0, colon))))
                {
                    address = text.Substring(0, colon);
                    port = parsed;
                    return;
                }
            }
            address = text;
        }

        private static string FirstOf(JToken first, JToken second)
        {
            string value = first?.ToString() ?? "";
            return value.Length > 0 ? value : (second?.ToString() ?? "");
        }

        private static int IntOf(JToken token, int fallback)
        {
            if (token == null || token.Type == JTokenType.Null) return fallback;
            if (token.Type == JTokenType.Integer) return token.Value<int>();
            return int.TryParse(token.ToString(), out int parsed) ? parsed : fallback;
        }
    }
}
