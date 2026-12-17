/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;

namespace CrimsonX.Services
{
    public static class WarpObfuscation
    {
        private static readonly (string Host, int Port)[] MasqueV4 =
        {
            ("162.159.198.1", 443),
            ("162.159.198.2", 443),
            ("162.159.193.1", 443),
            ("162.159.192.1", 443)
        };

        private static readonly (string Host, int Port)[] MasqueV6 =
        {
            ("2606:4700:103::a29f:c601", 443),
            ("2606:4700:103::a29f:c602", 443),
            ("2606:4700:103::a29f:c101", 443),
            ("2606:4700:103::a29f:c001", 443)
        };

        private static readonly (string Host, int Port)[] WireGuardV4 =
        {
            ("162.159.192.1", 2408),
            ("162.159.193.1", 2408),
            ("162.159.192.2", 2408),
            ("162.159.195.1", 2408)
        };

        private static readonly (string Host, int Port)[] WireGuardV6 =
        {
            ("2606:4700:d0::a29f:c001", 2408),
            ("2606:4700:d0::a29f:c101", 2408)
        };

        public static TunnelKind? UdpKind(string? protocol, string? engine)
        {
            string value = WarpProtocols.ForEngine(protocol, engine);
            if (string.Equals(value, WarpProtocols.MasqueH3, StringComparison.Ordinal))
                return WarpEngines.UsesUsque(engine) ? TunnelKind.Masque : null;
            if (string.Equals(value, WarpProtocols.Wg, StringComparison.Ordinal) && !WarpEngines.UsesUsque(engine))
                return TunnelKind.WireGuard;
            return null;
        }

        public static bool UsesFragment(string? protocol, string? engine)
            => !WarpEngines.UsesUsque(engine)
                && string.Equals(WarpProtocols.ForEngine(protocol, engine), WarpProtocols.MasqueH2, StringComparison.Ordinal);

        public static bool UsesHttp3(string? protocol, string? engine)
        {
            string value = WarpProtocols.ForEngine(protocol, engine);
            return string.Equals(value, WarpProtocols.MasqueH3, StringComparison.Ordinal)
                || string.Equals(value, WarpProtocols.Gool, StringComparison.Ordinal)
                || string.Equals(value, WarpProtocols.Mim, StringComparison.Ordinal);
        }

        public static string OpenerFor(string? protocol, string? engine, bool dpiBypass, string? preset)
        {
            if (WarpEngines.UsesUsque(engine)) return "";
            if (!dpiBypass) return "off";
            if (!UsesHttp3(protocol, engine)) return "";
            return DpiBypass.IsStrongPreset(preset) ? "stun" : "";
        }

        public static (string Size, string Delay) FragmentTuning(string? preset)
        {
            switch (DpiBypass.NormalizePreset(preset))
            {
                case DpiBypass.Light: return ("12-24", "1-3");
                case DpiBypass.Strong: return ("4-8", "6-16");
                default: return ("8-16", "2-10");
            }
        }

        public static (string Host, int Port)? Target(string? protocol, string? engine, string? family, int attempt)
        {
            bool v6 = string.Equals(family, "v6", StringComparison.OrdinalIgnoreCase);
            TunnelKind? kind = UdpKind(protocol, engine);
            (string Host, int Port)[] list;
            if (kind == TunnelKind.Masque) list = v6 ? MasqueV6 : MasqueV4;
            else if (kind == TunnelKind.WireGuard) list = v6 ? WireGuardV6 : WireGuardV4;
            else return null;
            if (list.Length == 0) return null;
            int index = attempt % list.Length;
            if (index < 0) index = 0;
            return list[index];
        }
    }
}
