/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Globalization;

namespace CrimsonX.Services
{
    public static class TunProfile
    {
        public const string DefaultInterfaceName = "CrimsonX";

        public const string AddressPrefix = "172.18.0.1/30";

        public const string Ipv6AddressPrefix = "fdfe:6f6e:1::1/126";

        public const string DeviceDescriptionMarker = "sing-tun";

        public static string InterfaceName { get; private set; } = DefaultInterfaceName;

        internal static void ResetInterfaceName() => InterfaceName = DefaultInterfaceName;

        internal static void NextInterfaceName() => InterfaceName = NextName(InterfaceName);

        internal static string NextName(string current)
        {
            int next = 2;
            string prefix = DefaultInterfaceName + "-";
            if (!string.IsNullOrEmpty(current)
                && current.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(current.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                && parsed >= 1 && parsed < 999)
            {
                next = parsed + 1;
            }
            return prefix + next.ToString(CultureInfo.InvariantCulture);
        }
    }
}
