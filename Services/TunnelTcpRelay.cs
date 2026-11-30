/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public sealed class TunnelTcpRelay : IDisposable
    {
        private const int BufferSize = 16384;

        private readonly TcpListener _listener;
        private readonly string _host;
        private readonly int _port;
        private readonly AdapterBinding _binding;
        private readonly DpiRelayPlan _plan;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly List<Socket> _clients = new List<Socket>();
        private readonly object _sync = new object();
        private bool _disposed;

        public int Port { get; }

        public string Target { get; }

        public string Bound { get; }

        private TunnelTcpRelay(TcpListener listener, string host, int port, AdapterBinding binding, DpiRelayPlan plan, string bound)
        {
            _listener = listener;
            _host = host;
            _port = port;
            _binding = binding;
            _plan = plan;
            Target = $"{host}:{port}";
            Bound = bound;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public static TunnelTcpRelay TryStart(string host, int port, AdapterBinding binding, string preset, out string error)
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
            TcpListener listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start(64);
                string bound = source.Length > 0 ? (pinned ? $"{source} ({adapter})" : source) : "the default route";
                var relay = new TunnelTcpRelay(listener, host, port, binding, DpiBypass.RelayPlan(preset), bound);
                listener = null;
                return relay;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            finally
            {
                try { listener?.Stop(); } catch { }
            }
        }

        public static bool Apply(AppConfig cfg, TunnelTarget target, JObject endpoint, List<TunnelTcpRelay> relays, out string error)
        {
            error = "";
            if (cfg == null || endpoint == null || relays == null) return false;
            if (!DpiBypass.Enabled(cfg)) return false;
            if (endpoint["detour"] != null) return false;
            if (AwgConfig.IsAwgEndpoint(endpoint)) return false;
            string type = endpoint["type"]?.ToString() ?? "";
            if (!type.Equals("openvpn-client", StringComparison.OrdinalIgnoreCase)) return false;
            var planned = Plan(endpoint, out bool allTcp);
            if (!allTcp || planned.Count == 0) return false;
            var binding = AdapterBindings.Resolve(target?.AdapterName ?? "", target?.AdapterIp ?? "");
            string preset = DpiBypass.Preset(cfg);
            var created = new List<TunnelTcpRelay>();
            foreach (var item in planned)
            {
                var relay = TryStart(item.Host, item.Port, binding, preset, out error);
                if (relay == null)
                {
                    foreach (var made in created) { try { made.Dispose(); } catch { } }
                    return false;
                }
                created.Add(relay);
            }
            for (int i = 0; i < planned.Count; i++)
            {
                planned[i].Owner["server"] = "127.0.0.1";
                planned[i].Owner["server_port"] = created[i].Port;
            }
            endpoint.Remove("bind_interface");
            endpoint.Remove("inet4_bind_address");
            endpoint.Remove("inet6_bind_address");
            relays.AddRange(created);
            var targets = new List<string>();
            foreach (var relay in created) targets.Add(relay.Target);
            SimpleLogger.Log($"[DPI] {target?.Parsed?.KindText} {string.Join(", ", targets)} → " +
                             $"{created.Count} relay(s) on 127.0.0.1:{created[0].Port} via {created[0].Bound}");
            return true;
        }

        private static List<RelayTarget> Plan(JObject endpoint, out bool allTcp)
        {
            var planned = new List<RelayTarget>();
            allTcp = true;
            string network = (endpoint["network"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (endpoint["servers"] is JArray servers && servers.Count > 0)
            {
                foreach (var server in servers.OfType<JObject>())
                {
                    string serverNetwork = (server["network"]?.ToString() ?? network).Trim().ToLowerInvariant();
                    if (serverNetwork != "tcp") { allTcp = false; continue; }
                    string host = server["server"]?.ToString() ?? "";
                    if (host.Length == 0) { allTcp = false; continue; }
                    planned.Add(new RelayTarget(server, host, ReadPort(server["server_port"], 1194)));
                }
                return planned;
            }
            if (network != "tcp") { allTcp = false; return planned; }
            string directHost = endpoint["server"]?.ToString() ?? "";
            if (directHost.Length == 0) { allTcp = false; return planned; }
            planned.Add(new RelayTarget(endpoint, directHost, ReadPort(endpoint["server_port"], 1194)));
            return planned;
        }

        private sealed class RelayTarget
        {
            public RelayTarget(JObject owner, string host, int port)
            {
                Owner = owner;
                Host = host;
                Port = port;
            }

            public JObject Owner { get; }

            public string Host { get; }

            public int Port { get; }
        }

        private static int ReadPort(JToken token, int fallback)
        {
            if (token == null) return fallback;
            return int.TryParse(token.ToString(), out int port) && port > 0 && port <= 65535 ? port : fallback;
        }

        private async Task<Socket> ConnectAsync(CancellationToken ct)
        {
            IPAddress[] addresses = IPAddress.TryParse(_host.Trim().Trim('[', ']'), out var literal)
                ? new[] { literal }
                : await Dns.GetHostAddressesAsync(_host.Trim(), ct).ConfigureAwait(false);
            var address = PickAddress(addresses, _binding);
            if (address == null) throw new SocketException((int)SocketError.HostNotFound);
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            string source = AdapterBindings.SourceFor(_binding,
                address.AddressFamily == AddressFamily.InterNetworkV6 ? EndpointFamily.Ipv6 : EndpointFamily.Ipv4);
            if (source.Length > 0) socket.Bind(new IPEndPoint(IPAddress.Parse(source), 0));
            await socket.ConnectAsync(new IPEndPoint(address, _port), ct).ConfigureAwait(false);
            return socket;
        }

        private static async Task PumpAsync(Socket from, Socket to, Session session, CancellationToken ct)
        {
            var buffer = new byte[BufferSize];
            while (!ct.IsCancellationRequested)
            {
                int read;
                try { read = await from.ReceiveAsync(buffer.AsMemory(), SocketFlags.None, ct).ConfigureAwait(false); }
                catch { return; }
                if (read <= 0) return;
                try
                {
                    if (session == null)
                        await to.SendAsync(buffer.AsMemory(0, read), SocketFlags.None, ct).ConfigureAwait(false);
                    else
                        await SendSegmentedAsync(to, buffer, read, session, ct).ConfigureAwait(false);
                }
                catch { return; }
            }
        }

        private static async Task SendSegmentedAsync(Socket to, byte[] buffer, int length, Session session, CancellationToken ct)
        {
            var splits = SplitPoints(buffer.AsSpan(0, length), session.Plan, session.Chunks, out _);
            int start = 0;
            foreach (int split in splits)
            {
                if (split <= start || split >= length) continue;
                await to.SendAsync(buffer.AsMemory(start, split - start), SocketFlags.None, ct).ConfigureAwait(false);
                if (session.Plan.DelayMs > 0) await Task.Delay(session.Plan.DelayMs, ct).ConfigureAwait(false);
                start = split;
            }
            if (start < length)
                await to.SendAsync(buffer.AsMemory(start, length - start), SocketFlags.None, ct).ConfigureAwait(false);
            session.Chunks++;
        }

        internal static List<int> SplitPoints(ReadOnlySpan<byte> data, DpiRelayPlan plan, int chunkIndex, out bool sni)
        {
            var points = new List<int>();
            sni = false;
            if (plan == null || data.Length < 2 || chunkIndex >= plan.MaxChunks) return points;
            int hello = FindClientHello(data);
            if (hello >= 0 && plan.SplitServerName)
            {
                ServerNameOffsets(data, hello, points);
                if (points.Count > plan.MaxSplits) points.RemoveRange(plan.MaxSplits, points.Count - plan.MaxSplits);
                sni = points.Count > 0;
            }
            if (points.Count == 0 && chunkIndex == 0)
            {
                int count = Math.Min(plan.MaxSplits, 2);
                for (int i = 1; i <= count; i++)
                {
                    int at = data.Length * i / (count + 1);
                    if (at > 0 && at < data.Length) points.Add(at);
                }
            }
            points.Sort();
            return points;
        }

        private static int FindClientHello(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i + 9 < data.Length; i++)
            {
                if (data[i] != 0x16 || data[i + 1] != 0x03 || data[i + 2] > 0x04) continue;
                int recordLength = (data[i + 3] << 8) | data[i + 4];
                if (recordLength <= 0 || i + 5 + recordLength > data.Length) continue;
                if (data[i + 5] != 0x01) continue;
                return i;
            }
            return -1;
        }

        private static void ServerNameOffsets(ReadOnlySpan<byte> data, int hello, List<int> points)
        {
            try
            {
                int pos = hello + 5 + 4 + 2 + 32;
                if (pos >= data.Length) return;
                pos += 1 + data[pos];
                if (pos + 2 > data.Length) return;
                pos += 2 + ((data[pos] << 8) | data[pos + 1]);
                if (pos >= data.Length) return;
                pos += 1 + data[pos];
                if (pos + 2 > data.Length) return;
                int extensionsEnd = Math.Min(data.Length, pos + 2 + ((data[pos] << 8) | data[pos + 1]));
                pos += 2;
                while (pos + 4 <= extensionsEnd)
                {
                    int type = (data[pos] << 8) | data[pos + 1];
                    int length = (data[pos + 2] << 8) | data[pos + 3];
                    int body = pos + 4;
                    if (type == 0 && body + 2 <= extensionsEnd)
                    {
                        int listEnd = Math.Min(extensionsEnd, body + 2 + ((data[body] << 8) | data[body + 1]));
                        int entry = body + 2;
                        while (entry + 3 <= listEnd)
                        {
                            int nameType = data[entry];
                            int nameLength = (data[entry + 1] << 8) | data[entry + 2];
                            int name = entry + 3;
                            if (nameType == 0 && name + nameLength <= listEnd)
                            {
                                for (int i = name; i + 1 < name + nameLength; i++)
                                {
                                    if (data[i] != '.') continue;
                                    int at = i + 1;
                                    if (at > hello && at < data.Length && !points.Contains(at)) points.Add(at);
                                }
                                if (points.Count == 0 && nameLength > 2)
                                {
                                    int at = name + nameLength / 2;
                                    if (at > 0 && at < data.Length) points.Add(at);
                                }
                                return;
                            }
                            entry = name + nameLength;
                        }
                    }
                    pos = body + length;
                }
            }
            catch { }
        }

        private void Track(Socket socket)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    Close(socket);
                    return;
                }
                _clients.Add(socket);
            }
        }

        private void Close(Socket socket)
        {
            if (socket == null) return;
            lock (_sync) { _clients.Remove(socket); }
            try { socket.Shutdown(SocketShutdown.Both); } catch { }
            try { socket.Dispose(); } catch { }
        }

        private sealed class Session
        {
            public Session(DpiRelayPlan plan) => Plan = plan;

            public DpiRelayPlan Plan { get; }

            public int Chunks { get; set; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts.Cancel(); } catch { }
            try { _listener.Stop(); } catch { }
            Socket[] clients;
            lock (_sync)
            {
                clients = _clients.ToArray();
                _clients.Clear();
            }
            foreach (var socket in clients)
            {
                try { socket.Shutdown(SocketShutdown.Both); } catch { }
                try { socket.Dispose(); } catch { }
            }
            try { _cts.Dispose(); } catch { }
        }

        private static IPAddress ResolveHost(string host, AdapterBinding binding)
        {
            if (string.IsNullOrWhiteSpace(host)) return null;
            if (IPAddress.TryParse(host.Trim().Trim('[', ']'), out var literal)) return literal;
            IPAddress[] addresses;
            try { addresses = Dns.GetHostAddresses(host.Trim()); }
            catch { return null; }
            return PickAddress(addresses, binding);
        }

        private static IPAddress PickAddress(IPAddress[] addresses, AdapterBinding binding)
        {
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

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                Socket client;
                try { client = await _listener.AcceptSocketAsync(ct).ConfigureAwait(false); }
                catch { return; }
                _ = Task.Run(() => HandleAsync(client, ct), ct);
            }
        }

        private async Task HandleAsync(Socket client, CancellationToken ct)
        {
            Socket upstream = null;
            try
            {
                client.NoDelay = true;
                Track(client);
                upstream = await ConnectAsync(ct).ConfigureAwait(false);
                Track(upstream);
                var session = new Session(_plan);
                await Task.WhenAny(
                    PumpAsync(client, upstream, session, ct),
                    PumpAsync(upstream, client, null, ct)).ConfigureAwait(false);
            }
            catch { }
            finally
            {
                Close(client);
                Close(upstream);
            }
        }
    }
}
