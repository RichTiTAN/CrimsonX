/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;

namespace CrimsonX.Services
{
    internal static class TunnelTrafficWatch
    {
        internal const int ActivityBytes = 4096;

        private const double TickSeconds = 1.5;

        private static readonly object Sync = new object();

        private static readonly Dictionary<string, InterfaceSample> Interfaces =
            new Dictionary<string, InterfaceSample>(StringComparer.Ordinal);

        private static long _lastActivityTicks;

        private static double _bytesPerSecond;

        internal sealed class InterfaceSample
        {
            public string Address = "";

            public long Sent;

            public long Received;
        }

        internal static double BytesPerSec
        {
            get { lock (Sync) return _bytesPerSecond; }
        }

        internal static void RecordThroughput(long bytesInTick)
        {
            if (bytesInTick <= 0) return;
            double instant = bytesInTick / TickSeconds;
            lock (Sync)
            {
                _bytesPerSecond = _bytesPerSecond <= 0 ? instant : (_bytesPerSecond + instant) / 2;
                if (bytesInTick >= ActivityBytes) _lastActivityTicks = DateTime.UtcNow.Ticks;
            }
        }

        internal static void SampleInterface(string key, string localIp)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(localIp)) return;
            long sent;
            long received;
            try
            {
                var nic = FindInterface(localIp);
                if (nic == null) return;
                var stats = nic.GetIPStatistics();
                sent = stats.BytesSent;
                received = stats.BytesReceived;
            }
            catch { return; }
            lock (Sync)
            {
                if (Interfaces.TryGetValue(key, out var previous) && previous.Address == localIp)
                {
                    long delta = Math.Max(0, sent - previous.Sent) + Math.Max(0, received - previous.Received);
                    if (delta >= ActivityBytes) _lastActivityTicks = DateTime.UtcNow.Ticks;
                }
                Interfaces[key] = new InterfaceSample { Address = localIp, Sent = sent, Received = received };
            }
        }

        internal static bool SawActivityWithin(int milliseconds)
        {
            lock (Sync)
            {
                if (_lastActivityTicks <= 0) return false;
                double age = (DateTime.UtcNow.Ticks - _lastActivityTicks) / (double)TimeSpan.TicksPerMillisecond;
                return age <= Math.Max(0, milliseconds);
            }
        }

        internal static void Reset()
        {
            lock (Sync)
            {
                Interfaces.Clear();
                _lastActivityTicks = 0;
                _bytesPerSecond = 0;
            }
        }

        private static NetworkInterface FindInterface(string localIp)
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address != null && unicast.Address.ToString() == localIp) return nic;
                }
            }
            return null;
        }
    }
}
