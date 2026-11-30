/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CrimsonX.Services
{
    public sealed class SubscriptionFetchResult
    {
        public bool Ok { get; set; }
        public string Error { get; set; } = "";
        public string Name { get; set; } = "";
        public List<string> Configs { get; set; } = new();
    }

    public static class SubscriptionFeed
    {
        private const int MaxBodyBytes = 8 * 1024 * 1024;

        private static HttpClient CreateClient(int? proxyPort)
        {
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };
            if (proxyPort is { } port)
            {
                handler.Proxy = new WebProxy($"http://127.0.0.1:{port}");
                handler.UseProxy = true;
            }
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        }

        public static async Task<SubscriptionFetchResult> FetchAsync(string url, CancellationToken ct)
        {
            if (!AppSubscriptionStore.IsHttpUrl(url))
                return new SubscriptionFetchResult { Error = "invalid subscription link" };
            if (EgressProxy.Port() is { } proxyPort)
            {
                (SubscriptionFetchResult proxied, bool transport) =
                    await FetchOnceAsync(url, proxyPort, ct).ConfigureAwait(false);
                if (proxied.Ok || !transport) return proxied;
                SimpleLogger.Log($"[Subs] {HostOf(url)} through 127.0.0.1:{proxyPort} failed ({proxied.Error}); trying direct");
            }
            return (await FetchOnceAsync(url, null, ct).ConfigureAwait(false)).Result;
        }

        private static async Task<(SubscriptionFetchResult Result, bool Transport)> FetchOnceAsync(
            string url, int? proxyPort, CancellationToken ct)
        {
            try
            {
                using var client = CreateClient(proxyPort);
                using var request = new HttpRequestMessage(HttpMethod.Get, url.Trim());
                request.Headers.UserAgent.ParseAdd("CrimsonX-App/1.0");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return (new SubscriptionFetchResult { Error = "HTTP " + (int)response.StatusCode }, false);
                string body = await ReadBodyAsync(response, ct).ConfigureAwait(false);
                if (body == null)
                    return (new SubscriptionFetchResult { Error = "the subscription is larger than 8 MB" }, false);
                string name = ReadProfileTitle(response);
                if (name.Length == 0) name = HostOf(url);
                var configs = ParseContent(body);
                if (configs.Count == 0)
                    return (new SubscriptionFetchResult { Name = name, Error = "the subscription returned no configs" }, false);
                return (new SubscriptionFetchResult { Ok = true, Name = name, Configs = configs }, false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (new SubscriptionFetchResult { Error = "the subscription timed out" }, true);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return (new SubscriptionFetchResult { Error = ex.Message }, true);
            }
        }

        private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
        {
            using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxBodyBytes) return null;
                buffer.Write(chunk, 0, read);
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        internal static string HostOf(string url)
        {
            if (Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var uri) && uri.Host.Length > 0)
                return uri.Host;
            return "";
        }

        internal static string ReadProfileTitle(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("profile-title", out var values)) return "";
            foreach (string value in values)
            {
                string title = DecodeProfileTitle(value);
                if (title.Length > 0) return title;
            }
            return "";
        }

        internal static string DecodeProfileTitle(string raw)
        {
            string value = (raw ?? "").Trim();
            if (value.Length == 0) return "";
            if (value.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
                value = value.Substring(7).Trim();
            if (TryDecodeBase64(value, out string decoded) && LooksPrintable(decoded))
                value = decoded.Trim();
            return value.Length > 60 ? value.Substring(0, 60).Trim() : value;
        }

        internal static string DecodeFeed(string content)
        {
            string text = (content ?? "").Trim();
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1).Trim();
            if (text.Length == 0) return "";
            if (text.Contains("://") || text.StartsWith("{") || text.StartsWith("<")) return text;
            string compact = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (TryDecodeBase64(compact, out string decoded)
                && (decoded.Contains("://") || decoded.TrimStart().StartsWith("{")))
            {
                return decoded;
            }
            return text;
        }

        internal static List<string> ParseContent(string content)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(content)) return list;
            string text = DecodeFeed(content).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (text.Contains("<html", StringComparison.OrdinalIgnoreCase)
                || text.Contains("<!doctype", StringComparison.OrdinalIgnoreCase))
            {
                return list;
            }
            if (text.TrimStart().StartsWith("{"))
            {
                if (AppCustomConfigStore.IsUsableConfig(text, out _)) list.Add(text.Trim());
                return list;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || !LooksLikeConfig(line)) continue;
                if (!AppCustomConfigStore.IsUsableConfig(line, out _)) continue;
                string key = XrayLinkParser.ConfigIdentity(line);
                if (key.Length == 0) key = line;
                if (!seen.Add(key)) continue;
                list.Add(line);
                if (list.Count >= AppSubscriptionStore.MaxConfigsPerSubscription) break;
            }
            return list;
        }

        private static bool LooksLikeConfig(string line)
        {
            if (line.StartsWith("{")) return true;
            string[] schemes =
            {
                "vless://", "vmess://", "trojan://", "ss://", "anytls://", "hysteria2://", "hy2://",
                "tuic://", "socks://", "socks4://", "socks5://", "socks5h://", "http://", "https://",
                "wireguard://", "masque://"
            };
            foreach (string scheme in schemes)
            {
                if (line.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        internal static bool TryDecodeBase64(string text, out string decoded)
        {
            decoded = "";
            string body = (text ?? "").Trim();
            if (body.Length == 0) return false;
            body = body.Replace('-', '+').Replace('_', '/');
            switch (body.Length % 4)
            {
                case 1:
                    return false;
                case 2:
                    body += "==";
                    break;
                case 3:
                    body += "=";
                    break;
            }
            try
            {
                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(body));
                return decoded.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool LooksPrintable(string value)
            => value.Length > 0
            && !value.Contains('\uFFFD')
            && value.Any(char.IsLetterOrDigit)
            && value.All(c => !char.IsControl(c) || c == '\t');
    }
}
