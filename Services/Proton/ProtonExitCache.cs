/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CrimsonX.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services.Proton
{
    internal static class ProtonExitCache
    {
        internal sealed class Session
        {
            public byte[] Seed { get; init; } = Array.Empty<byte>();
            public string Uid { get; init; } = "";
            public string RefreshToken { get; init; } = "";
        }

        private static string CachePath(AppConfig? config, string name)
        {
            string baseDir = config?.BaseDir ?? "";
            if (baseDir.Length == 0) baseDir = AppContext.BaseDirectory;
            return Path.Combine(baseDir, "Data", "cache", name);
        }

        private static string SessionPath(AppConfig? config) => CachePath(config, "proton-session.json");

        private static string NodesPath(AppConfig? config) => CachePath(config, "proton-nodes.json");

        private static string LegacyPath(AppConfig? config) => CachePath(config, "proton-exit.json");

        private static void RemoveLegacy(AppConfig? config)
        {
            try
            {
                string path = LegacyPath(config);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        public static Session? LoadSession(AppConfig? config)
        {
            try
            {
                string? text = ConfigCache.LoadStringUncached(SessionPath(config));
                if (string.IsNullOrWhiteSpace(text)) return null;
                var root = JObject.Parse(text);
                byte[] seed = Array.Empty<byte>();
                string encoded = root["seed"]?.ToString() ?? "";
                if (encoded.Length > 0)
                {
                    try { seed = Convert.FromBase64String(encoded); }
                    catch { seed = Array.Empty<byte>(); }
                }
                return new Session
                {
                    Seed = seed,
                    Uid = root["uid"]?.ToString() ?? "",
                    RefreshToken = root["refreshToken"]?.ToString() ?? ""
                };
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the cached session could not be read: {ex.Message}");
                return null;
            }
        }

        public static void SaveSession(AppConfig? config, byte[] seed, string uid, string refreshToken)
        {
            if (seed == null || seed.Length != 32) return;
            try
            {
                var root = new JObject
                {
                    ["seed"] = Convert.ToBase64String(seed),
                    ["uid"] = uid ?? "",
                    ["refreshToken"] = refreshToken ?? ""
                };
                ConfigCache.SaveStringUncached(SessionPath(config), root.ToString(Formatting.None));
                RemoveLegacy(config);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the session could not be cached: {ex.Message}");
            }
        }

        public static void SaveDirectory(AppConfig? config, IReadOnlyList<ProtonNode>? nodes)
        {
            if (nodes == null) return;
            try
            {
                ConfigCache.SaveStringUncached(NodesPath(config), EncodeNodes(nodes));
                RemoveLegacy(config);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the directory could not be cached: {ex.Message}");
            }
        }

        public static void ClearSession(AppConfig? config)
        {
            try
            {
                string path = SessionPath(config);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the cached session could not be removed: {ex.Message}");
            }
        }

        public static void Clear(AppConfig? config)
        {
            try
            {
                foreach (string path in new[] { SessionPath(config), NodesPath(config), LegacyPath(config) })
                {
                    if (File.Exists(path)) File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the cached session could not be removed: {ex.Message}");
            }
        }

        public static bool HasDirectory(AppConfig? config)
        {
            RemoveLegacy(config);
            try
            {
                string path = NodesPath(config);
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch { return false; }
        }

        public static List<ProtonNode> LoadNodes(AppConfig? config)
            => DecodeNodes(ConfigCache.LoadStringUncached(NodesPath(config)));

        public static List<string> LoadCodes(AppConfig? config)
        {
            var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string? json = ConfigCache.LoadStringUncached(NodesPath(config));
                if (string.IsNullOrWhiteSpace(json)) return codes.ToList();
                using var text = new StringReader(json);
                using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.PropertyName) continue;
                    string prop = (string?)reader.Value ?? "";
                    if (string.Equals(prop, "codes", StringComparison.Ordinal))
                    {
                        if (!reader.Read() || reader.TokenType != JsonToken.StartArray) break;
                        while (reader.Read())
                        {
                            if (reader.TokenType == JsonToken.EndArray) break;
                            if (reader.TokenType == JsonToken.String && reader.Value is string code && code.Length == 2)
                                codes.Add(code.ToUpperInvariant());
                        }
                        break;
                    }
                    if (!reader.Read()) break;
                    if (reader.TokenType is JsonToken.StartObject or JsonToken.StartArray) reader.Skip();
                }
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the cached directory could not be read: {ex.Message}");
            }
            return codes.ToList();
        }

        internal static string EncodeNodes(IReadOnlyList<ProtonNode> nodes)
        {
            using var sw = new StringWriter();
            using (var writer = new JsonTextWriter(sw) { Formatting = Formatting.None })
            {
                writer.WriteStartObject();
                writer.WritePropertyName("v");
                writer.WriteValue(1);
                writer.WritePropertyName("fetchedUtc");
                writer.WriteValue(DateTime.UtcNow);
                writer.WritePropertyName("codes");
                writer.WriteStartArray();
                foreach (string code in ProtonDirectory.Countries(nodes)) writer.WriteValue(code);
                writer.WriteEndArray();
                writer.WritePropertyName("nodes");
                writer.WriteStartArray();
                foreach (var node in nodes)
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("lid");
                    writer.WriteValue(node.LogicalId);
                    writer.WritePropertyName("pid");
                    writer.WriteValue(node.PhysicalId);
                    writer.WritePropertyName("ep");
                    writer.WriteValue(node.Endpoint);
                    writer.WritePropertyName("pt");
                    writer.WriteValue(node.Port);
                    writer.WritePropertyName("pk");
                    writer.WriteValue(node.PublicKey);
                    writer.WritePropertyName("cc");
                    writer.WriteValue(node.Country);
                    writer.WritePropertyName("ci");
                    writer.WriteValue(node.City);
                    writer.WritePropertyName("nm");
                    writer.WriteValue(node.Name);
                    writer.WritePropertyName("ld");
                    writer.WriteValue(node.Load);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            return sw.ToString();
        }

        internal static List<ProtonNode> DecodeNodes(string? json)
        {
            var nodes = new List<ProtonNode>();
            if (string.IsNullOrWhiteSpace(json)) return nodes;
            try
            {
                using var text = new StringReader(json);
                using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.PropertyName
                        || !string.Equals((string?)reader.Value, "nodes", StringComparison.Ordinal))
                        continue;
                    if (!reader.Read() || reader.TokenType != JsonToken.StartArray) break;
                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonToken.EndArray) break;
                        if (reader.TokenType != JsonToken.StartObject)
                        {
                            reader.Skip();
                            continue;
                        }
                        var obj = JObject.Load(reader);
                        var node = ReadNode(obj);
                        if (node != null) nodes.Add(node);
                    }
                    break;
                }
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the cached directory could not be read: {ex.Message}");
            }
            return nodes;
        }

        private static ProtonNode? ReadNode(JObject obj)
        {
            string logical = obj["lid"]?.ToString() ?? "";
            string endpoint = obj["ep"]?.ToString() ?? "";
            string key = obj["pk"]?.ToString() ?? "";
            if (logical.Length == 0 || endpoint.Length == 0 || key.Length == 0) return null;
            int port = (int?)obj["pt"] ?? 0;
            if (port < 1 || port > 65535) return null;
            return new ProtonNode
            {
                LogicalId = logical,
                PhysicalId = obj["pid"]?.ToString() ?? "",
                Endpoint = endpoint,
                Port = port,
                PublicKey = key,
                Country = obj["cc"]?.ToString() ?? "",
                City = obj["ci"]?.ToString() ?? "",
                Name = obj["nm"]?.ToString() ?? "",
                Load = Math.Clamp((int?)obj["ld"] ?? 100, 0, 100)
            };
        }
    }
}
