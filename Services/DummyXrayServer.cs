/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    internal static class DummyXrayServer
    {
        private static readonly object Sync = new object();
        private static Process? _process;
        private static string _configPath = "";
        public static string AppliedAdapterIp { get; private set; } = "";

        public static async Task<string?> StartAsync(AppConfig cfg, CancellationToken ct)
        {
            if (cfg == null) return null;
            Stop();
            AppliedAdapterIp = "";
            int port = FreePort();
            if (port <= 0) return null;
            string id = Guid.NewGuid().ToString();
            string configPath = Path.Combine(cfg.XrayDir, "dummy_server.json");
            var serverOutbound = new JObject
            {
                ["protocol"] = "freedom",
                ["settings"] = new JObject()
            };
            string selectedIp = (cfg.SelectedAdapterIp ?? "").Trim();
            bool adapterUsable = cfg.EnableAdapterBinding
                && selectedIp.Length > 0
                && AdapterBindings.IsAddressAvailable(selectedIp);
            var binding = adapterUsable
                ? AdapterBindings.Resolve(cfg.SelectedAdapterName, selectedIp)
                : AdapterBinding.Empty;
            if (cfg.EnableAdapterBinding && selectedIp.Length > 0 && !adapterUsable)
                CrimsonX.Services.SimpleLogger.Log("[Dummy] The selected adapter is unavailable; using the default route.");
            if (binding.HasAny)
            {
                serverOutbound["sendThrough"] = binding.Primary;
                AppliedAdapterIp = binding.Primary;
            }
            var serverConfig = new JObject
            {
                ["log"] = new JObject { ["loglevel"] = "warning" },
                ["inbounds"] = new JArray
                {
                    new JObject
                    {
                        ["listen"] = "127.0.0.1",
                        ["port"] = port,
                        ["protocol"] = "vless",
                        ["settings"] = new JObject
                        {
                            ["clients"] = new JArray
                            {
                                new JObject { ["id"] = id, ["email"] = "dummy" }
                            },
                            ["decryption"] = "none"
                        },
                        ["streamSettings"] = new JObject { ["network"] = "tcp" }
                    }
                },
                ["outbounds"] = new JArray { serverOutbound }
            };
            try
            {
                File.WriteAllText(configPath, serverConfig.ToString(Formatting.Indented));
                string exe = Path.Combine(cfg.XrayDir, OperatingSystem.IsWindows() ? "xray.exe" : "xray");
                var process = ProcessService.StartProcessDirect(exe, "run -c dummy_server.json", cfg.XrayDir);
                if (process == null)
                {
                    TryDelete(configPath);
                    return null;
                }
                lock (Sync)
                {
                    _process = process;
                    _configPath = configPath;
                }
                if (!await WaitForPortAsync(process, port, ct).ConfigureAwait(false))
                {
                    Stop();
                    return null;
                }
                var client = new JObject
                {
                    ["outbounds"] = new JArray
                    {
                        new JObject
                        {
                            ["protocol"] = "vless",
                            ["settings"] = new JObject
                            {
                                ["vnext"] = new JArray
                                {
                                    new JObject
                                    {
                                        ["address"] = "127.0.0.1",
                                        ["port"] = port,
                                        ["users"] = new JArray
                                        {
                                            new JObject { ["id"] = id, ["encryption"] = "none" }
                                        }
                                    }
                                }
                            },
                            ["streamSettings"] = new JObject { ["network"] = "tcp" }
                        }
                    }
                };
                return client.ToString(Formatting.None);
            }
            catch
            {
                Stop();
                return null;
            }
        }

        public static void Stop()
        {
            Process? process;
            string configPath;
            lock (Sync)
            {
                process = _process;
                configPath = _configPath;
                _process = null;
                _configPath = "";
            }
            if (process != null)
            {
                try { ProcessService.KillVpnProcess(process.Id); } catch { }
                try { process.Dispose(); } catch { }
            }
            if (configPath.Length > 0) TryDelete(configPath);
        }

        private static async Task<bool> WaitForPortAsync(Process process, int port, CancellationToken ct)
        {
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                try { if (process.HasExited) return false; } catch { return false; }
                try
                {
                    using var client = new TcpClient();
                    var connect = client.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (connect.AsyncWaitHandle.WaitOne(200))
                    {
                        client.EndConnect(connect);
                        return true;
                    }
                }
                catch { }
                try { await Task.Delay(100, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
            }
            return false;
        }

        private static int FreePort()
        {
            TcpListener? listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            catch { return 0; }
            finally { try { listener?.Stop(); } catch { } }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}

