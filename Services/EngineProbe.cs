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
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    internal static class EngineProbe
    {
        private const int ReadyBudgetMs = 4000;
        private const int ReadyPollMs = 50;
        private const int WarmupBudgetMs = 3000;
        private const int TimeoutMs = 6000;
        private const long SlowTargetMs = 1500;

        private static int _probeSweepDone;

        internal static async Task<ConfigTestResult> RunAsync(string link, string sbDir, string exePath, string engineName,
            Func<int, JObject> buildConfig, CancellationToken ct)
        {
            var res = new ConfigTestResult { Link = link };
            if (string.IsNullOrWhiteSpace(sbDir))
            {
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = "sing-box's folder is not set";
                return res;
            }
            CleanupStaleProbeDirs(sbDir);
            int port = GetFreePort();
            string tempDir = Path.Combine(sbDir, "probe_" + Guid.NewGuid().ToString("N"));
            string cfgPath = Path.Combine(tempDir, "config.json");
            Process proc = null;
            try
            {
                Directory.CreateDirectory(tempDir);
                await Task.Run(() => File.WriteAllText(cfgPath, buildConfig(port).ToString(Formatting.Indented)), ct).ConfigureAwait(false);
                proc = ProcessService.StartProcessDirect(exePath, $"run -D \"{tempDir}\" -c \"{cfgPath}\"", tempDir);
                if (proc == null)
                {
                    res.Kind = ConfigPingKind.Rejected;
                    res.Reason = $"the {engineName} probe could not be started";
                    return res;
                }
                if (!await WaitForInboundAsync(proc, port, ct).ConfigureAwait(false))
                {
                    bool exited = HasExited(proc);
                    res.TimedOut = !exited;
                    res.Kind = exited ? ConfigPingKind.Rejected : ConfigPingKind.TimedOut;
                    res.Reason = exited
                        ? $"{engineName} refused this config (its ERROR lines are in the log)"
                        : $"{engineName} opened no inbound in time";
                    return res;
                }
                res.Success = await PingAsync(port, res, ct).ConfigureAwait(false);
                if (!res.Success)
                {
                    res.Kind = res.TimedOut ? ConfigPingKind.TimedOut : ConfigPingKind.Rejected;
                    if (res.Reason.Length == 0)
                        res.Reason = res.TimedOut ? "nothing answered in time" : "the probe got no usable answer";
                }
            }
            catch (OperationCanceledException)
            {
                res.Success = false;
                res.TimedOut = true;
                res.Kind = ConfigPingKind.TimedOut;
                res.Reason = "the probe ran out of time";
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.Kind = ConfigPingKind.Rejected;
                res.Reason = ex.Message;
            }
            finally
            {
                if (proc != null)
                {
                    await Task.Run(() =>
                    {
                        try { proc.Kill(); } catch { }
                        try { proc.WaitForExit(1500); } catch { }
                        try { proc.Dispose(); } catch { }
                    }).ConfigureAwait(false);
                }
                DeleteDirectory(tempDir);
            }
            return res;
        }

        private static void DeleteDirectory(string dir)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    Directory.Delete(dir, true);
                    return;
                }
                catch
                {
                    Thread.Sleep(100);
                }
            }
        }

        private static async Task<bool> WaitForInboundAsync(Process proc, int port, CancellationToken ct)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < ReadyBudgetMs)
            {
                ct.ThrowIfCancellationRequested();
                if (HasExited(proc)) return false;
                if (await IsTcpPortOpenAsync(port).ConfigureAwait(false)) return true;
                await Task.Delay(ReadyPollMs, ct).ConfigureAwait(false);
            }
            return false;
        }

        private static async Task<bool> PingAsync(int port, ConfigTestResult res, CancellationToken ct)
        {
            var targets = ConfigTester.TestTargets;
            if (targets.Length == 0) return false;
            ct.ThrowIfCancellationRequested();
            string target = targets[0];
            using var client = new HttpClient(ConfigTester.ProxyHandler(port));
            client.Timeout = TimeSpan.FromMilliseconds(TimeoutMs);
            await WarmUpAsync(client, target, ct).ConfigureAwait(false);
            var sw = Stopwatch.StartNew();
            using var req = new HttpRequestMessage(HttpMethod.Get, target);
            req.Headers.ConnectionClose = true;
            HttpResponseMessage resp;
            try
            {
                resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException
                                    || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                res.TimedOut = true;
                return false;
            }
            using (resp)
            {
                if (!resp.IsSuccessStatusCode
                    && resp.StatusCode != HttpStatusCode.NoContent
                    && resp.StatusCode != HttpStatusCode.Found)
                {
                    return false;
                }
            }
            sw.Stop();
            res.Ping = sw.ElapsedMilliseconds;
            res.Kind = res.Ping > SlowTargetMs ? ConfigPingKind.Slow : ConfigPingKind.Ok;
            return true;
        }

        private static async Task WarmUpAsync(HttpClient client, string target, CancellationToken ct)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(WarmupBudgetMs);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, target);
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0");
                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
            }
            catch { }
        }

        private static bool HasExited(Process proc)
        {
            try { return proc.HasExited; } catch { return true; }
        }

        private static async Task<bool> IsTcpPortOpenAsync(int port)
        {
            try
            {
                using var client = new TcpClient();
                using var timeout = new CancellationTokenSource(200);
                await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
                return true;
            }
            catch { return false; }
        }

        private static int GetFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }

        private static void CleanupStaleProbeDirs(string sbDir)
        {
            if (Interlocked.Exchange(ref _probeSweepDone, 1) != 0) return;
            try
            {
                if (!Directory.Exists(sbDir)) return;
                var cutoff = DateTime.UtcNow.AddMinutes(-30);
                foreach (var dir in Directory.GetDirectories(sbDir, "probe_*"))
                {
                    try { if (Directory.GetLastWriteTimeUtc(dir) < cutoff) Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }
        }
    }
}
