/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CrimsonX.Services
{
    public sealed class ExitLocationRow
    {
        public string Code { get; init; } = "";

        public string Source { get; init; } = "";

        public string DisplayName { get; init; } = "";

        public CountryNode? Own { get; init; }

        public bool IsProton => string.Equals(Source, "PROTON", StringComparison.OrdinalIgnoreCase);
    }

    public static class ExitLocationList
    {
        private static readonly StringComparer PersianNames =
            StringComparer.Create(CultureInfo.GetCultureInfo("fa-IR"), ignoreCase: true);

        public static List<ExitLocationRow> Build(
            IEnumerable<CountryNode>? own,
            IEnumerable<string>? proton,
            bool persian,
            string keepCode = "")
        {
            string keep = (keepCode ?? "").Trim().ToUpperInvariant();
            var ownByCode = new Dictionary<string, CountryNode>(StringComparer.OrdinalIgnoreCase);
            if (own != null)
            {
                foreach (var node in own)
                {
                    if (node == null || node.Code.Length != 2) continue;
                    string code = node.Code.Trim().ToUpperInvariant();
                    if (ownByCode.ContainsKey(code)) continue;
                    ownByCode[code] = node;
                }
            }
            var protonCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (proton != null)
            {
                foreach (string code in proton)
                {
                    if (string.IsNullOrWhiteSpace(code)) continue;
                    string trimmed = code.Trim().ToUpperInvariant();
                    if (trimmed.Length == 2) protonCodes.Add(trimmed);
                }
            }
            if (keep.Length == 2)
            {
                // keep the saved country visible even when the continent filter hides it
                if (!ownByCode.ContainsKey(keep) && CountryExitFeed.NodeFor(keep) is { } keepNode)
                    ownByCode[keep] = keepNode;
            }

            var codes = new HashSet<string>(ownByCode.Keys, StringComparer.OrdinalIgnoreCase);
            codes.UnionWith(protonCodes);

            var rows = new List<ExitLocationRow>(codes.Count * 2);
            foreach (string code in codes.OrderBy(code => Name(code, ownByCode, persian),
                                                    persian ? PersianNames : StringComparer.OrdinalIgnoreCase))
            {
                if (ownByCode.TryGetValue(code, out var node))
                {
                    rows.Add(new ExitLocationRow
                    {
                        Code = code,
                        Source = "DEFAULT",
                        DisplayName = CountryExitFeed.DisplayName(node, persian),
                        Own = node,
                    });
                }
                if (protonCodes.Contains(code))
                {
                    rows.Add(new ExitLocationRow
                    {
                        Code = code,
                        Source = "PROTON",
                        DisplayName = Proton.ProtonLocations.DisplayName(code, persian),
                    });
                }
            }
            return rows;
        }

        private static string Name(string code, Dictionary<string, CountryNode> own, bool persian)
        {
            if (own.TryGetValue(code, out var node)) return CountryExitFeed.DisplayName(node, persian) ?? code;
            return Proton.ProtonLocations.DisplayName(code, persian) ?? code;
        }
    }
}
