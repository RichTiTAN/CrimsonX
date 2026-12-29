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
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public sealed class TunnelObfuscator : IDisposable
    {
        private const int DecoyCount = 6;
        private const int DecoyMinBytes = 64;
        private const int DecoyMaxBytes = 768;
        private const int IceRequestCount = 2;
        private const int IceBindingRequestBytes = 100;
        private const int IceUsernameLength = 17;
        private const int IceUfragLength = 8;
        private const int IcePasswordLength = 24;
        private const int IceTiebreakerLength = 8;
        private const string IceAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        private const int BufferSize = 1600;

        private readonly Socket _local;
        private readonly TunnelKind _kind;
        private readonly bool _strongProbes;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Dictionary<EndPoint, Session> _sessions = new Dictionary<EndPoint, Session>();
        private readonly object _sessionSync = new object();
        private readonly AddressFamily _addressFamily;
        private readonly IPAddress _sourceAddress;
        private readonly IPEndPoint _target;
        private Socket _pendingUpstream;
        private Session _primary;
        private int _decoys;
        private bool _disposed;

        public int Port { get; }

        public string Target { get; }

        public string Bound { get; }

        public int Decoys => Volatile.Read(ref _decoys);

        private sealed class Session
        {
            public Session(EndPoint client, Socket upstream)
            {
                Client = client;
                Upstream = upstream;
            }

            public EndPoint Client { get; }

            public Socket Upstream { get; }

            public bool Seen;
        }

        private TunnelObfuscator(Socket local, Socket upstream, AddressFamily addressFamily, IPAddress sourceAddress,
            IPEndPoint target, TunnelKind kind, bool strongProbes, string targetText, string bound)
        {
            _local = local;
            _pendingUpstream = upstream;
            _addressFamily = addressFamily;
            _sourceAddress = sourceAddress;
            _target = target;
            _kind = kind;
            _strongProbes = strongProbes;
            Target = targetText;
            Bound = bound;
            Port = ((IPEndPoint)local.LocalEndPoint).Port;
            Task.Run(() => PumpClientAsync(_cts.Token));
        }

        public static TunnelObfuscator TryStart(TunnelKind kind, string host, int port, AdapterBinding binding, out string error)
            => TryStart(kind, host, port, binding, false, out error);

        public static TunnelObfuscator TryStart(TunnelKind kind, string host, int port, AdapterBinding binding, bool strongProbes, out string error)
        {
            error = "";
            if (port <= 0 || port > 65535)
            {
                error = "the port is not usable";
                return null;
            }
            IPAddress address = ResolveHost(host, binding);
            if (address == null)
            {
                error = $"'{host}' could not be resolved";
                return null;
            }
            var family = address.AddressFamily == AddressFamily.InterNetworkV6 ? EndpointFamily.Ipv6 : EndpointFamily.Ipv4;
            string source = AdapterBindings.SourceFor(binding, family);
            string adapter = (binding?.Name ?? "").Trim();
            bool pinned = adapter.Length > 0 && !string.Equals(adapter, "Default", StringComparison.OrdinalIgnoreCase);
            if (pinned && source.Length == 0)
            {
                error = $"the adapter '{adapter}' has no {(family == EndpointFamily.Ipv6 ? "IPv6" : "IPv4")} address for this server";
                return null;
            }
            Socket upstream = null;
            Socket local = null;
            try
            {
                var target = new IPEndPoint(address, port);
                IPAddress sourceAddress = source.Length > 0 ? IPAddress.Parse(source) : null;
                upstream = NewUpstream(address.AddressFamily, sourceAddress, target);
                local = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                local.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                string bound = source.Length > 0 ? (pinned ? $"{source} ({adapter})" : source) : "the default route";
                var relay = new TunnelObfuscator(local, upstream, address.AddressFamily, sourceAddress, target, kind, strongProbes, $"{host}:{port}", bound);
                local = null;
                upstream = null;
                return relay;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            finally
            {
                try { local?.Dispose(); } catch { }
                try { upstream?.Dispose(); } catch { }
            }
        }

        public static bool Apply(AppConfig cfg, TunnelTarget target, JObject endpoint, List<TunnelObfuscator> relays, out string error)
        {
            error = "";
            if (cfg == null || endpoint == null || relays == null) return false;
            if (!DpiBypass.Enabled(cfg)) return false;
            if (endpoint["detour"] != null) return false;
            if (AwgConfig.IsAwgEndpoint(endpoint)) return false;
            string type = endpoint["type"]?.ToString() ?? "";
            var binding = AdapterBindings.Resolve(target?.AdapterName ?? "", target?.AdapterIp ?? "");
            var created = new List<TunnelObfuscator>();
            bool strongProbes = DpiBypass.IsStrongPreset(DpiBypass.Preset(cfg));
            bool applied;
            if (type.Equals("wireguard", StringComparison.OrdinalIgnoreCase))
                applied = ApplyWireGuard(endpoint, binding, strongProbes, created, out error);
            else if (type.Equals("openvpn-client", StringComparison.OrdinalIgnoreCase))
                applied = ApplyOpenVpn(endpoint, binding, strongProbes, created, out error);
            else
                return false;
            if (!applied)
            {
                DisposeAll(created);
                return false;
            }
            endpoint.Remove("bind_interface");
            endpoint.Remove("inet4_bind_address");
            endpoint.Remove("inet6_bind_address");
            relays.AddRange(created);
            SimpleLogger.Log($"[Obfuscation] {target?.Parsed?.KindText} {string.Join(", ", created.Select(relay => relay.Target))} " +
                             $"→ {created.Count} relay(s) on 127.0.0.1:{created[0].Port} via {created[0].Bound}");
            return true;
        }

        private static bool ApplyWireGuard(JObject endpoint, AdapterBinding binding, bool strongProbes, List<TunnelObfuscator> created, out string error)
        {
            error = "";
            if (endpoint["peers"] is not JArray peers || peers.Count == 0)
            {
                error = "the config has no WireGuard peer";
                return false;
            }
            var planned = new List<(JObject Peer, string Host, int Port)>();
            foreach (var peer in peers.OfType<JObject>())
            {
                string host = peer["address"]?.ToString() ?? "";
                if (host.Length == 0)
                {
                    error = "a WireGuard peer has no address";
                    return false;
                }
                planned.Add((peer, host, ReadPort(peer["port"], 51820)));
            }
            foreach (var item in planned)
            {
                var relay = TryStart(TunnelKind.WireGuard, item.Host, item.Port, binding, strongProbes, out error);
                if (relay == null) return false;
                created.Add(relay);
            }
            for (int i = 0; i < planned.Count; i++)
            {
                planned[i].Peer["address"] = "127.0.0.1";
                planned[i].Peer["port"] = created[i].Port;
            }
            return true;
        }

        private static bool ApplyOpenVpn(JObject endpoint, AdapterBinding binding, bool strongProbes, List<TunnelObfuscator> created, out string error)
        {
            error = "";
            if (IsTcp(endpoint["network"])) return false;
            bool nested = endpoint["servers"] is JArray servers && servers.Count > 0;
            var planned = new List<(JObject Server, string Host, int Port)>();
            if (nested)
            {
                foreach (var server in ((JArray)endpoint["servers"]).OfType<JObject>())
                {
                    if (IsTcp(server["network"])) return false;
                    string host = server["server"]?.ToString() ?? "";
                    if (host.Length == 0)
                    {
                        error = "an OpenVPN server has no host";
                        return false;
                    }
                    planned.Add((server, host, ReadPort(server["server_port"], 1194)));
                }
            }
            else
            {
                string host = endpoint["server"]?.ToString() ?? "";
                if (host.Length == 0) return false;
                planned.Add((endpoint, host, ReadPort(endpoint["server_port"], 1194)));
            }
            foreach (var item in planned)
            {
                var relay = TryStart(TunnelKind.OpenVpn, item.Host, item.Port, binding, strongProbes, out error);
                if (relay == null) return false;
                created.Add(relay);
            }
            for (int i = 0; i < planned.Count; i++)
            {
                var owner = planned[i].Server;
                owner["server"] = "127.0.0.1";
                owner["server_port"] = created[i].Port;
            }
            return true;
        }

        private static void DisposeAll(List<TunnelObfuscator> relays)
        {
            foreach (var relay in relays)
            {
                try { relay.Dispose(); } catch { }
            }
            relays.Clear();
        }

        private static bool IsTcp(JToken token)
            => string.Equals(token?.ToString() ?? "", "tcp", StringComparison.OrdinalIgnoreCase);

        private static int ReadPort(JToken token, int fallback)
        {
            if (token == null) return fallback;
            return int.TryParse(token.ToString(), out int port) && port > 0 && port <= 65535 ? port : fallback;
        }

        private static IPAddress ResolveHost(string host, AdapterBinding binding)
        {
            if (string.IsNullOrWhiteSpace(host)) return null;
            if (IPAddress.TryParse(host.Trim().Trim('[', ']'), out var literal)) return literal;
            IPAddress[] addresses;
            try { addresses = Dns.GetHostAddresses(host.Trim()); }
            catch { return null; }
            bool preferIpv6 = binding != null && binding.HasV6 && !binding.HasV4;
            IPAddress fallback = null;
            foreach (var address in addresses)
            {
                if (address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    if (preferIpv6) return address;
                    fallback ??= address;
                }
                else if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    if (!preferIpv6) return address;
                    fallback ??= address;
                }
            }
            return fallback;
        }

        private static Socket NewUpstream(AddressFamily family, IPAddress source, IPEndPoint target)
        {
            var socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(source != null
                    ? new IPEndPoint(source, 0)
                    : new IPEndPoint(family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
                socket.Connect(target);
                return socket;
            }
            catch
            {
                try { socket.Dispose(); } catch { }
                throw;
            }
        }

        private Session SessionFor(EndPoint client)
        {
            Session primary = _primary;
            if (primary != null && client.Equals(primary.Client)) return primary;
            lock (_sessionSync)
            {
                if (_disposed) return null;
                if (_sessions.TryGetValue(client, out var existing))
                {
                    _primary = existing;
                    return existing;
                }
                Socket upstream;
                Socket pending = _pendingUpstream;
                if (pending != null && _sessions.Count == 0)
                {
                    _pendingUpstream = null;
                    upstream = pending;
                }
                else
                {
                    try { upstream = NewUpstream(_addressFamily, _sourceAddress, _target); }
                    catch { return null; }
                }
                var session = new Session(client, upstream);
                _sessions[client] = session;
                _primary = session;
                _ = Task.Run(() => PumpServerAsync(session, _cts.Token));
                return session;
            }
        }

        private void DropSession(Session session)
        {
            lock (_sessionSync)
            {
                if (_sessions.TryGetValue(session.Client, out var current) && ReferenceEquals(current, session))
                    _sessions.Remove(session.Client);
                if (ReferenceEquals(_primary, session)) _primary = null;
            }
            try { session.Upstream.Dispose(); } catch { }
        }

        private async Task PumpClientAsync(CancellationToken ct)
        {
            var buffer = new byte[BufferSize];
            var decoy = new byte[DecoyMaxBytes];
            var ice = _strongProbes ? new byte[IceBindingRequestBytes] : null;
            var iceUsername = _strongProbes ? new byte[IceUsernameLength] : null;
            var icePassword = _strongProbes ? new byte[IcePasswordLength] : null;
            var iceTiebreaker = _strongProbes ? new byte[IceTiebreakerLength] : null;
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            while (!ct.IsCancellationRequested)
            {
                SocketReceiveFromResult result;
                try { result = await _local.ReceiveFromAsync(buffer.AsMemory(), SocketFlags.None, from, ct).ConfigureAwait(false); }
                catch { return; }
                if (result.ReceivedBytes <= 0) continue;
                var session = SessionFor(result.RemoteEndPoint);
                if (session == null) continue;
                var data = buffer.AsMemory(0, result.ReceivedBytes);
                bool first = !session.Seen;
                session.Seen = true;
                if (first || IsHandshake(data.Span)) SendDecoys(session.Upstream, decoy, ice, iceUsername, icePassword, iceTiebreaker);
                try { await session.Upstream.SendAsync(data, SocketFlags.None, ct).ConfigureAwait(false); } catch { }
            }
        }

        private async Task PumpServerAsync(Session session, CancellationToken ct)
        {
            var buffer = new byte[BufferSize];
            while (!ct.IsCancellationRequested)
            {
                int read;
                try { read = await session.Upstream.ReceiveAsync(buffer.AsMemory(), SocketFlags.None, ct).ConfigureAwait(false); }
                catch
                {
                    if (!ct.IsCancellationRequested && !_disposed) DropSession(session);
                    return;
                }
                if (read <= 0) continue;
                try { await _local.SendToAsync(buffer.AsMemory(0, read), SocketFlags.None, session.Client, ct).ConfigureAwait(false); } catch { }
            }
        }

        private void SendDecoys(Socket upstream, byte[] decoy, byte[] ice, byte[] iceUsername, byte[] icePassword, byte[] iceTiebreaker)
        {
            if (!SendJunk(upstream, decoy, DecoyCount)) return;
            if (!_strongProbes || ice == null || iceUsername == null || icePassword == null || iceTiebreaker == null) return;
            FillIceCredentials(iceUsername, icePassword, iceTiebreaker);
            for (int i = 0; i < IceRequestCount; i++)
            {
                WriteIceBindingRequest(ice, iceUsername, icePassword, iceTiebreaker);
                try { upstream.Send(ice, 0, ice.Length, SocketFlags.None); }
                catch { return; }
                Interlocked.Increment(ref _decoys);
            }
        }

        private bool SendJunk(Socket upstream, byte[] decoy, int count)
        {
            for (int i = 0; i < count; i++)
            {
                int size = Random.Shared.Next(DecoyMinBytes, DecoyMaxBytes + 1);
                RandomNumberGenerator.Fill(decoy.AsSpan(0, size));
                try { upstream.Send(decoy, 0, size, SocketFlags.None); }
                catch { return false; }
                Interlocked.Increment(ref _decoys);
            }
            return true;
        }

        private static void FillIceCredentials(byte[] username, byte[] password, byte[] tiebreaker)
        {
            RandomNumberGenerator.Fill(username);
            for (int i = 0; i < username.Length; i++)
                username[i] = i == IceUfragLength ? (byte)':' : (byte)IceAlphabet[username[i] & 63];
            RandomNumberGenerator.Fill(password);
            for (int i = 0; i < password.Length; i++)
                password[i] = (byte)IceAlphabet[password[i] & 63];
            RandomNumberGenerator.Fill(tiebreaker);
        }

        internal static void WriteIceBindingRequest(byte[] packet, ReadOnlySpan<byte> username, ReadOnlySpan<byte> password, ReadOnlySpan<byte> tiebreaker)
        {
            packet[0] = 0x00;
            packet[1] = 0x01;
            packet[2] = 0x00;
            packet[3] = 0x48;
            packet[4] = 0x21;
            packet[5] = 0x12;
            packet[6] = 0xA4;
            packet[7] = 0x42;
            RandomNumberGenerator.Fill(packet.AsSpan(8, 12));
            packet[20] = 0x00;
            packet[21] = 0x06;
            packet[22] = 0x00;
            packet[23] = 0x11;
            username.CopyTo(packet.AsSpan(24, IceUsernameLength));
            packet[41] = 0x00;
            packet[42] = 0x00;
            packet[43] = 0x00;
            packet[44] = 0x00;
            packet[45] = 0x24;
            packet[46] = 0x00;
            packet[47] = 0x04;
            packet[48] = 0x7E;
            packet[49] = 0x7F;
            packet[50] = 0x00;
            packet[51] = 0xFF;
            packet[52] = 0x80;
            packet[53] = 0x2A;
            packet[54] = 0x00;
            packet[55] = 0x08;
            tiebreaker.CopyTo(packet.AsSpan(56, IceTiebreakerLength));
            packet[64] = 0x00;
            packet[65] = 0x25;
            packet[66] = 0x00;
            packet[67] = 0x00;
            HMACSHA1.HashData(password, packet.AsSpan(0, 68), packet.AsSpan(72, 20));
            packet[68] = 0x00;
            packet[69] = 0x08;
            packet[70] = 0x00;
            packet[71] = 0x14;
            packet[2] = 0x00;
            packet[3] = 0x50;
            uint fingerprint = Crc32(packet.AsSpan(0, 92)) ^ 0x5354554EU;
            packet[92] = 0x80;
            packet[93] = 0x28;
            packet[94] = 0x00;
            packet[95] = 0x04;
            packet[96] = (byte)(fingerprint >> 24);
            packet[97] = (byte)(fingerprint >> 16);
            packet[98] = (byte)(fingerprint >> 8);
            packet[99] = (byte)fingerprint;
        }

        private static uint Crc32(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte value in data)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320U : 0U);
            }
            return ~crc;
        }

        private bool IsHandshake(ReadOnlySpan<byte> data)
        {
            if (_kind == TunnelKind.WireGuard)
                return data.Length == 148 && data[0] == 0x01 && data[1] == 0x00 && data[2] == 0x00 && data[3] == 0x00;
            if (_kind == TunnelKind.Masque)
                return data.Length >= 5 && (data[0] & 0x80) != 0 && (data[0] & 0x40) != 0 && (data[0] & 0x30) == 0;
            if (_kind == TunnelKind.OpenVpn)
                return data.Length >= 2 && ((data[0] >> 3) == 7 || (data[0] >> 3) == 10);
            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts.Cancel(); } catch { }
            try { _local.Dispose(); } catch { }
            Session[] sessions;
            Socket pending;
            lock (_sessionSync)
            {
                sessions = _sessions.Values.ToArray();
                _sessions.Clear();
                _primary = null;
                pending = _pendingUpstream;
                _pendingUpstream = null;
            }
            foreach (var session in sessions)
            {
                try { session.Upstream.Dispose(); } catch { }
            }
            try { pending?.Dispose(); } catch { }
            try { _cts.Dispose(); } catch { }
        }
    }
}
