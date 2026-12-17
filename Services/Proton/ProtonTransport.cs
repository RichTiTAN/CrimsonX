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
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;

namespace CrimsonX.Services.Proton
{
    internal static class ProtonTransport
    {
        private static readonly TimeSpan DialTimeout = TimeSpan.FromSeconds(3);

        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

        public static HttpClient Create(
            AppConfig? config,
            string sourceOverride,
            bool preferProxy,
            out string label,
            out bool viaProxy,
            out int proxyPort)
        {
            var handler = new SocketsHttpHandler
            {
                ConnectTimeout = DialTimeout,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                AutomaticDecompression = DecompressionMethods.All,
            };

            proxyPort = 0;
            int? candidate = preferProxy ? EgressProxy.Port() : null;
            if (candidate is { } port && port > 0)
            {
                handler.Proxy = new WebProxy("http://127.0.0.1:" + port);
                handler.UseProxy = true;
                proxyPort = port;
                label = "proxy 127.0.0.1:" + port;
                viaProxy = true;
            }
            else
            {
                handler.UseProxy = false;
                string source = SourceFor(config, sourceOverride);
                if (source.Length > 0)
                {
                    handler.ConnectCallback = (context, token) => DialAsync(context.DnsEndPoint, source, token);
                    label = "adapter " + source;
                }
                else
                {
                    label = "default route";
                }
                viaProxy = false;
            }

            return new HttpClient(handler) { Timeout = RequestTimeout };
        }

        public static async Task<bool> WaitListeningAsync(int port, TimeSpan budget, CancellationToken ct)
        {
            if (port <= 0) return false;
            var started = DateTime.UtcNow;
            while (!ct.IsCancellationRequested && DateTime.UtcNow - started < budget)
            {
                if (Listening(port)) return true;
                try { await Task.Delay(150, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
            }
            return Listening(port);
        }

        public static string SourceFor(AppConfig? config, string sourceOverride)
        {
            string source = (sourceOverride ?? "").Trim();
            if (source.Length == 0) source = TunnelResolver.SourceOf(config);
            if (source.Length == 0) return "";
            return AdapterBindings.IsAddressAvailable(source) ? source : "";
        }

        private static bool Listening(int port)
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                using var timeout = new CancellationTokenSource(250);
                socket.ConnectAsync(IPAddress.Loopback, port, timeout.Token).AsTask().GetAwaiter().GetResult();
                return socket.Connected;
            }
            catch
            {
                return false;
            }
        }

        private static async ValueTask<Stream> DialAsync(
            DnsEndPoint endPoint,
            string sourceAddress,
            CancellationToken ct)
        {
            TunnelResolver.Result resolved = TunnelResolver.ResolveDetailed(endPoint.Host, sourceAddress, ct);
            var addresses = resolved.Addresses
                .Where(ip => IPAddress.TryParse(ip, out var address) && address.AddressFamily == AddressFamily.InterNetwork)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (addresses.Count == 0)
                throw new ProtonException("proton_api_unreachable", detail: "dns");

            IPAddress? local = IPAddress.TryParse(sourceAddress, out var parsed)
                               && parsed.AddressFamily == AddressFamily.InterNetwork
                ? parsed
                : null;

            Exception? last = null;
            foreach (bool bind in local != null ? new[] { true, false } : new[] { false })
            {
                foreach (string ip in addresses)
                {
                    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        if (bind && local != null) socket.Bind(new IPEndPoint(local, 0));
                        await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(ip), endPoint.Port), ct).ConfigureAwait(false);
                        return new NetworkStream(socket, true);
                    }
                    catch (OperationCanceledException)
                    {
                        socket.Dispose();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        socket.Dispose();
                    }
                }
            }

            string tried = string.Join(", ", addresses);
            SimpleLogger.Log(
                $"[Proton] {endPoint.Host} could not be reached via {resolved.Layer} ({tried})" +
                (local != null ? $" through {local}" : " over the default route") +
                (last != null ? $": {last.Message}" : "."));
            throw new ProtonException("proton_api_unreachable", detail: tried);
        }
    }
}
