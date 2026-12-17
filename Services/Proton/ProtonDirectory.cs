using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services.Proton
{
    public static class ProtonDirectory
    {
        private const string Protocol = "WireGuardUDP";
        private const int MediumLoadTarget = 50;
        private const int OverloadedLoad = 80;

        public static List<ProtonNode> FreeNodes(JObject? logicals, JObject? clientConfig = null)
        {
            var result = new List<ProtonNode>();
            if (logicals?["LogicalServers"] is not JArray servers) return result;
            var fallback = FallbackPorts(clientConfig);
            var seenLogicals = new HashSet<string>(StringComparer.Ordinal);
            int rotation = RotationSalt();
            foreach (var logical in servers.OfType<JObject>())
            {
                var node = ParseLogical(logical, fallback, rotation, seenLogicals);
                if (node != null) result.Add(node);
            }
            return OrderNodes(result);
        }

        public static List<ProtonNode> ParseNodes(TextReader reader, JObject? clientConfig = null)
        {
            var result = new List<ProtonNode>();
            if (reader == null) return result;
            using var json = new JsonTextReader(reader) { DateParseHandling = DateParseHandling.None };
            while (json.Read())
            {
                if (json.TokenType != JsonToken.PropertyName
                    || !string.Equals((string?)json.Value, "LogicalServers", StringComparison.Ordinal))
                    continue;
                if (!json.Read() || json.TokenType != JsonToken.StartArray) break;
                return ParseNodes(json, clientConfig);
            }
            return result;
        }

        public static List<ProtonNode> ParseNodes(JsonReader json, JObject? clientConfig = null)
        {
            var result = new List<ProtonNode>();
            if (json == null) return result;
            var fallback = FallbackPorts(clientConfig);
            var seenLogicals = new HashSet<string>(StringComparer.Ordinal);
            int rotation = RotationSalt();
            while (json.Read())
            {
                if (json.TokenType == JsonToken.EndArray) break;
                if (json.TokenType != JsonToken.StartObject)
                {
                    json.Skip();
                    continue;
                }
                var logical = JObject.Load(json);
                var node = ParseLogical(logical, fallback, rotation, seenLogicals);
                if (node != null) result.Add(node);
            }
            return OrderNodes(result);
        }

        private static ProtonNode? ParseLogical(JObject logical, List<int> fallback, int rotation, HashSet<string> seenLogicals)
        {
            int? tier = (int?)logical["Tier"];
            if (tier == null || tier > 0) return null;
            if (((int?)logical["Status"] ?? 1) != 1) return null;
            int features = (int?)logical["Features"] ?? 0;
            if ((features & 33) != 0) return null;
            string logicalId = logical["ID"]?.ToString() ?? "";
            if (logicalId.Length == 0 || !seenLogicals.Add(logicalId)) return null;
            string country = logical["ExitCountry"]?.ToString() ?? "";
            string city = logical["City"]?.ToString() ?? "";
            string name = logical["Name"]?.ToString() ?? "";
            int logicalLoad = ReadLoad(logical, 100);
            if (logical["Servers"] is not JArray physicals) return null;
            var candidates = new List<ProtonNode>(physicals.Count);
            foreach (var physical in physicals.OfType<JObject>())
            {
                if ((int?)physical["Status"] != 1) continue;
                var entry = (physical["EntryPerProtocol"] as JObject)?[Protocol] as JObject;
                string ipv4 = entry?["IPv4"]?.ToString() ?? physical["EntryIP"]?.ToString() ?? "";
                if (!IPAddress.TryParse(ipv4, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (!IsPublic(address)) continue;
                var ports = (entry?["Ports"] as JArray)?.Select(token => token.Value<int>()).ToList() ?? fallback;
                if (ports.Count == 0) continue;
                int port = ports[0];
                if (port < 1 || port > 65535) continue;
                string publicKey = physical["X25519PublicKey"]?.ToString() ?? "";
                if (!IsKey(publicKey)) continue;
                string physicalId = physical["ID"]?.ToString() ?? "";
                if (physicalId.Length == 0) continue;
                candidates.Add(new ProtonNode
                {
                    LogicalId = logicalId,
                    PhysicalId = physicalId,
                    Endpoint = ipv4,
                    Port = port,
                    PublicKey = publicKey,
                    Country = country,
                    City = city,
                    Name = name,
                    Load = ReadLoad(physical, logicalLoad)
                });
            }
            return ChooseBest(candidates, logicalId, rotation);
        }

        private static List<ProtonNode> OrderNodes(List<ProtonNode> nodes)
            => nodes
                .OrderBy(node => LoadScore(node.Load))
                .ThenBy(node => node.Load)
                .ThenBy(node => node.Name, StringComparer.Ordinal)
                .ThenBy(node => node.LogicalId, StringComparer.Ordinal)
                .ToList();

        public static ProtonNode? Select(JObject? logicals, JObject? clientConfig, string? countryCode)
            => Select(FreeNodes(logicals, clientConfig), countryCode);

        public static ProtonNode? Select(IReadOnlyList<ProtonNode>? nodes, string? countryCode)
        {
            if (nodes == null || nodes.Count == 0) return null;
            string wanted = (countryCode ?? "").Trim().ToUpperInvariant();
            if (wanted.Length == 0) return null;
            var matches = new List<ProtonNode>();
            foreach (var node in nodes)
            {
                if (string.Equals(node.Country, wanted, StringComparison.OrdinalIgnoreCase)) matches.Add(node);
            }
            return ChooseBest(matches, wanted, RotationSalt());
        }

        public static List<string> Countries(JObject? logicals, JObject? clientConfig = null)
            => Countries(FreeNodes(logicals, clientConfig));

        public static List<string> Countries(IReadOnlyList<ProtonNode>? nodes)
        {
            var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (nodes == null) return codes.ToList();
            foreach (var node in nodes)
            {
                if (node.Country.Length == 2) codes.Add(node.Country.ToUpperInvariant());
            }
            return codes.ToList();
        }

        private static ProtonNode? ChooseBest(List<ProtonNode> candidates, string seed, int salt)
        {
            if (candidates.Count == 0) return null;
            int bestScore = int.MaxValue;
            int bestLoad = int.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                int load = candidates[i].Load;
                int score = LoadScore(load);
                if (score < bestScore || (score == bestScore && load < bestLoad))
                {
                    bestScore = score;
                    bestLoad = load;
                }
            }
            int tied = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (LoadScore(candidates[i].Load) == bestScore && candidates[i].Load == bestLoad) tied++;
            }
            if (tied <= 1)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (LoadScore(candidates[i].Load) == bestScore && candidates[i].Load == bestLoad)
                        return candidates[i];
                }
                return candidates[0];
            }
            int pick = StableHash(seed, salt) % tied;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (LoadScore(candidates[i].Load) != bestScore || candidates[i].Load != bestLoad) continue;
                if (pick-- == 0) return candidates[i];
            }
            return candidates[0];
        }

        private static int LoadScore(int load)
            => load <= OverloadedLoad ? Math.Abs(load - MediumLoadTarget) : 1000 + load;

        private static int ReadLoad(JObject owner, int fallback)
        {
            if (owner["Load"] is JValue value && value.Value != null)
            {
                int load;
                if (value.Type == JTokenType.Integer) load = value.Value<int>();
                else if (!int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out load)) return fallback;
                return Math.Clamp(load, 0, 100);
            }
            return fallback;
        }

        private static int RotationSalt()
            => DateTime.UtcNow.Year * 1000 + DateTime.UtcNow.DayOfYear;

        private static int StableHash(string text, int salt)
        {
            unchecked
            {
                uint hash = 2166136261u;
                foreach (char c in text)
                {
                    hash ^= c;
                    hash *= 16777619u;
                }
                hash ^= (uint)salt;
                hash *= 16777619u;
                return (int)(hash & 0x7fffffff);
            }
        }

        private static bool IsPublic(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            int a = b[0], second = b[1], third = b[2];
            return !(a == 0
                || a == 10
                || a == 127
                || a >= 224
                || (a == 100 && second is >= 64 and <= 127)
                || (a == 169 && second == 254)
                || (a == 172 && second is >= 16 and <= 31)
                || (a == 192 && (second == 168 || (second == 0 && (third == 0 || third == 2))))
                || (a == 192 && second == 88 && third == 99)
                || (a == 198 && (second == 18 || second == 19 || (second == 51 && third == 100)))
                || (a == 203 && second == 0 && third == 113));
        }

        private static bool IsKey(string value)
        {
            if (value.Length != 44) return false;
            try
            {
                byte[] raw = Convert.FromBase64String(value);
                return raw.Length == 32 && raw.Any(b => b != 0);
            }
            catch
            {
                return false;
            }
        }

        private static List<int> FallbackPorts(JObject? clientConfig)
        {
            var list = new List<int>();
            if (clientConfig?["DefaultPorts"]?["WireGuard"]?["UDP"] is JArray ports)
            {
                foreach (var token in ports)
                {
                    if (token.Type != JTokenType.Integer) continue;
                    int port = token.Value<int>();
                    if (port > 0 && port <= 65535) list.Add(port);
                }
            }
            return list;
        }
    }
}
