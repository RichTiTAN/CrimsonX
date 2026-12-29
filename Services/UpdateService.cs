/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services
{
    public sealed class ChangelogEntry
    {
        public string Tag { get; init; } = "";

        public string Title { get; init; } = "";

        public string PublishedAt { get; init; } = "";

        public string Body { get; init; } = "";

        public string Url { get; init; } = "";
    }

    public static class UpdateService
    {
        public const string AppVersion = "3.4.2";
        public const string ReleasePageUrl = "https://github.com/RichTiTAN/CrimsonX/releases";
        private const string ChangelogUrl = "https://api.github.com/repos/RichTiTAN/CrimsonX/releases?per_page=3";
        private const int ChangelogMaxEntries = 3;
        private const int ChangelogMaxBody = 4000;
        private const string UpdateKeyModulus = "v3ReWBNksmkaedBGxQoJY8Us3sBFYWG4+XM/y2CRpLBh04xio25G/Z1zMUBODWfA2p2trxmY5vU4fooEwKrFazKSyj5OEviA89sRVdImzYw67up15yjHSJYQKui5/VIH5EZfNMVfKGKp2ZelCv4cACuI9QfX9fbpZmEwscmVaUg19neYzXgzxVjP0AYgcP+572bViZWFwcQJvjqI/p74PRKY+fHDNSNdXTQGktMuk6jeKoznIcNTh56Q+P705IXKB0CJlDz07emxsb4U2TWJwLHc0BnjBIohlbHgxeS3OaAN52xKNr5tg7yktcBqAImTO6o6dZVFQ/wDG14uSdIH5gkeuf1AOeRYvYNfQ557tMAXvxzIbqAfSEUad6VubhwSIAH3RUHP7jhkKSUZJchdMtndTGJUpS/ranwjAw3GDEvdAjr95B9RYO5V22ZBd44r4E5vhH6CSnZUjZ9sJCUd0+/Xcpyi8sF5aRPG5wdTS0yFnlpEN43zUZu7dTmCDylh";
        private const string UpdateKeyExponent = "AQAB";
        
        private static HttpClient BuildClient(TimeSpan timeout, bool throughApp, string sourceAddress = "")
        {
            var handler = new System.Net.Http.SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8) };
            if (throughApp)
            {
                handler.Proxy = new System.Net.WebProxy("http://127.0.0.1:" + ExitNodeChain.XrayProxyPort);
                handler.UseProxy = true;
            }
            else
            {
                handler.UseProxy = false;
                if (IPAddress.TryParse((sourceAddress ?? "").Trim(), out var source))
                {
                    handler.ConnectCallback = async (context, token) =>
                    {
                        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            socket.Bind(new IPEndPoint(source, 0));
                            await socket.ConnectAsync(context.DnsEndPoint, token).ConfigureAwait(false);
                            return new NetworkStream(socket, true);
                        }
                        catch
                        {
                            socket.Dispose();
                            throw;
                        }
                    };
                }
            }
            return new HttpClient(handler) { Timeout = timeout };
        }

        public static async Task<bool> UseAppProxyAsync(bool engineRunning, string? mode)
        {
            if (!engineRunning) return false;
            if (string.Equals(mode, "Clear Proxy", StringComparison.OrdinalIgnoreCase)) return false;
            return await AppProxyListeningAsync().ConfigureAwait(false);
        }

        private static async Task<bool> AppProxyListeningAsync()
        {
            try
            {
                using var socket = new System.Net.Sockets.TcpClient();
                using var timeout = new CancellationTokenSource(300);
                await socket.ConnectAsync(System.Net.IPAddress.Loopback, ExitNodeChain.XrayProxyPort, timeout.Token).ConfigureAwait(false);
                return socket.Connected;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsNewerVersion(string? remoteVersion)
        {
            return Version.TryParse(remoteVersion, out var remote)
                && Version.TryParse(AppVersion, out var local)
                && remote > local;
        }

        private static string SelectedSourceAddress()
        {
            var config = MainWindow.Instance?.Config;
            if (config == null) return "";
            var binding = AdapterBindings.ResolveSelected(config);
            string source = AdapterBindings.SourceFor(binding, EndpointFamily.Ipv4);
            return source.Length > 0 && AdapterBindings.IsAddressAvailable(source) ? source : "";
        }

        private static async Task<(string? remoteVer, string? remoteMin)> ReadVersionAsync(HttpClient client, string url, CancellationToken token)
        {
            var response = await client.GetAsync(url, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var raw = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            var json = JObject.Parse(raw);
            var remoteVer = json["version"]?.ToString() ?? "0.0.0";
            var remoteMin = json["minAutoUpdateVersion"]?.ToString() ?? "0.0.0";
            if (IsNewerVersion(remoteVer))
            {
                return (remoteVer, remoteMin);
            }
            return (null, null);
        }

        private static bool IsTransportFailure(Exception ex)
            => ex is HttpRequestException || ex is OperationCanceledException || ex is SocketException;

        private static HttpClient BuildDnsFailoverClient(TimeSpan timeout, IReadOnlyList<string> addresses, string sourceAddress)
        {
            var handler = new System.Net.Http.SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8), UseProxy = false };
            IPAddress.TryParse((sourceAddress ?? "").Trim(), out var source);
            handler.ConnectCallback = async (context, token) =>
            {
                Exception? last = null;
                foreach (string answer in addresses)
                {
                    if (!IPAddress.TryParse(answer, out var address)) continue;
                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        if (source != null) socket.Bind(new IPEndPoint(source, 0));
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), token).ConfigureAwait(false);
                        return new NetworkStream(socket, true);
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        socket.Dispose();
                    }
                }
                throw last ?? new HttpRequestException("The update host could not be reached through the resolved addresses.");
            };
            return new HttpClient(handler) { Timeout = timeout };
        }

        public static Task<(string? remoteVer, string? remoteMin)> CheckForUpdatesAsync(
            CancellationToken token = default, bool engineRunning = false, string? mode = null)
            => FetchWithDnsFallbackAsync(
                $"https://raw.githubusercontent.com/RichTiTAN/CrimsonX/main/version.json?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}",
                "Update", ReadVersionAsync, token, engineRunning, mode);

        private static async Task<T> FetchWithDnsFallbackAsync<T>(
            string url, string logTag, Func<HttpClient, string, CancellationToken, Task<T>> read,
            CancellationToken token, bool engineRunning, string? mode)
        {
            bool throughApp = await UseAppProxyAsync(engineRunning, mode).ConfigureAwait(false);
            string sourceAddress = throughApp ? "" : SelectedSourceAddress();
            using var client = BuildClient(TimeSpan.FromSeconds(15), throughApp, sourceAddress);
            try
            {
                return await read(client, url, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!throughApp && !token.IsCancellationRequested && IsTransportFailure(ex))
            {
                string host = new Uri(url).Host;
                SimpleLogger.Log($"[{logTag}] the request did not answer ({ex.Message}); retrying through DNS and DoH.");
                IReadOnlyList<string> addresses = Array.Empty<string>();
                try
                {
                    var resolved = await Task.Run(() => TunnelResolver.ResolveDetailed(host, sourceAddress), token)
                        .WaitAsync(TimeSpan.FromSeconds(12), token).ConfigureAwait(false);
                    addresses = resolved.Addresses;
                    if (addresses.Count > 0)
                        SimpleLogger.Log($"[{logTag}] {host} -> {string.Join(", ", addresses)} via {resolved.Layer}");
                }
                catch (Exception resolveError) when (!token.IsCancellationRequested)
                {
                    SimpleLogger.Log($"[{logTag}] the DNS/DoH fallback could not resolve {host}: {resolveError.Message}");
                }
                if (addresses.Count == 0) throw;
                using var fallback = BuildDnsFailoverClient(TimeSpan.FromSeconds(15), addresses, sourceAddress);
                return await read(fallback, url, token).ConfigureAwait(false);
            }
        }

        private static async Task<IReadOnlyList<ChangelogEntry>> ReadChangelogAsync(HttpClient client, string url, CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("CrimsonX/" + AppVersion);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            string raw = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            JArray releases;
            try { releases = JArray.Parse(raw); }
            catch { throw new InvalidOperationException("GitHub did not return a release list."); }
            var entries = new List<ChangelogEntry>(Math.Min(ChangelogMaxEntries, releases.Count));
            foreach (JToken item in releases)
            {
                if (entries.Count >= ChangelogMaxEntries) break;
                if (item is not JObject release || release["draft"]?.Value<bool>() == true) continue;
                string tag = (release["tag_name"]?.ToString() ?? "").Trim();
                string title = (release["name"]?.ToString() ?? "").Trim();
                if (title.Length == 0) title = tag;
                if (title.Length == 0) continue;
                string body = (release["body"]?.ToString() ?? "").Trim();
                if (body.Length > ChangelogMaxBody)
                    body = body.Substring(0, ChangelogMaxBody).TrimEnd() + "…";
                string date = "";
                if (DateTimeOffset.TryParse(release["published_at"]?.ToString() ?? "", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var published))
                    date = published.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string html = (release["html_url"]?.ToString() ?? "").Trim();
                if (html.Length == 0 || !Uri.TryCreate(html, UriKind.Absolute, out _)) html = ReleasePageUrl;
                entries.Add(new ChangelogEntry
                {
                    Tag = tag, Title = title, PublishedAt = date, Body = body, Url = html
                });
            }
            return entries;
        }

        public static Task<IReadOnlyList<ChangelogEntry>> GetChangelogAsync(
            CancellationToken token = default, bool engineRunning = false, string? mode = null)
            => FetchWithDnsFallbackAsync(ChangelogUrl, "Changelog", ReadChangelogAsync, token, engineRunning, mode);

        public static async Task DownloadAndInstallUpdateAsync(string remoteVersion, string baseDir, Action<string> progressCallback, CancellationToken token, Action<int>? percentCallback = null, bool engineRunning = false, string? mode = null)
        {
            bool throughApp = await UseAppProxyAsync(engineRunning, mode).ConfigureAwait(false);
            string sourceAddress = throughApp ? "" : SelectedSourceAddress();
            using var headClient = BuildClient(TimeSpan.FromSeconds(15), throughApp, sourceAddress);
            using var fileClient = BuildClient(Timeout.InfiniteTimeSpan, throughApp, sourceAddress);
            var zipUrl = "https://github.com/RichTiTAN/CrimsonX/releases/latest/download/" + UpdateAssetName();
            string version = VersionToken(remoteVersion);
            var zipPath = Path.Combine(baseDir, $"update_temp_{version}.zip");
            var extPath = Path.Combine(baseDir, $"update_extracted_{version}");
            PurgeOtherVersions(baseDir, version);
            try
            {
                long existingLen = 0;
                if (File.Exists(zipPath))
                    existingLen = new FileInfo(zipPath).Length;
                using var headReq = new HttpRequestMessage(HttpMethod.Head, zipUrl);
                using var headRes = await headClient.SendAsync(headReq, token).ConfigureAwait(false);
                headRes.EnsureSuccessStatusCode();
                var total = headRes.Content.Headers.ContentLength ?? -1L;
                if (total > 0 && existingLen == total)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        progressCallback($"UPDATE ALREADY DOWNLOADED... EXTRACTING");
                        percentCallback?.Invoke(100);
                    });
                }
                else
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, zipUrl);
                    if (existingLen > 0 && existingLen < total)
                    {
                        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existingLen, null);
                        Dispatcher.UIThread.Post(() => progressCallback($"RESUMING DOWNLOAD..."));
                    }
                    else
                    {
                        existingLen = 0;
                        if (File.Exists(zipPath)) File.Delete(zipPath);
                        Dispatcher.UIThread.Post(() =>
                        {
                            progressCallback($"DOWNLOADING UPDATE... 0% (CLICK TO CANCEL)");
                            percentCallback?.Invoke(0);
                        });
                    }
                    using var dlResponse = await fileClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                    dlResponse.EnsureSuccessStatusCode();
                    var streamTotal = total;
                    using var fs = new FileStream(zipPath, existingLen > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                    if (existingLen > 0 && dlResponse.StatusCode == System.Net.HttpStatusCode.OK)
                    {
                        existingLen = 0;
                        fs.SetLength(0);
                    }
                    using var stream = await dlResponse.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    var buffer = new byte[81920];
                    long downloaded = existingLen;
                    int read;
                    int lastPct = -1;
                    while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                        downloaded += read;
                        if (streamTotal > 0)
                        {
                            int pct = (int)(downloaded * 100 / streamTotal);
                            if (pct != lastPct)
                            {
                                lastPct = pct;
                                Dispatcher.UIThread.Post(() =>
                                {
                                    progressCallback($"DOWNLOADING UPDATE... {pct}% (CLICK TO CANCEL)");
                                    percentCallback?.Invoke(pct);
                                });
                            }
                        }
                    }
                }
                await VerifyDownloadAsync(fileClient, zipUrl, zipPath, token).ConfigureAwait(false);
                if (Directory.Exists(extPath)) Directory.Delete(extPath, true);
                Dispatcher.UIThread.Post(() =>
                {
                    progressCallback("EXTRACTING UPDATE...");
                    percentCallback?.Invoke(100);
                });
                try
                {
                    await Task.Run(() => {
                        token.ThrowIfCancellationRequested();
                        System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, extPath, true);
                    }, token).ConfigureAwait(false);
                }
                catch (System.IO.InvalidDataException)
                {
                    throw new Exception("The downloaded update file is corrupt. It will be re-downloaded next time.");
                }
                var exeFile = Directory.GetFiles(extPath, "CrimsonX.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (exeFile == null) throw new Exception("CrimsonX.exe not found in the downloaded ZIP!");
                var sourceDir = Path.GetDirectoryName(exeFile)!;
                var currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                static void ValidateBatPath(string path, string label)
                {
                    if (path.IndexOfAny(new[] { '%', '&', '|', '<', '>', '(', ')', '^', '!' }) >= 0)
                        throw new Exception($"{label} contains characters not supported by the update script: {path}");
                }
                ValidateBatPath(sourceDir, "Update source directory");
                ValidateBatPath(baseDir, "Application directory");
                ValidateBatPath(extPath, "Update extraction directory");
                ValidateBatPath(zipPath, "Update archive path");
                ValidateBatPath(currentExe, "Application executable");
                var logPath = Path.Combine(baseDir, "updater.log");
                var batContent = "@echo off\n" +
"setlocal enabledelayedexpansion\n" +
"echo [%DATE% %TIME%] update hand-off started>>\"" + logPath + "\"\n" +
"set /a waits=0\n" +
":waitloop\n" +
"tasklist | find /i \"CrimsonX.exe\" > nul\n" +
"if not errorlevel 1 (\n" +
"    timeout /t 1 > nul\n" +
"    set /a waits+=1\n" +
"    if !waits! lss 120 goto waitloop\n" +
"    echo [%DATE% %TIME%] the app never exited>>\"" + logPath + "\"\n" +
")\n" +
"set /a tries=0\n" +
":copyloop\n" +
"xcopy /Y /E /H /C /I \"" + sourceDir + "\\*\" \"" + baseDir + "\" >>\"" + logPath + "\" 2>&1\n" +
"if errorlevel 1 (\n" +
"    set /a tries+=1\n" +
"    echo [%DATE% %TIME%] copy attempt !tries! failed>>\"" + logPath + "\"\n" +
"    if !tries! lss 20 (\n" +
"        timeout /t 1 > nul\n" +
"        goto copyloop\n" +
"    )\n" +
"    echo [%DATE% %TIME%] gave up after !tries! attempts>>\"" + logPath + "\"\n" +
") else (\n" +
"    echo [%DATE% %TIME%] copy complete>>\"" + logPath + "\"\n" +
"    rmdir /S /Q \"" + extPath + "\"\n" +
"    del /Q \"" + zipPath + "\"\n" +
")\n" +
"start \"\" \"" + currentExe + "\"\n" +
"del \"%~f0\"\n";
                var batPath = Path.Combine(baseDir, "updater.bat");
                File.WriteAllText(batPath, batContent);
                using (Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{batPath}\"") { WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true }))
                {
                }
            }
            catch (Exception ex)
            {
                bool isCorrupt = ex.Message.Contains("corrupt") || ex is System.IO.InvalidDataException;
                if (isCorrupt)
                {
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                }
                try { if (Directory.Exists(extPath)) Directory.Delete(extPath, true); } catch { }
                throw;
            }
        }

        private static string UpdateAssetName() =>
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "CrimsonX-arm64.zip" : "CrimsonX.zip";

        private static async Task VerifyDownloadAsync(HttpClient client, string zipUrl, string zipPath, CancellationToken token)
        {
            byte[] hash = await Task.Run(() =>
            {
                using var stream = File.OpenRead(zipPath);
                return SHA256.HashData(stream);
            }, token).ConfigureAwait(false);

            string? checksumText = await TryFetchSmallTextAsync(client, zipUrl + ".sha256", token).ConfigureAwait(false);
            if (checksumText != null)
            {
                string expected = (checksumText.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToLowerInvariant();
                string actual = Convert.ToHexString(hash).ToLowerInvariant();
                if (expected.Length != 64 || !string.Equals(expected, actual, StringComparison.Ordinal))
                    throw new InvalidDataException("The downloaded update is corrupt (checksum mismatch). It will be re-downloaded next time.");
            }

            string? signatureText = await TryFetchSmallTextAsync(client, zipUrl + ".sig", token).ConfigureAwait(false);
            if (signatureText != null)
            {
                byte[] signature;
                try { signature = Convert.FromBase64String(signatureText.Trim()); }
                catch (FormatException) { throw new InvalidDataException("The downloaded update is corrupt (signature unreadable). It will be re-downloaded next time."); }
                if (!VerifyUpdateSignature(hash, signature))
                    throw new InvalidDataException("The downloaded update is corrupt (signature mismatch). It will be re-downloaded next time.");
            }
        }

        private static async Task<string?> TryFetchSmallTextAsync(HttpClient client, string url, CancellationToken token)
        {
            try
            {
                using var res = await client.GetAsync(url, token).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) return null;
                return await res.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }

        private static bool VerifyUpdateSignature(byte[] hash, byte[] signature)
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = Convert.FromBase64String(UpdateKeyModulus),
                    Exponent = Convert.FromBase64String(UpdateKeyExponent)
                });
                return rsa.VerifyHash(hash, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return false;
            }
        }

        private static string VersionToken(string? remoteVersion)
        {
            string raw = (remoteVersion ?? "").Trim();
            var token = new System.Text.StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (token.Length >= 24) break;
                token.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_' ? c : '_');
            }
            return token.Length == 0 ? "unknown" : token.ToString();
        }

        private static void PurgeOtherVersions(string baseDir, string current)
        {
            try
            {
                foreach (string file in Directory.GetFiles(baseDir, "update_temp*.zip"))
                {
                    if (string.Equals(Path.GetFileName(file), "update_temp_" + current + ".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(file); } catch { }
                }
                foreach (string dir in Directory.GetDirectories(baseDir, "update_extracted*"))
                {
                    if (string.Equals(Path.GetFileName(dir), "update_extracted_" + current, StringComparison.OrdinalIgnoreCase)) continue;
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            catch { }
        }
    }
}
