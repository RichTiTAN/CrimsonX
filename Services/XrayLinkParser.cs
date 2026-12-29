/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

#nullable disable
using System;
using System.Text;
using Newtonsoft.Json.Linq;
using System.Web;
using System.Collections.Specialized;
using System.Linq;
using System.Collections.Generic;

namespace CrimsonX.Services
{
    public static class XrayLinkParser
    {
        public static bool TryParseLink(string link, out string jsonResult)
        {
            jsonResult = string.Empty;
            if (string.IsNullOrWhiteSpace(link)) return false;
            link = link.Trim();
            try
            {
                JObject outbound = new JObject();
                if (link.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseVmess(link.Substring(8));
                else if (link.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseVless(link);
                else if (link.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseTrojan(link);
                else if (link.StartsWith("ss://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseShadowsocks(link);
                else if (link.StartsWith("wireguard://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseWireguard(link);
                else if (link.StartsWith("socks://", StringComparison.OrdinalIgnoreCase)
                      || link.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)
                      || link.StartsWith("socks4://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseSocks(link);
                else if (link.StartsWith("masque://", StringComparison.OrdinalIgnoreCase))
                    outbound = ParseMasque(link);
                else
                    return false;
                if (outbound == null || outbound["protocol"] == null)
                    return false;
                if (outbound["streamSettings"] is JObject parsedStream && StreamProfile.FromStream(parsedStream).Removed)
                    return false;
                var outboundsArray = new JArray { outbound };
                var root = new JObject { ["outbounds"] = outboundsArray };
                jsonResult = root.ToString(Newtonsoft.Json.Formatting.Indented);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryParseCustomConfig(string raw, out string outboundsJson)
        {
            outboundsJson = string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string text = raw.Trim();
            if (!text.StartsWith("{")) return TryParseLink(text, out outboundsJson);
            try
            {
                var root = JObject.Parse(text);
                bool changed = XrayOutboundFormat.NormalizeDocument(root);
                if (root["outbounds"] is JArray arr)
                {
                    if (arr.Count == 0) return false;
                    outboundsJson = changed ? root.ToString(Newtonsoft.Json.Formatting.Indented) : text;
                    return true;
                }
                if (root["protocol"] != null)
                {
                    outboundsJson = new JObject { ["outbounds"] = new JArray { root } }.ToString(Newtonsoft.Json.Formatting.None);
                    return true;
                }
                if (SingboxLinkParser.TryParseLink(text, out _, out _))
                {
                    outboundsJson = text;
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static string ConfigIdentity(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string text = raw.Trim();
            string outboundJson;
            if (text.StartsWith("{"))
            {
                outboundJson = text;
            }
            else if (!TryParseLink(text, out outboundJson))
            {
                int hash = text.IndexOf('#');
                return (hash >= 0 ? text.Substring(0, hash) : text).Trim();
            }

            try
            {
                var root = JObject.Parse(outboundJson);
                RemoveDisplayName(root);
                if (root["outbounds"] is JArray outbounds)
                {
                    foreach (var outbound in outbounds.OfType<JObject>())
                    {
                        RemoveDisplayName(outbound);
                    }
                }
                else if (root["protocol"] != null)
                {
                    root = new JObject { ["outbounds"] = new JArray(root) };
                }
                return Canonicalize(root).ToString(Newtonsoft.Json.Formatting.None);
            }
            catch
            {
                int hash = text.IndexOf('#');
                return (hash >= 0 ? text.Substring(0, hash) : text).Trim();
            }
        }

        private static void RemoveDisplayName(JObject outbound)
        {
            outbound.Remove("tag");
            outbound.Remove("name");
            outbound.Remove("remarks");
            outbound.Remove("remark");
            outbound.Remove("ps");
        }

        private static JToken Canonicalize(JToken token)
        {
            if (token is JObject obj)
            {
                var result = new JObject();
                foreach (var property in obj.Properties().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    result[property.Name] = Canonicalize(property.Value);
                }
                return result;
            }
            if (token is JArray array)
            {
                var result = new JArray();
                foreach (var item in array)
                {
                    result.Add(Canonicalize(item));
                }
                return result;
            }
            return token.DeepClone();
        }

        public static string ExtractServerAddress(string jsonResult)
        {
            try
            {
                var root = JObject.Parse(jsonResult);
                if (root["outbounds"] is JArray arr && arr.Count > 0 && arr[0] is JObject outb)
                    return XrayOutboundFormat.EndpointAddress(outb);
            }
            catch { }
            return string.Empty;
        }

        public static string LinkFragment(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string text = raw.Trim();
            if (text.StartsWith("{")) return string.Empty;
            int hash = text.IndexOf('#');
            if (hash < 0 || hash == text.Length - 1) return string.Empty;
            string fragment = text.Substring(hash + 1);
            try { return Uri.UnescapeDataString(fragment).Trim(); }
            catch { return fragment.Trim(); }
        }

        private static readonly HashSet<string> PortSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vless", "trojan", "ss", "anytls", "hysteria2", "hy2", "tuic",
            "socks", "socks4", "socks5", "socks5h", "masque"
        };

        private static readonly char[] AuthorityStop = { '/', '?', '#' };

        public static bool LinkHasNoPort(string link)
        {
            if (string.IsNullOrWhiteSpace(link)) return false;
            string text = link.Trim();
            int schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd <= 0 || schemeEnd > 16) return false;
            for (int i = 0; i < schemeEnd; i++)
            {
                char c = text[i];
                if (!char.IsLetterOrDigit(c) && c != '+' && c != '-' && c != '.') return false;
            }
            if (!PortSchemes.Contains(text.Substring(0, schemeEnd))) return false;
            int start = schemeEnd + 3;
            if (start >= text.Length) return false;
            int authorityEnd = text.IndexOfAny(AuthorityStop, start);
            string authority = authorityEnd < 0 ? text.Substring(start) : text.Substring(start, authorityEnd - start);
            int at = authority.LastIndexOf('@');
            string hostPort = at >= 0 ? authority.Substring(at + 1) : authority;
            if (hostPort.Length == 0) return false;
            if (hostPort[0] == '[')
            {
                int close = hostPort.IndexOf(']');
                if (close < 0) return false;
                return close + 1 >= hostPort.Length || hostPort[close + 1] != ':';
            }
            int colon = hostPort.LastIndexOf(':');
            if (colon <= 0 || colon == hostPort.Length - 1) return true;
            if (hostPort.IndexOf(':', 0, colon) >= 0 && !XrayOutboundFormat.IsIpv6Literal(hostPort.Substring(0, colon))) return true;
            return false;
        }

        public static string GetSubnetOrDomain(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return string.Empty;
            if (System.Net.IPAddress.TryParse(address, out var ip))
            {
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    var parts = address.Split('.');
                    if (parts.Length == 4) return $"{parts[0]}.{parts[1]}.{parts[2]}.0/24";
                }
            }
            return address.ToLowerInvariant();
        }

        public static bool IsLocalAddress(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return false;
            address = address.Trim();
            if (address.StartsWith("[", StringComparison.Ordinal))
            {
                int close = address.IndexOf(']');
                address = close > 0 ? address.Substring(1, close - 1) : address.TrimStart('[');
            }
            if (string.Equals(address, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            if (!System.Net.IPAddress.TryParse(address, out var ip)) return false;
            if (System.Net.IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                return IsLocalV4(ip.GetAddressBytes());
            }
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv4MappedToIPv6) return IsLocalV4(ip.MapToIPv4().GetAddressBytes());
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true; // fe80::/10, fec0::/10
                return (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;           // fc00::/7
            }
            return false;
        }

        private static bool IsLocalV4(byte[] b)
        {
            if (b[0] == 10) return true;                               // 10.0.0.0/8
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;  // 172.16.0.0/12
            if (b[0] == 192 && b[1] == 168) return true;               // 192.168.0.0/16
            if (b[0] == 169 && b[1] == 254) return true;               // 169.254.0.0/16
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // 100.64.0.0/10
            return false;
        }

        public static bool IsLocalOutbound(JObject outbound)
        {
            if (outbound == null) return false;
            if (outbound["settings"] is not JObject) return false;
            return IsLocalAddress(XrayOutboundFormat.EndpointAddress(outbound));
        }

        private static string DecodeBase64(string b64)
        {
            b64 = b64.Trim().Replace("-", "+").Replace("_", "/");
            int mod = b64.Length % 4;
            if (mod > 0) b64 += new string('=', 4 - mod);
            return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        }

        private static readonly string[] SupportedSchemes = { "vless://", "trojan://" };

        public static List<string> ExtractConfigs(string content)
        {
            var links = new List<string>();
            if (string.IsNullOrWhiteSpace(content)) return links;
            string decoded = DecodeFeedContent(content);
            var lines = decoded.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var l = line.Trim();
                foreach (var scheme in SupportedSchemes)
                {
                    if (l.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!IsGrpcLink(l))
                            links.Add(l);
                        break;
                    }
                }
            }
            return links;
        }

        private static string DecodeFeedContent(string content)
        {
            if (content.Contains("://")) return content;
            try { return DecodeBase64(content); }
            catch { return content; }
        }

        public static string DescribeSchemes(string content)
        {
            if (string.IsNullOrEmpty(content)) return "empty";
            int vless = 0, trojan = 0, ss = 0, vmess = 0, skipped = 0;
            foreach (var line in DecodeFeedContent(content).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var l = line.Trim();
                if (l.StartsWith("vless://", StringComparison.OrdinalIgnoreCase)) { vless++; if (IsGrpcLink(l)) skipped++; }
                else if (l.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase)) { trojan++; if (IsGrpcLink(l)) skipped++; }
                else if (l.StartsWith("ss://", StringComparison.OrdinalIgnoreCase)) ss++;
                else if (l.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase)) vmess++;
            }
            return $"vless={vless} trojan={trojan} ss={ss} vmess={vmess} grpc-skipped={skipped}";
        }

        public static bool IsGrpcLink(string link)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(link)) return false;
                int q = link.IndexOf('?');
                int hash = link.IndexOf('#');
                if (q < 0 || (hash >= 0 && hash < q)) return false;
                string queryStr = hash > q ? link.Substring(q + 1, hash - q - 1) : link.Substring(q + 1);
                var query = HttpUtility.ParseQueryString(queryStr);
                string net = query["type"] ?? query["net"];
                return string.Equals(net, "grpc", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static bool IsGrpcOutbound(string outboundJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(outboundJson)) return false;
                var root = JObject.Parse(outboundJson);
                if (root["outbounds"] is JArray arr && arr.Count > 0 && arr[0] is JObject outb)
                {
                    if (outb["streamSettings"] is JObject stream)
                    {
                        if (string.Equals(StreamSettings.MethodOf(stream), "grpc", StringComparison.OrdinalIgnoreCase))
                            return true;
                        if (stream["grpcSettings"] != null)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static JObject ParseWireguard(string link)
        {
            string content = link.StartsWith("wireguard://", StringComparison.OrdinalIgnoreCase)
                ? link.Substring(12) : link;
            int queryIdx = content.IndexOf('?');
            int hashIdx = content.IndexOf('#');
            int endAuth = content.Length;
            if (queryIdx >= 0) endAuth = Math.Min(endAuth, queryIdx);
            if (hashIdx >= 0) endAuth = Math.Min(endAuth, hashIdx);
            string authorityPart = content.Substring(0, endAuth);
            string queryStr = "";
            if (queryIdx >= 0)
            {
                int endQuery = (hashIdx >= 0 && hashIdx > queryIdx) ? hashIdx : content.Length;
                queryStr = content.Substring(queryIdx + 1, endQuery - queryIdx - 1);
            }
            string privateKey = "", host = "";
            int port = 51820;
            int atIdx = authorityPart.IndexOf('@');
            if (atIdx > 0)
            {
                privateKey = Uri.UnescapeDataString(authorityPart.Substring(0, atIdx));
                string hostPort = authorityPart.Substring(atIdx + 1);
                if (hostPort.StartsWith("["))
                {
                    int closeBracket = hostPort.IndexOf(']');
                    if (closeBracket <= 0) return null;
                    host = hostPort.Substring(1, closeBracket - 1);
                    string portStr = hostPort.Substring(closeBracket + 1);
                    if (portStr.StartsWith(":"))
                    {
                        var portText = portStr.Substring(1).Trim();
                        if (!int.TryParse(portText, out int parsedPort) || parsedPort < 1 || parsedPort > 65535) return null;
                        port = parsedPort;
                    }
                }
                else
                {
                    int colonIdx = hostPort.LastIndexOf(':');
                    if (colonIdx > 0 && (hostPort.IndexOf(':', 0, colonIdx) < 0 || XrayOutboundFormat.IsIpv6Literal(hostPort.Substring(0, colonIdx))))
                    {
                        host = hostPort.Substring(0, colonIdx);
                        var portText = hostPort.Substring(colonIdx + 1).Trim();
                        if (!int.TryParse(portText, out int parsedPort) || parsedPort < 1 || parsedPort > 65535) return null;
                        port = parsedPort;
                    }
                    else
                    {
                        host = hostPort;
                    }
                }
            }
            var query = HttpUtility.ParseQueryString(queryStr);
            var peerObj = new JObject
            {
                ["endpoint"] = $"{XrayOutboundFormat.BracketedHost(host)}:{port}",
                ["publicKey"] = query["publickey"] ?? query["public_key"] ?? query["pk"] ?? ""
            };
            string reservedStr = query["reserved"];
            if (!string.IsNullOrEmpty(reservedStr))
            {
                var parts = reservedStr.Split(',').Select(s => int.TryParse(s, out var i) ? i : 0).ToArray();
                if (parts.Length == 3) peerObj["reserved"] = new JArray(parts);
            }
            var settings = new JObject
            {
                ["secretKey"] = privateKey
            };
            string addressStr = query["address"];
            if (!string.IsNullOrEmpty(addressStr))
            {
                settings["address"] = new JArray(addressStr.Split(','));
            }
            settings["peers"] = new JArray { peerObj };
            if (int.TryParse(query["mtu"], out int mtu))
            {
                settings["mtu"] = mtu;
            }
            return new JObject
            {
                ["protocol"] = "wireguard",
                ["settings"] = settings,
                ["streamSettings"] = new JObject { ["method"] = "raw" }
            };
        }

        private static JObject ParseVmess(string b64)
        {
            string json = DecodeBase64(b64);
            var v = JObject.Parse(json);
            var settings = new JObject
            {
                ["address"] = v["add"]?.ToString(),
                ["port"] = int.TryParse(v["port"]?.ToString(), out int p) ? p : 443,
                ["id"] = v["id"]?.ToString(),
                ["security"] = string.IsNullOrEmpty(v["scy"]?.ToString()) ? "auto" : v["scy"]?.ToString()
            };
            XrayOutboundFormat.ApplyMultiplex(settings, v["mux"]);
            var outbound = new JObject
            {
                ["protocol"] = "vmess",
                ["settings"] = settings
            };
            var query = new NameValueCollection();
            if (v["net"] != null) query["type"] = v["net"]?.ToString();
            if (v["tls"] != null) query["security"] = v["tls"]?.ToString();
            if (v["sni"] != null) query["sni"] = v["sni"]?.ToString();
            if (v["alpn"] != null) query["alpn"] = v["alpn"]?.ToString();
            if (v["host"] != null) query["host"] = v["host"]?.ToString();
            if (v["path"] != null) query["path"] = v["path"]?.ToString();
            if (v["fp"] != null) query["fp"] = v["fp"]?.ToString();
            if (v["type"] != null) query["headerType"] = v["type"]?.ToString();
            if (v["insecure"]?.ToString() == "1" || v["allowInsecure"]?.ToString() == "1") query["allowInsecure"] = "1";
            if (v["vcn"] != null) query["vcn"] = v["vcn"]?.ToString();
            if (v["pcs"] != null) query["pcs"] = v["pcs"]?.ToString();
            AddStreamSettings(outbound, query);
            return outbound;
        }

        private static bool TryUriPort(Uri uri, out int port)
        {
            port = uri.Port;
            return port > 0 && port <= 65535;
        }

        private static JObject ParseVless(string link)
        {
            var uri = new Uri(link);
            if (!TryUriPort(uri, out int port)) return null;
            var query = HttpUtility.ParseQueryString(uri.Query);
            var settings = new JObject
            {
                ["address"] = uri.IdnHost,
                ["port"] = port,
                ["id"] = Uri.UnescapeDataString(uri.UserInfo),
                ["encryption"] = string.IsNullOrEmpty(query["encryption"]) ? "none" : query["encryption"]
            };
            if (!string.IsNullOrEmpty(query["flow"]))
            {
                settings["flow"] = query["flow"];
            }
            XrayOutboundFormat.ApplyMultiplex(settings, query["mux"]);
            var outbound = new JObject
            {
                ["protocol"] = "vless",
                ["settings"] = settings
            };
            AddStreamSettings(outbound, query);
            return outbound;
        }

        private static JObject ParseTrojan(string link)
        {
            var uri = new Uri(link);
            if (!TryUriPort(uri, out int port)) return null;
            var query = HttpUtility.ParseQueryString(uri.Query);
            var outbound = new JObject
            {
                ["protocol"] = "trojan",
                ["settings"] = new JObject
                {
                    ["address"] = uri.IdnHost,
                    ["port"] = port,
                    ["password"] = Uri.UnescapeDataString(uri.UserInfo)
                }
            };
            AddStreamSettings(outbound, query);
            return outbound;
        }

        private static JObject ParseShadowsocks(string link)
        {
            string payload = link.Substring(5);
            int hashIdx = payload.IndexOf('#');
            if (hashIdx >= 0) payload = payload.Substring(0, hashIdx);
            string queryStr = "";
            int queryIdx = payload.IndexOf('?');
            if (queryIdx >= 0)
            {
                queryStr = payload.Substring(queryIdx + 1);
                payload = payload.Substring(0, queryIdx);
            }
            if (!string.IsNullOrEmpty(HttpUtility.ParseQueryString(queryStr)["plugin"]))
                return null;
            string userInfo;
            string authority;
            int atIdx = payload.LastIndexOf('@');
            if (atIdx >= 0)
            {
                userInfo = payload.Substring(0, atIdx);
                authority = payload.Substring(atIdx + 1);
            }
            else
            {
                string decoded;
                try { decoded = DecodeBase64(payload); }
                catch { return null; }
                int decodedAt = decoded.LastIndexOf('@');
                if (decodedAt < 0) return null;
                userInfo = decoded.Substring(0, decodedAt);
                authority = decoded.Substring(decodedAt + 1);
            }
            string methodPass = DecodeSsUserInfo(userInfo);
            string[] mpParts = methodPass.Split(new[] { ':' }, 2);
            if (mpParts.Length < 2 || string.IsNullOrWhiteSpace(mpParts[0]) || string.IsNullOrEmpty(mpParts[1]))
                return null;
            if (!TrySplitHostPort(authority, out string host, out int port))
                return null;
            var outbound = new JObject
            {
                ["protocol"] = "shadowsocks",
                ["settings"] = new JObject
                {
                    ["address"] = host,
                    ["port"] = port,
                    ["method"] = mpParts[0],
                    ["password"] = mpParts[1]
                }
            };
            return outbound;
        }

        private static string DecodeSsUserInfo(string userInfo)
        {
            string raw = Uri.UnescapeDataString(userInfo ?? "");
            if (raw.Length == 0) return "";
            if (raw.Contains(":")) return raw;
            try
            {
                string decoded = Uri.UnescapeDataString(DecodeBase64(raw));
                return decoded.Contains(":") ? decoded : "";
            }
            catch
            {
                return "";
            }
        }

        private static bool TrySplitHostPort(string authority, out string host, out int port)
        {
            host = "";
            port = 0;
            if (string.IsNullOrWhiteSpace(authority)) return false;
            authority = authority.Trim();
            int separator;
            if (authority.StartsWith("[", StringComparison.Ordinal))
            {
                int close = authority.IndexOf(']');
                if (close < 0) return false;
                host = authority.Substring(1, close - 1);
                if (close + 1 >= authority.Length || authority[close + 1] != ':') return false;
                separator = close + 1;
            }
            else
            {
                separator = authority.LastIndexOf(':');
                if (separator <= 0) return false;
                if (authority.IndexOf(':', 0, separator) >= 0 && !XrayOutboundFormat.IsIpv6Literal(authority.Substring(0, separator))) return false;
                host = authority.Substring(0, separator);
            }
            string portStr = authority.Substring(separator + 1).Trim();
            int slashIdx = portStr.IndexOf('/');
            if (slashIdx >= 0) portStr = portStr.Substring(0, slashIdx);
            return !string.IsNullOrWhiteSpace(host)
                && int.TryParse(portStr, out port)
                && port > 0 && port <= 65535;
        }

        private static JObject ParseSocks(string link)
        {
            var uri = new Uri(link);
            if (!TryUriPort(uri, out int port)) return null;
            var query = HttpUtility.ParseQueryString(uri.Query);
            string user = "";
            string pass = "";
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                string raw = uri.UserInfo;
                if (raw.Contains(":", StringComparison.Ordinal))
                {
                    var ui = raw.Split(new[] { ':' }, 2);
                    user = Uri.UnescapeDataString(ui[0]);
                    if (ui.Length > 1) pass = Uri.UnescapeDataString(ui[1]);
                }
                else
                {
                    try
                    {
                        string decoded = DecodeBase64(raw);
                        if (decoded.Contains(":", StringComparison.Ordinal))
                        {
                            var ui = decoded.Split(new[] { ':' }, 2);
                            user = ui[0] ?? "";
                            pass = ui.Length > 1 ? (ui[1] ?? "") : "";
                        }
                        else
                        {
                            user = Uri.UnescapeDataString(raw);
                        }
                    }
                    catch
                    {
                        user = Uri.UnescapeDataString(raw);
                    }
                }
            }
            if (string.IsNullOrEmpty(user) && string.IsNullOrEmpty(pass))
            {
                user = "";
                pass = "";
            }
            var settings = new JObject
            {
                ["address"] = uri.IdnHost,
                ["port"] = port
            };
            if (!string.IsNullOrEmpty(user)) settings["user"] = user;
            if (!string.IsNullOrEmpty(pass)) settings["pass"] = pass;
            var outbound = new JObject
            {
                ["protocol"] = "socks",
                ["settings"] = settings
            };
            AddStreamSettings(outbound, query);
            return outbound;
        }

        private static JObject ParseMasque(string link)
        {
            var uri = new Uri(link);
            if (!TryUriPort(uri, out int port)) return null;
            var query = HttpUtility.ParseQueryString(uri.Query);
            string user = "";
            string pass = "";
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                var parts = uri.UserInfo.Split(new[] { ':' }, 2);
                user = Uri.UnescapeDataString(parts[0]);
                if (parts.Length > 1) pass = Uri.UnescapeDataString(parts[1]);
            }

            var settings = new JObject
            {
                ["address"] = uri.IdnHost,
                ["port"] = port
            };
            string remoteDns = query["rdns"] ?? query["remoteDNS"];
            if (!string.IsNullOrEmpty(remoteDns))
            {
                settings["remoteDNS"] = new JArray(remoteDns.Split(',')
                    .Select(s => s.Trim())
                    .Where(s => s.Length > 0)
                    .ToArray());
            }

            var masque = new JObject();
            string authority = query["host"];
            if (!string.IsNullOrEmpty(authority)) masque["host"] = authority;
            string path = query["path"];
            if (!string.IsNullOrEmpty(path)) masque["path"] = path;
            if (user.Length > 0) masque["user"] = user;
            if (pass.Length > 0) masque["pass"] = pass;

            string alpn = query["alpn"];
            var alpnList = StreamSettings.AlpnOf(string.IsNullOrEmpty(alpn) ? "h2" : alpn);
            var tls = new JObject
            {
                ["serverName"] = string.IsNullOrEmpty(query["sni"]) ? uri.IdnHost : query["sni"],
                ["alpn"] = new JArray(alpnList.ToArray())
            };
            string fp = query["fp"];
            if (!string.IsNullOrEmpty(fp)) tls["fingerprint"] = fp;

            var stream = new JObject
            {
                ["masqueSettings"] = masque,
                ["security"] = "tls",
                ["tlsSettings"] = tls
            };
            StreamSettings.SetMethod(stream, "masque");

            return new JObject
            {
                ["protocol"] = "masque",
                ["settings"] = settings,
                ["streamSettings"] = stream
            };
        }

        private static void ApplyFinalMask(JObject stream, string fm)
        {
            if (stream == null || string.IsNullOrWhiteSpace(fm)) return;
            var mask = FinalMask.Read(fm, out string warning);
            if (warning.Length > 0)
                SimpleLogger.LogOnce("mask-json-invalid", $"[FinalMask] {warning}");
            if (mask != null) stream["finalmask"] = mask;
        }

        private static void AddStreamSettings(JObject outbound, NameValueCollection query)
        {
            var stream = new JObject();
            string net = query["type"]?.ToLowerInvariant() ?? "tcp";
            if (net == "splithttp") net = "xhttp";
            else if (net == "mkcp") net = "kcp";
            string security = query["security"]?.ToLowerInvariant() ?? "none";
            StreamSettings.SetMethod(stream, net);
            if (security != "none") stream["security"] = security;
            if (security == "tls" || security == "reality")
            {
                var tlsObj = new JObject();
                string sni = query["sni"];
                if (!string.IsNullOrEmpty(sni)) tlsObj["serverName"] = sni;
                string fp = query["fp"];
                if (!string.IsNullOrEmpty(fp)) tlsObj["fingerprint"] = fp;
                string alpn = query["alpn"];
                if (!string.IsNullOrEmpty(alpn)) tlsObj["alpn"] = new JArray(alpn.Split(',').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)));
                string ech = query["ech"];
                if (!string.IsNullOrEmpty(ech)) tlsObj["echConfigList"] = ech;
                string vcn = query["vcn"];
                if (!string.IsNullOrEmpty(vcn)) tlsObj["verifyPeerCertByName"] = vcn;
                string pcs = query["pcs"];
                if (!string.IsNullOrEmpty(pcs)) tlsObj["pinnedPeerCertSha256"] = pcs;
                string pqv = query["pqv"];
                if (!string.IsNullOrEmpty(pqv)) tlsObj["mldsa65Verify"] = pqv;
                bool insecurePeer = query["allowInsecure"] == "1" || query["insecure"] == "1" || query["allowInsecure"] == "true" || query["insecure"] == "true";
                if (insecurePeer) tlsObj["insecure"] = true;
                if (security == "reality")
                {
                    string pbk = query["pbk"];
                    if (!string.IsNullOrEmpty(pbk)) tlsObj["password"] = pbk;
                    string sid = query["sid"];
                    if (!string.IsNullOrEmpty(sid)) tlsObj["shortId"] = sid;
                    string spx = query["spx"];
                    if (!string.IsNullOrEmpty(spx)) tlsObj["spiderX"] = spx;
                }
                stream[security + "Settings"] = tlsObj;
            }
            ApplyFinalMask(stream, query["fm"]);
            if (net == "ws")
            {
                var wsObj = new JObject();
                string path = query["path"];
                if (!string.IsNullOrEmpty(path)) wsObj["path"] = path;
                string host = query["host"];
                if (!string.IsNullOrEmpty(host)) wsObj["host"] = host;
                stream["wsSettings"] = wsObj;
            }
            else if (net == "tcp" || net == "raw")
            {
                string headerType = query["headerType"];
                if (headerType == "http")
                {
                    var tcpObj = new JObject
                    {
                        ["header"] = new JObject
                        {
                            ["type"] = "http",
                            ["request"] = new JObject()
                        }
                    };
                    string path = query["path"];
                    tcpObj["header"]!["request"]!["path"] = new JArray(string.IsNullOrEmpty(path) ? "/" : path);
                    string host = query["host"];
                    if (!string.IsNullOrEmpty(host))
                        tcpObj["header"]!["request"]!["headers"] = new JObject { ["Host"] = new JArray(host.Split(',').Select(s => s.Trim())) };
                    stream[net == "raw" ? "rawSettings" : "tcpSettings"] = tcpObj;
                }
            }
            else if (net == "grpc")
            {
                var grpcObj = new JObject();
                string serviceName = query["serviceName"] ?? query["path"];
                if (!string.IsNullOrEmpty(serviceName)) grpcObj["serviceName"] = serviceName;
                string authority = query["authority"];
                if (!string.IsNullOrEmpty(authority)) grpcObj["authority"] = authority;
                string mode = query["mode"];
                if (!string.IsNullOrEmpty(mode)) grpcObj["multiMode"] = mode == "multi";
                stream["grpcSettings"] = grpcObj;
            }
            else if (net == "kcp")
            {
                var kcpObj = new JObject();
                if (int.TryParse(query["mtu"], out int mtu)) kcpObj["mtu"] = mtu;
                if (int.TryParse(query["tti"], out int tti)) kcpObj["tti"] = tti;
                if (int.TryParse(query["uplinkCapacity"] ?? query["up"], out int uplink)) kcpObj["uplinkCapacity"] = uplink;
                if (int.TryParse(query["downlinkCapacity"] ?? query["down"], out int downlink)) kcpObj["downlinkCapacity"] = downlink;
                if (int.TryParse(query["cwndMultiplier"], out int cwnd)) kcpObj["cwndMultiplier"] = cwnd;
                if (int.TryParse(query["maxSendingWindow"], out int window)) kcpObj["maxSendingWindow"] = window;
                if (!string.IsNullOrEmpty(query["header"]) || !string.IsNullOrEmpty(query["headerType"]) || !string.IsNullOrEmpty(query["seed"]))
                    SimpleLogger.LogOnce("kcp-legacy-fields", "[Parser] mKCP header and seed were removed from Xray, so they are dropped; FinalMask mkcp-legacy carries them now.");
                stream["kcpSettings"] = kcpObj;
            }
            else if (net == "httpupgrade")
            {
                var httpupgradeObj = new JObject();
                string path = query["path"];
                if (!string.IsNullOrEmpty(path)) httpupgradeObj["path"] = path;
                string host = query["host"];
                if (!string.IsNullOrEmpty(host)) httpupgradeObj["host"] = host;
                stream["httpupgradeSettings"] = httpupgradeObj;
            }
            else if (net == "xhttp")
            {
                var xhttpObj = new JObject();
                string path = query["path"];
                if (!string.IsNullOrEmpty(path)) xhttpObj["path"] = path;
                string host = query["host"];
                if (!string.IsNullOrEmpty(host)) xhttpObj["host"] = host;
                string mode = query["mode"];
                if (!string.IsNullOrEmpty(mode)) xhttpObj["mode"] = mode;
                string extra = query["extra"];
                if (!string.IsNullOrEmpty(extra))
                {
                    try { xhttpObj["extra"] = JObject.Parse(extra); }
                    catch { xhttpObj["extra"] = extra; }
                }
                string h2Params = query["h2Params"] ?? query["h2params"];
                if (!string.IsNullOrEmpty(h2Params))
                {
                    try { xhttpObj["h2Params"] = JObject.Parse(h2Params); }
                    catch { xhttpObj["h2Params"] = h2Params; }
                }
                stream["xhttpSettings"] = xhttpObj;
            }
            else if (net == "masque")
            {
                var masqueObj = new JObject();
                string host = query["host"];
                if (!string.IsNullOrEmpty(host)) masqueObj["host"] = host;
                string path = query["path"];
                if (!string.IsNullOrEmpty(path)) masqueObj["path"] = path;
                string user = query["user"];
                if (!string.IsNullOrEmpty(user)) masqueObj["user"] = user;
                string pass = query["pass"];
                if (!string.IsNullOrEmpty(pass)) masqueObj["pass"] = pass;
                stream["masqueSettings"] = masqueObj;
            }
            if (stream.Count > 0)
            {
                outbound["streamSettings"] = stream;
            }
        }
        private static string RawTokenString(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return "";
            return token.Type == JTokenType.String ? token.ToString() : token.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static string FirstNonEmpty(string first, string second)
            => string.IsNullOrEmpty(first) ? (second ?? "") : first;

        public static bool TryBuildShareLink(string outboundJson, out string link, string displayName = null)
        {
            link = string.Empty;
            if (string.IsNullOrWhiteSpace(outboundJson)) return false;
            try
            {
                string trimmed = outboundJson.Trim();
                if (!trimmed.StartsWith("{"))
                {
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        link = trimmed;
                        return true;
                    }
                    int hash = trimmed.IndexOf('#');
                    string basePart = hash >= 0 ? trimmed.Substring(0, hash) : trimmed;
                    link = basePart + "#" + Uri.EscapeDataString(displayName);
                    return true;
                }
                JObject root = JObject.Parse(trimmed);
                if (root["outbounds"] is JArray arr && arr.Count > 0)
                    root = (JObject)arr[0];
                string protocol = root["protocol"]?.ToString()?.ToLowerInvariant() ?? "";
                var settings = root["settings"] as JObject;
                var stream = root["streamSettings"] as JObject;
                string address = "", password = "", method = "", id = "", flow = "", alterId = "0", vmessSecurity = "auto";
                int port = 0;
                var endpoint = XrayOutboundFormat.Endpoint(root);
                address = endpoint.Address;
                port = endpoint.Port;
                if (settings != null)
                {
                    var node = (settings["vnext"] as JArray)?.OfType<JObject>().FirstOrDefault()
                            ?? (settings["servers"] as JArray)?.OfType<JObject>().FirstOrDefault();
                    var user = (node?["users"] as JArray)?.OfType<JObject>().FirstOrDefault();
                    id = FirstNonEmpty(user?["id"]?.ToString(), settings["id"]?.ToString());
                    flow = FirstNonEmpty(user?["flow"]?.ToString(), settings["flow"]?.ToString());
                    alterId = FirstNonEmpty(user?["alterId"]?.ToString(), "0");
                    vmessSecurity = FirstNonEmpty(FirstNonEmpty(user?["security"]?.ToString(), settings["security"]?.ToString()), "auto");
                    password = FirstNonEmpty(node?["password"]?.ToString(), settings["password"]?.ToString());
                    method = FirstNonEmpty(node?["method"]?.ToString(), settings["method"]?.ToString());
                }
                if (string.IsNullOrWhiteSpace(address) || port <= 0 || port > 65535) return false;
                string hostText = XrayOutboundFormat.BracketedHost(address);
                string network = stream?[StreamSettings.MethodKey]?.ToString()
                    ?? stream?[StreamSettings.LegacyNetworkKey]?.ToString()
                    ?? "tcp";
                string security = stream?["security"]?.ToString() ?? "none";
                var tls = stream?[security + "Settings"] as JObject;
                string sni = tls?["serverName"]?.ToString() ?? "";
                string fp = tls?["fingerprint"]?.ToString() ?? "";
                string alpn = tls?["alpn"] is JArray alpnArr && alpnArr.Count > 0
                    ? string.Join(",", alpnArr.Select(a => a.ToString()))
                    : "";
                bool insecure = tls?["insecure"]?.Value<bool>() == true || tls?["allowInsecure"]?.Value<bool>() == true;
                string pbk = tls?["password"]?.ToString() ?? "";
                if (pbk.Length == 0) pbk = tls?["publicKey"]?.ToString() ?? "";
                string sid = tls?["shortId"]?.ToString() ?? "";
                string spx = tls?["spiderX"]?.ToString() ?? "";
                string fm = RawTokenString(FinalMask.FromStream(stream));
                string muxParam = settings?["multiplex"] is JObject multiplex ? multiplex.ToString(Newtonsoft.Json.Formatting.None) : "";
                string path = "", host = "", serviceName = "", headerType = "", xhttpMode = "", xhttpExtra = "", xhttpH2 = "";
                switch (network)
                {
                    case "ws":
                        path = stream?["wsSettings"]?["path"]?.ToString() ?? "";
                        host = stream?["wsSettings"]?["host"]?.ToString() ?? "";
                        if (host.Length == 0) host = stream?["wsSettings"]?["headers"]?["Host"]?.ToString() ?? "";
                        break;
                    case "grpc":
                        serviceName = stream?["grpcSettings"]?["serviceName"]?.ToString() ?? "";
                        break;
                    case "tcp":
                    case "raw":
                    {
                        var rawSettings = stream?["rawSettings"] ?? stream?["tcpSettings"];
                        headerType = rawSettings?["header"]?["type"]?.ToString() ?? "";
                        if (headerType == "http")
                        {
                            path = (rawSettings?["header"]?["request"]?["path"] as JArray)?.FirstOrDefault()?.ToString() ?? "";
                            host = (rawSettings?["header"]?["request"]?["headers"]?["Host"] as JArray)?.FirstOrDefault()?.ToString() ?? "";
                        }
                        break;
                    }
                    case "httpupgrade":
                        path = stream?["httpupgradeSettings"]?["path"]?.ToString() ?? "";
                        host = stream?["httpupgradeSettings"]?["host"]?.ToString() ?? "";
                        break;
                    case "xhttp":
                    {
                        var xhttpSettings = stream?["xhttpSettings"] ?? stream?["splithttpSettings"];
                        path = xhttpSettings?["path"]?.ToString() ?? "";
                        host = xhttpSettings?["host"]?.ToString() ?? "";
                        xhttpMode = xhttpSettings?["mode"]?.ToString() ?? "";
                        xhttpExtra = RawTokenString(xhttpSettings?["extra"]);
                        xhttpH2 = RawTokenString(xhttpSettings?["h2Params"]);
                        break;
                    }
                }
                string fragment = string.IsNullOrWhiteSpace(displayName) ? "" : "#" + Uri.EscapeDataString(displayName);
                if (protocol == "masque")
                {
                    var masqueSettings = stream?["masqueSettings"] as JObject;
                    var masqueQuery = new List<string>();
                    string masquePath = masqueSettings?["path"]?.ToString() ?? "";
                    string masqueHost = masqueSettings?["host"]?.ToString() ?? "";
                    if (masquePath.Length > 0) masqueQuery.Add("path=" + Uri.EscapeDataString(masquePath));
                    if (masqueHost.Length > 0) masqueQuery.Add("host=" + Uri.EscapeDataString(masqueHost));
                    if (!string.IsNullOrEmpty(sni)) masqueQuery.Add("sni=" + Uri.EscapeDataString(sni));
                    if (!string.IsNullOrEmpty(alpn)) masqueQuery.Add("alpn=" + Uri.EscapeDataString(alpn));
                    if (!string.IsNullOrEmpty(fp)) masqueQuery.Add("fp=" + fp);
                    if (settings?["remoteDNS"] is JArray remoteDns && remoteDns.Count > 0)
                        masqueQuery.Add("rdns=" + Uri.EscapeDataString(string.Join(",", remoteDns.Select(d => d.ToString()))));
                    string masqueUser = masqueSettings?["user"]?.ToString() ?? "";
                    string masquePass = masqueSettings?["pass"]?.ToString() ?? "";
                    string masqueUserInfo = masqueUser.Length == 0
                        ? ""
                        : (masquePass.Length == 0
                            ? Uri.EscapeDataString(masqueUser)
                            : Uri.EscapeDataString(masqueUser) + ":" + Uri.EscapeDataString(masquePass)) + "@";
                    string masqueQueryString = masqueQuery.Count > 0 ? "?" + string.Join("&", masqueQuery) : "";
                    link = $"masque://{masqueUserInfo}{hostText}:{port}{masqueQueryString}{fragment}";
                    return true;
                }
                if (protocol == "shadowsocks")
                {
                    link = $"ss://{Convert.ToBase64String(Encoding.UTF8.GetBytes($"{method}:{password}"))}@{hostText}:{port}{fragment}";
                    return true;
                }
                var query = new List<string> { "type=" + network };
                if (security != "none") query.Add("security=" + security);
                if (!string.IsNullOrEmpty(sni)) query.Add("sni=" + Uri.EscapeDataString(sni));
                if (!string.IsNullOrEmpty(fp)) query.Add("fp=" + fp);
                if (!string.IsNullOrEmpty(alpn)) query.Add("alpn=" + Uri.EscapeDataString(alpn));
                if (insecure) query.Add("allowInsecure=1");
                if (!string.IsNullOrEmpty(flow)) query.Add("flow=" + flow);
                if (!string.IsNullOrEmpty(pbk)) query.Add("pbk=" + Uri.EscapeDataString(pbk));
                if (!string.IsNullOrEmpty(sid)) query.Add("sid=" + Uri.EscapeDataString(sid));
                if (!string.IsNullOrEmpty(spx)) query.Add("spx=" + Uri.EscapeDataString(spx));
                if (!string.IsNullOrEmpty(fm)) query.Add("fm=" + Uri.EscapeDataString(fm));
                if (!string.IsNullOrEmpty(muxParam)) query.Add("mux=" + Uri.EscapeDataString(muxParam));
                if (network == "ws" || network == "httpupgrade" || network == "xhttp")
                {
                    if (!string.IsNullOrEmpty(path)) query.Add("path=" + Uri.EscapeDataString(path));
                    if (!string.IsNullOrEmpty(host)) query.Add("host=" + Uri.EscapeDataString(host));
                    if (network == "xhttp")
                    {
                        if (!string.IsNullOrEmpty(xhttpMode)) query.Add("mode=" + xhttpMode);
                        if (!string.IsNullOrEmpty(xhttpExtra)) query.Add("extra=" + Uri.EscapeDataString(xhttpExtra));
                        if (!string.IsNullOrEmpty(xhttpH2)) query.Add("h2Params=" + Uri.EscapeDataString(xhttpH2));
                    }
                }
                else if (network == "kcp")
                {
                    var kcpSettings = stream?["kcpSettings"] as JObject;
                    foreach (string key in new[] { "mtu", "tti", "uplinkCapacity", "downlinkCapacity", "cwndMultiplier", "maxSendingWindow" })
                    {
                        string value = kcpSettings?[key]?.ToString() ?? "";
                        if (value.Length > 0) query.Add(key + "=" + value);
                    }
                }
                else if (network == "grpc")
                {
                    if (!string.IsNullOrEmpty(serviceName)) query.Add("serviceName=" + Uri.EscapeDataString(serviceName));
                }
                else if ((network == "tcp" || network == "raw") && headerType == "http")
                {
                    query.Add("headerType=http");
                    if (!string.IsNullOrEmpty(path)) query.Add("path=" + Uri.EscapeDataString(path));
                    if (!string.IsNullOrEmpty(host)) query.Add("host=" + Uri.EscapeDataString(host));
                }
                string queryString = "?" + string.Join("&", query);
                switch (protocol)
                {
                    case "vless":
                        link = $"vless://{id}@{hostText}:{port}{queryString}{fragment}";
                        return true;
                    case "trojan":
                        link = $"trojan://{Uri.EscapeDataString(password)}@{hostText}:{port}{queryString}{fragment}";
                        return true;
                    case "vmess":
                    {
                        var vmess = new JObject
                        {
                            ["v"] = "2",
                            ["ps"] = displayName ?? "",
                            ["add"] = address,
                            ["port"] = port.ToString(),
                            ["id"] = id,
                            ["aid"] = alterId,
                            ["scy"] = vmessSecurity,
                            ["net"] = network,
                            ["type"] = string.IsNullOrEmpty(headerType) ? "none" : headerType,
                            ["host"] = host,
                            ["path"] = path,
                            ["tls"] = security == "none" ? "" : security,
                            ["sni"] = sni,
                            ["alpn"] = alpn,
                            ["fp"] = fp
                        };
                        if (!string.IsNullOrEmpty(muxParam)) vmess["mux"] = muxParam;
                        link = "vmess://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(vmess.ToString(Newtonsoft.Json.Formatting.None)));
                        return true;
                    }
                    default:
                        return false;
                }
            }
            catch
            {
                link = string.Empty;
                return false;
            }
        }
    }
}
