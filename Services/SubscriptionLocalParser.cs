/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace CrimsonX.Services
{
    public sealed class SubscriptionLocalParseResult
    {
        public List<string> Configs { get; } = new();
        public int InvalidCount { get; set; }
        public int DuplicateCount { get; set; }
    }

    public static class SubscriptionLocalParser
    {
        public static SubscriptionLocalParseResult Parse(string text)
        {
            var result = new SubscriptionLocalParseResult();
            string source = (text ?? "").Trim();
            if (source.Length == 0) return result;

            if (LooksLikeSingleConfig(source))
            {
                AddConfig(result, source);
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string block in Blocks(source))
            {
                if (LooksLikeSingleConfig(block) && AppCustomConfigStore.IsUsableConfig(block, out _))
                {
                    AddConfig(result, block, seen);
                    continue;
                }
                foreach (string rawLine in block.Split('\n'))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)
                        || line.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (AppCustomConfigStore.IsUsableConfig(line, out _))
                        AddConfig(result, line, seen);
                    else
                        result.InvalidCount++;
                }
            }
            return result;
        }

        private static bool LooksLikeSingleConfig(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length == 0 || !AppCustomConfigStore.IsUsableConfig(value, out _)) return false;
            if (!value.Contains('\n')) return true;
            if (value.StartsWith("{", StringComparison.Ordinal)) return true;
            return TunnelConfigParser.LooksLikeTunnel(value);
        }

        private static IEnumerable<string> Blocks(string source)
        {
            string normalized = source.Replace("\r\n", "\n").Replace('\r', '\n');
            var current = new StringBuilder();
            foreach (string rawLine in normalized.Split('\n'))
            {
                string line = rawLine.TrimEnd();
                if (line.Trim().Length == 0)
                {
                    if (current.Length > 0)
                    {
                        yield return current.ToString().Trim();
                        current.Clear();
                    }
                    continue;
                }
                current.Append(line).Append('\n');
            }
            if (current.Length > 0) yield return current.ToString().Trim();
        }

        private static void AddConfig(SubscriptionLocalParseResult result, string raw)
            => AddConfig(result, raw, new HashSet<string>(StringComparer.Ordinal));

        private static void AddConfig(SubscriptionLocalParseResult result, string raw, HashSet<string> seen)
        {
            if (result.Configs.Count >= AppSubscriptionStore.MaxConfigsPerSubscription) return;
            string text = (raw ?? "").Trim();
            if (text.Length == 0) return;
            string key = XrayLinkParser.ConfigIdentity(text);
            if (key.Length == 0) key = text;
            if (!seen.Add(key))
            {
                result.DuplicateCount++;
                return;
            }
            result.Configs.Add(text);
        }
    }
}
