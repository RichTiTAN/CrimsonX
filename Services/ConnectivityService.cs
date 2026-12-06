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
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CrimsonX.Services
{
    public readonly struct AdapterSnapshot
    {
        public AdapterSnapshot(
            string name,
            string description,
            NetworkInterfaceType type,
            bool isUp,
            IEnumerable<string>? ipv4Addresses = null,
            IEnumerable<string>? ipv4Gateways = null)
        {
            Name          = name ?? "";
            Description   = description ?? "";
            Type          = type;
            IsUp          = isUp;
            Ipv4Addresses = ipv4Addresses?.ToArray() ?? Array.Empty<string>();
            Ipv4Gateways  = ipv4Gateways?.ToArray()  ?? Array.Empty<string>();
        }

        public string                  Name          { get; }
        public string                  Description   { get; }
        public NetworkInterfaceType    Type          { get; }
        public bool                    IsUp          { get; }
        public string[]                Ipv4Addresses { get; }
        public string[]                Ipv4Gateways  { get; }
    }

    public static class ConnectivityService
    {
        private static readonly object SnapshotLock = new object();
        private static readonly TimeSpan SnapshotTtl = TimeSpan.FromSeconds(1);
        private static List<AdapterSnapshot>? _snapshotCache;
        private static DateTime _snapshotStamp;

        private static readonly string[] VirtualMarkers =
        {
            "virtual", "vethernet", "hyper-v", "wsl", "docker", "vmware", "virtualbox",
            "loopback", "pseudo", "wintun", "tap-", "tun ", "tunnel", "vpn", "wireguard", "bluetooth"
        };

        public static bool HasUsableConnection() => HasUsableConnection(Snapshot());

        public static IEnumerable<AdapterSnapshot> Snapshot()
        {
            lock (SnapshotLock)
            {
                if (_snapshotCache != null && DateTime.UtcNow - _snapshotStamp < SnapshotTtl)
                    return _snapshotCache;
            }
            var fresh = BuildSnapshot();
            lock (SnapshotLock)
            {
                _snapshotCache = fresh;
                _snapshotStamp = DateTime.UtcNow;
            }
            return fresh;
        }

        private static List<AdapterSnapshot> BuildSnapshot()
        {
            NetworkInterface[] nics;
            try
            {
                nics = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return new List<AdapterSnapshot>();
            }
            var list = new List<AdapterSnapshot>(nics.Length);
            foreach (var nic in nics)
            {
                try
                {
                    var props = nic.GetIPProperties();
                    var addresses = props.UnicastAddresses
                        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                        .Select(a => a.Address.ToString());
                    var gateways = props.GatewayAddresses
                        .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork)
                        .Select(g => g.Address.ToString());
                    list.Add(new AdapterSnapshot(
                        nic.Name,
                        nic.Description,
                        nic.NetworkInterfaceType,
                        nic.OperationalStatus == OperationalStatus.Up,
                        addresses,
                        gateways));
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log(ex);
                }
            }
            return list;
        }

        public static bool HasUsableConnection(IEnumerable<AdapterSnapshot> adapters)
        {
            if (adapters == null) return false;
            foreach (var adapter in adapters)
            {
                if (!adapter.IsUp) continue;
                if (adapter.Type == NetworkInterfaceType.Loopback ||
                    adapter.Type == NetworkInterfaceType.Tunnel) continue;
                if (IsVirtual(adapter)) continue;
                if (!HasRoutableIpv4(adapter)) continue;
                if (!HasIpv4Gateway(adapter)) continue;
                return true;
            }
            return false;
        }

        private static bool IsVirtual(AdapterSnapshot adapter) =>
            VirtualMarkers.Any(marker =>
                adapter.Name.Contains(marker, StringComparison.OrdinalIgnoreCase) ||
                adapter.Description.Contains(marker, StringComparison.OrdinalIgnoreCase));

        private static bool HasRoutableIpv4(AdapterSnapshot adapter) =>
            adapter.Ipv4Addresses.Any(ip =>
                !ip.StartsWith("127.", StringComparison.Ordinal) &&
                !ip.StartsWith("169.254.", StringComparison.Ordinal) &&
                ip != "0.0.0.0");

        private static bool HasIpv4Gateway(AdapterSnapshot adapter) =>
            adapter.Ipv4Gateways.Any(gw => !string.IsNullOrWhiteSpace(gw) && gw != "0.0.0.0");
    }
}
