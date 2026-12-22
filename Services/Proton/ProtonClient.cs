using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services.Proton
{
    public sealed class ProtonException : Exception
    {
        public ProtonException(string message, int status = 0, int code = 0, bool humanVerification = false, JObject? details = null, string detail = "")
            : base(message)
        {
            Status = status;
            Code = code;
            HumanVerification = humanVerification;
            Details = details;
            Detail = detail ?? "";
        }

        public int Status { get; }
        public int Code { get; }
        public bool HumanVerification { get; }
        public JObject? Details { get; }

        public string Detail { get; }

        public bool SessionInvalid => (Status == 401 && Code != 8002) || Code == 10013;
    }

    public sealed class ProtonExit
    {
        public ProtonExit(string config, ProtonNode node, ProtonKeyMaterial keys)
        {
            Config = config;
            Node = node;
            Keys = keys;
        }

        public string Config { get; }
        public ProtonNode Node { get; }
        public ProtonKeyMaterial Keys { get; }
    }

    public sealed class ProtonClient
    {
        private const string Host = "vpn-api.proton.me";
        private const string Base = "https://" + Host;
        private const string AppVersion = ProtonDeviceFrame.AppVersion;
        private const string DeviceName = "CrimsonX";

        private HttpClient _http;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly Models.AppConfig? _config;
        private readonly string _sourceOverride;
        private readonly bool _useCache;
        private ProtonKeyMaterial? _keys;
        private bool _viaProxy;
        private bool _switchedEgress;
        private bool _proxyWaited;
        private bool _proxyPreflight;
        private int _proxyPort;
        private int _transportPort;
        private int _proxyFailurePort;
        private string _uid = "";
        private string _accessToken = "";
        private DateTime? _accessTokenExpiresUtc;
        private string _refreshToken = "";
        private List<string> _codes = new();
        private bool _sessionReady;

        public static Func<ProtonHumanVerification, CancellationToken, Task<Dictionary<string, string>?>>? VerificationHandler { get; set; }

        public static Action<ProtonVerificationResult>? VerificationOutcomeHandler { get; set; }

        public string Egress { get; private set; } = "";

        public ProtonClient(Models.AppConfig? config) : this(config, "", useCache: true) { }

        public ProtonClient(Models.AppConfig? config, bool useCache) : this(config, "", useCache) { }

        public ProtonClient(string sourceAddress) : this(null, (sourceAddress ?? "").Trim(), useCache: true) { }

        private ProtonClient(Models.AppConfig? config, string sourceOverride, bool useCache)
        {
            _config = config;
            _sourceOverride = sourceOverride;
            _useCache = useCache;
            _http = Build(throughProxy: true);
        }

        private static readonly TimeSpan ProxyWait = TimeSpan.FromSeconds(6);

        private HttpClient Build(bool throughProxy)
        {
            var client = ProtonTransport.Create(
                _config, _sourceOverride, throughProxy, out string label, out bool viaProxy, out int proxyPort);
            _viaProxy = viaProxy;
            _proxyPort = proxyPort;
            _proxyPreflight = false;
            _transportPort = viaProxy ? proxyPort : 0;
            Egress = label;
            SimpleLogger.Log($"[Proton] transport for {Host}: {label}.");
            return client;
        }

        private bool SwitchEgress()
        {
            if (_switchedEgress || !_viaProxy) return false;
            _switchedEgress = true;
            _proxyFailurePort = _proxyPort;
            _http.Dispose();
            _http = Build(throughProxy: false);
            SimpleLogger.Log($"[Proton] the proxy could not carry {Host}; retrying the same request without it.");
            return true;
        }

        private void EnsureTransportForEgress()
        {
            int? active = EgressProxy.Port();
            int port = active.HasValue && active.Value > 0 ? active.Value : 0;
            if (_switchedEgress)
            {
                if (port == _proxyFailurePort) return;
                _switchedEgress = false;
                _proxyFailurePort = 0;
            }
            if (port == _transportPort) return;
            _http.Dispose();
            _http = Build(port > 0);
            _proxyWaited = false;
            _switchedEgress = false;
            _proxyFailurePort = 0;
        }

        public IReadOnlyList<string> CountryCodes
        {
            get
            {
                if (_codes.Count == 0) _codes = ProtonExitCache.LoadCodes(_config);
                return _codes;
            }
        }

        public async Task<ProtonExit> EnsureExitAsync(string country, CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await EnsureSessionAsync(ct).ConfigureAwait(false);
                string wanted = (country ?? "").Trim().ToUpperInvariant();
                var nodes = ProtonExitCache.LoadNodes(_config);
                var node = ProtonDirectory.Select(nodes, wanted)
                    ?? throw new ProtonException("no_free_server_in_country", 0, 0, false, null, wanted);
                _codes = ProtonDirectory.Countries(nodes);
                _keys ??= ProtonKeyMaterial.Generate();
                SimpleLogger.Log($"[Proton] exit {node.Country} {node.City} {node.Endpoint}:{node.Port} load={node.Load}% for {wanted}");
                return new ProtonExit(ProtonWireGuard.Build(_keys, node), node, _keys);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> EnsureGuestAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await EnsureSessionAsync(ct).ConfigureAwait(false);
                if (_keys != null) SimpleLogger.Log("[Proton] the guest session is ready.");
                return _keys != null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the guest could not be registered: {ex.Message}");
                return false;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<List<string>> RefreshDirectoryAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await EnsureSessionAsync(ct).ConfigureAwait(false);
                await FetchDirectoryAsync(ct).ConfigureAwait(false);
                return new List<string>(_codes);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<List<string>> GetCountryCodesAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await EnsureSessionAsync(ct).ConfigureAwait(false);
                if (_codes.Count == 0) _codes = ProtonExitCache.LoadCodes(_config);
                return new List<string>(_codes);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task EnsureSessionAsync(CancellationToken ct)
        {
            if (_sessionReady) return;
            if (TryLoadCachedSession()) return;
            if (await TryResumeAsync(ct).ConfigureAwait(false))
            {
                if (!ProtonExitCache.HasDirectory(_config)) await FetchDirectoryAsync(ct).ConfigureAwait(false);
                return;
            }
            await AuthenticateAsync(ct).ConfigureAwait(false);
        }

        private async Task<bool> TryResumeAsync(CancellationToken ct)
        {
            if (!_useCache) return false;
            var entry = ProtonExitCache.LoadSession(_config);
            if (entry == null || entry.Seed.Length != 32 || entry.Uid.Length == 0 || entry.RefreshToken.Length == 0) return false;
            try
            {
                _uid = entry.Uid;
                _refreshToken = entry.RefreshToken;
                _accessToken = "";
                _accessTokenExpiresUtc = null;
                _keys = ProtonKeyMaterial.FromSeed(entry.Seed);
                if (!await RefreshAccessTokenAsync(ct).ConfigureAwait(false))
                {
                    _uid = "";
                    _keys = null;
                    _sessionReady = false;
                    return false;
                }
                RequireVpn(await SendAsync(HttpMethod.Get, "/vpn/v2", null, ct).ConfigureAwait(false));
                _sessionReady = true;
                SimpleLogger.Log("[Proton] the saved guest session was resumed.");
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the saved session was not resumed: {ex.Message}");
                _uid = "";
                _accessToken = "";
                _accessTokenExpiresUtc = null;
                _refreshToken = "";
                _keys = null;
                _sessionReady = false;
                return false;
            }
        }

        private async Task FetchDirectoryAsync(CancellationToken ct)
        {
            var clientConfig = await SendAuthorizedAsync(HttpMethod.Get, "/vpn/v2/clientconfig", null, ct).ConfigureAwait(false);
            var nodes = await SendDirectoryAuthorizedAsync(clientConfig, ct).ConfigureAwait(false);
            _codes = ProtonDirectory.Countries(nodes);
            ProtonExitCache.SaveDirectory(_config, nodes);
        }

        private async Task<List<ProtonNode>> SendDirectoryAuthorizedAsync(JObject? clientConfig, CancellationToken ct)
        {
            try
            {
                if (!await RefreshAccessTokenAsync(ct).ConfigureAwait(false) && _uid.Length > 0)
                    throw new ProtonException("unauthorized", 401);
                return await SendDirectoryStreamAsync(clientConfig, ct).ConfigureAwait(false);
            }
            catch (ProtonException ex) when (ex.SessionInvalid && !ct.IsCancellationRequested)
            {
                SimpleLogger.Log($"[Proton] the session was rejected ({ex.Status}/{ex.Code}); registering a new guest.");
                await ReRegisterAsync(ct).ConfigureAwait(false);
                return ProtonExitCache.LoadNodes(_config);
            }
        }

        private async Task<List<ProtonNode>> SendDirectoryStreamAsync(JObject? clientConfig, CancellationToken ct)
        {
            int rounds = 0;
            Dictionary<string, string>? verification = null;
            try
            {
                while (true)
                {
                    using var response = await SendWithEgressFallbackAsync(
                        HttpMethod.Get,
                        "/vpn/v2/logicals",
                        null,
                        ct,
                        "?WithEntriesForProtocols=WireGuardUDP&WithState=true",
                        verification,
                        HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                    int status = (int)response.StatusCode;
                    JObject document = new JObject();
                    var nodes = new List<ProtonNode>();
                    try
                    {
                        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        using var reader = new StreamReader(stream);
                        using var json = new JsonTextReader(reader)
                        {
                            DateParseHandling = DateParseHandling.None,
                            SupportMultipleContent = false
                        };
                        if (!json.Read() || json.TokenType != JsonToken.StartObject)
                            throw new ProtonException("invalid_api_response", status);
                        while (json.Read())
                        {
                            if (json.TokenType == JsonToken.EndObject) break;
                            if (json.TokenType != JsonToken.PropertyName)
                            {
                                if (json.TokenType is JsonToken.StartObject or JsonToken.StartArray) json.Skip();
                                continue;
                            }
                            string name = (string?)json.Value ?? "";
                            if (!json.Read()) break;
                            if (string.Equals(name, "LogicalServers", StringComparison.Ordinal)
                                && json.TokenType == JsonToken.StartArray)
                            {
                                nodes = ProtonDirectory.ParseNodes(json, clientConfig);
                                continue;
                            }
                            document[name] = JToken.ReadFrom(json);
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (ProtonException)
                    {
                        throw;
                    }
                    catch (JsonException)
                    {
                        throw new ProtonException("invalid_api_response", status);
                    }
                    catch (Exception ex) when (ex is IOException || ex is HttpRequestException)
                    {
                        throw new ProtonException("proton_api_unreachable", 0, 0, false, null, ex.Message);
                    }

                    int code = (int?)document["Code"] ?? 0;
                    bool success = status is >= 200 and < 300 && (code == 0 || code == 1000 || code == 1001);
                    if (success)
                    {
                        if (verification != null)
                        {
                            ProtonVerificationPolicy.ClearDeferred();
                            VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Accepted);
                        }
                        return nodes;
                    }
                    var details = document["Details"] as JObject;
                    if (code == 9001 || code == 12087)
                    {
                        if (ProtonVerificationPolicy.IsSilent || VerificationHandler == null)
                        {
                            if (ProtonVerificationPolicy.IsSilent) ProtonVerificationPolicy.NoteDeferred();
                        }
                        else if (rounds < MaxVerificationRounds)
                        {
                            if (verification != null) VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Rejected);
                            if (code == 12087 && verification != null)
                            {
                                verification = null;
                                continue;
                            }
                            var challenge = code == 12087 ? null : await RequestVerificationAsync(details, ct).ConfigureAwait(false);
                            if (challenge != null)
                            {
                                rounds++;
                                verification = challenge;
                                continue;
                            }
                            verification = null;
                        }
                    }
                    throw new ProtonException(
                        Message(code, status),
                        status,
                        code,
                        code == 9001 || code == 12087,
                        details,
                        document["Error"]?.ToString() ?? "");
                }
            }
            catch when (verification != null)
            {
                VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Failed);
                throw;
            }
        }

        private async Task<JObject> SendAuthorizedAsync(
            HttpMethod method,
            string path,
            JObject? body,
            CancellationToken ct,
            string query = "")
        {
            try
            {
                if (!await RefreshAccessTokenAsync(ct).ConfigureAwait(false) && _uid.Length > 0)
                    throw new ProtonException("unauthorized", 401);
                return await SendAsync(method, path, body, ct, query).ConfigureAwait(false);
            }
            catch (ProtonException ex) when (ex.SessionInvalid && !ct.IsCancellationRequested)
            {
                SimpleLogger.Log($"[Proton] the session was rejected ({ex.Status}/{ex.Code}); registering a new guest.");
                await ReRegisterAsync(ct).ConfigureAwait(false);
                return await SendAsync(method, path, body, ct, query).ConfigureAwait(false);
            }
        }

        private async Task<string> SendAuthorizedTextAsync(
            HttpMethod method,
            string path,
            JObject? body,
            CancellationToken ct,
            string query = "")
        {
            try
            {
                if (!await RefreshAccessTokenAsync(ct).ConfigureAwait(false) && _uid.Length > 0)
                    throw new ProtonException("unauthorized", 401);
                return await SendTextAsync(method, path, body, ct, query).ConfigureAwait(false);
            }
            catch (ProtonException ex) when (ex.SessionInvalid && !ct.IsCancellationRequested)
            {
                SimpleLogger.Log($"[Proton] the session was rejected ({ex.Status}/{ex.Code}); registering a new guest.");
                await ReRegisterAsync(ct).ConfigureAwait(false);
                return await SendTextAsync(method, path, body, ct, query).ConfigureAwait(false);
            }
        }

        private const int MaxVerificationRounds = 3;

        private async Task<Dictionary<string, string>?> RequestVerificationAsync(JObject? details, CancellationToken ct)
        {
            var challenge = ProtonHumanVerification.FromDetails(details);
            if (challenge == null) return null;
            var headers = await VerificationHandler!(challenge, ct).ConfigureAwait(false);
            return headers != null && headers.Count > 0 ? headers : null;
        }

        private async Task<string> SendTextAsync(
            HttpMethod method,
            string path,
            JObject? body,
            CancellationToken ct,
            string query = "",
            Dictionary<string, string>? verification = null)
        {
            int rounds = 0;
            try
            {
                while (true)
                {
                    using var response = await SendWithEgressFallbackAsync(method, path, body, ct, query, verification).ConfigureAwait(false);
                    string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    int status = (int)response.StatusCode;
                    int code = ReadResponseCode(text);
                    bool success = status is >= 200 and < 300 && (code == 0 || code == 1000 || code == 1001);
                    if (success)
                    {
                        if (verification != null)
                        {
                            ProtonVerificationPolicy.ClearDeferred();
                            VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Accepted);
                        }
                        return text;
                    }
                    JObject document;
                    try { document = JObject.Parse(text); }
                    catch { throw new ProtonException("invalid_api_response", status); }
                    var details = document["Details"] as JObject;
                    if (code == 9001 || code == 12087)
                    {
                        if (ProtonVerificationPolicy.IsSilent || VerificationHandler == null)
                        {
                            if (ProtonVerificationPolicy.IsSilent) ProtonVerificationPolicy.NoteDeferred();
                        }
                        else if (rounds < MaxVerificationRounds)
                        {
                            if (verification != null) VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Rejected);
                            if (code == 12087 && verification != null)
                            {
                                verification = null;
                                continue;
                            }
                            var challenge = code == 12087 ? null : await RequestVerificationAsync(details, ct).ConfigureAwait(false);
                            if (challenge != null)
                            {
                                rounds++;
                                verification = challenge;
                                continue;
                            }
                            verification = null;
                        }
                    }
                    throw new ProtonException(
                        Message(code, status),
                        status,
                        code,
                        code == 9001 || code == 12087,
                        details,
                        document["Error"]?.ToString() ?? "");
                }
            }
            catch when (verification != null)
            {
                VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Failed);
                throw;
            }
        }

        private static int ReadResponseCode(string text)
        {
            try
            {
                using var reader = new StringReader(text);
                using var json = new JsonTextReader(reader) { DateParseHandling = DateParseHandling.None };
                if (!json.Read() || json.TokenType != JsonToken.StartObject) return 0;
                while (json.Read())
                {
                    if (json.TokenType == JsonToken.EndObject) break;
                    if (json.TokenType != JsonToken.PropertyName)
                    {
                        if (json.TokenType is JsonToken.StartObject or JsonToken.StartArray) json.Skip();
                        continue;
                    }
                    string name = (string?)json.Value ?? "";
                    if (!json.Read()) break;
                    if (string.Equals(name, "Code", StringComparison.Ordinal))
                    {
                        if (json.TokenType != JsonToken.Integer) return 0;
                        return Convert.ToInt32(json.Value, CultureInfo.InvariantCulture);
                    }
                    if (json.TokenType is JsonToken.StartObject or JsonToken.StartArray) json.Skip();
                }
            }
            catch { }
            return 0;
        }

        private async Task<bool> RefreshAccessTokenAsync(CancellationToken ct)
        {
            if (_accessToken.Length > 0 && (!_accessTokenExpiresUtc.HasValue || _accessTokenExpiresUtc.Value > DateTime.UtcNow.AddSeconds(30))) return true;
            if (_uid.Length == 0 || _refreshToken.Length == 0) return false;
            var body = new JObject
            {
                ["UID"] = _uid,
                ["RefreshToken"] = _refreshToken,
                ["ResponseType"] = "token",
                ["GrantType"] = "refresh_token",
                ["RedirectURI"] = "http://protonmail.ch"
            };
            Accept(await SendAsync(HttpMethod.Post, "/auth/v4/refresh", body, ct).ConfigureAwait(false));
            if (_keys != null && _uid.Length > 0 && _refreshToken.Length > 0)
                ProtonExitCache.SaveSession(_config, _keys.Seed, _uid, _refreshToken);
            return _accessToken.Length > 0;
        }

        private async Task ReRegisterAsync(CancellationToken ct)
        {
            ProtonExitCache.ClearSession(_config);
            _keys = null;
            _uid = "";
            _accessToken = "";
            _accessTokenExpiresUtc = null;
            _refreshToken = "";
            _codes = new();
            _sessionReady = false;
            await AuthenticateAsync(ct).ConfigureAwait(false);
            SimpleLogger.Log("[Proton] a new guest session was registered.");
        }

        private bool TryLoadCachedSession()
        {
            if (!_useCache) return false;
            var entry = ProtonExitCache.LoadSession(_config);
            if (entry == null || entry.Seed.Length != 32) return false;
            if (!ProtonExitCache.HasDirectory(_config)) return false;
            try
            {
                _keys = ProtonKeyMaterial.FromSeed(entry.Seed);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the cached key could not be restored: {ex.Message}");
                return false;
            }
            _uid = entry.Uid;
            _refreshToken = entry.RefreshToken;
            _sessionReady = true;
            return true;
        }

        private async Task AuthenticateAsync(CancellationToken ct)
        {
            Accept(await SendAsync(HttpMethod.Post, "/auth/v4/sessions", ProtonDeviceFrame.Build(), ct).ConfigureAwait(false));
            Accept(await SendAsync(HttpMethod.Post, "/auth/v4/credentialless", ProtonDeviceFrame.BuildSealed(), ct).ConfigureAwait(false));
            await SendAsync(HttpMethod.Get, "/auth/v4/scopes", null, ct).ConfigureAwait(false);
            RequireVpn(await SendAsync(HttpMethod.Get, "/vpn/v2", null, ct).ConfigureAwait(false));
            await FetchDirectoryAsync(ct).ConfigureAwait(false);

            _keys = ProtonKeyMaterial.Generate();
            var certificate = new JObject
            {
                ["ClientPublicKey"] = _keys.PublicKeyPem,
                ["ClientPublicKeyMode"] = "EC",
                ["DeviceName"] = DeviceName,
                ["Mode"] = "session",
                ["Features"] = new JArray()
            };
            await SendAsync(HttpMethod.Post, "/vpn/v1/certificate", certificate, ct).ConfigureAwait(false);
            ProtonExitCache.SaveSession(_config, _keys.Seed, _uid, _refreshToken);
            _sessionReady = true;
        }

        private static void RequireVpn(JObject response)
        {
            var vpn = response["VPN"] as JObject;
            int status = (int?)vpn?["Status"] ?? 0;
            int? maxConnect = (int?)vpn?["MaxConnect"];
            int delinquent = (int?)response["Delinquent"] ?? 0;
            int maxTier = (int?)vpn?["MaxTier"] ?? 0;
            if (status != 1 || (maxConnect ?? 0) < 1 || delinquent != 0 || maxTier < 0)
                throw new ProtonException("vpn_permission_denied", 200, 0, false, vpn);
        }

        private void Accept(JObject response)
        {
            string uid = response["UID"]?.ToString() ?? "";
            string access = response["AccessToken"]?.ToString() ?? "";
            string refresh = response["RefreshToken"]?.ToString() ?? "";
            if (uid.Length > 0) _uid = uid;
            if (access.Length > 0)
            {
                _accessToken = access;
                _accessTokenExpiresUtc = ReadAccessExpiry(response, access);
            }
            if (refresh.Length > 0) _refreshToken = refresh;
        }

        private static DateTime? ReadAccessExpiry(JObject response, string accessToken)
        {
            if (response["ExpiresIn"] is JValue value && value.Value != null)
            {
                try
                {
                    double seconds = Convert.ToDouble(value.Value, CultureInfo.InvariantCulture);
                    if (seconds > 0) return DateTime.UtcNow.AddSeconds(seconds);
                }
                catch { }
            }
            string[] parts = (accessToken ?? "").Split('.');
            if (parts.Length != 3) return null;
            try
            {
                string payload = parts[1].Replace('-', '+').Replace('_', '/');
                switch (payload.Length % 4)
                {
                    case 2: payload += "=="; break;
                    case 3: payload += "="; break;
                }
                var json = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                if ((long?)json["exp"] is long exp && exp > 0)
                    return DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
            }
            catch { }
            return null;
        }

        private async Task<JObject> SendAsync(
            HttpMethod method,
            string path,
            JObject? body,
            CancellationToken ct,
            string query = "",
            Dictionary<string, string>? verification = null)
        {
            int rounds = 0;
            try
            {
                while (true)
                {
                    using var response = await SendWithEgressFallbackAsync(method, path, body, ct, query, verification).ConfigureAwait(false);
                    string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    JObject document;
                    try { document = JObject.Parse(text); }
                    catch { throw new ProtonException("invalid_api_response", (int)response.StatusCode); }

                    int code = (int?)document["Code"] ?? 0;
                    bool success = (int)response.StatusCode is >= 200 and < 300 && (code == 0 || code == 1000 || code == 1001);
                    if (success)
                    {
                        if (verification != null)
                        {
                            ProtonVerificationPolicy.ClearDeferred();
                            VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Accepted);
                        }
                        return document;
                    }
                    var details = document["Details"] as JObject;
                    if (code == 9001 || code == 12087)
                    {
                        if (ProtonVerificationPolicy.IsSilent || VerificationHandler == null)
                        {
                            if (ProtonVerificationPolicy.IsSilent) ProtonVerificationPolicy.NoteDeferred();
                        }
                        else if (rounds < MaxVerificationRounds)
                        {
                            if (verification != null) VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Rejected);
                            if (code == 12087 && verification != null)
                            {
                                verification = null;
                                continue;
                            }
                            var challenge = code == 12087 ? null : await RequestVerificationAsync(details, ct).ConfigureAwait(false);
                            if (challenge != null)
                            {
                                rounds++;
                                verification = challenge;
                                continue;
                            }
                            verification = null;
                        }
                    }
                    throw new ProtonException(
                        Message(code, (int)response.StatusCode),
                        (int)response.StatusCode,
                        code,
                        code == 9001 || code == 12087,
                        details,
                        document["Error"]?.ToString() ?? "");
                }
            }
            catch when (verification != null)
            {
                VerificationOutcomeHandler?.Invoke(ProtonVerificationResult.Failed);
                throw;
            }
        }

        private async Task WaitForProxyListeningAsync(CancellationToken ct)
        {
            EnsureTransportForEgress();
            if (!_viaProxy || _proxyPreflight || _proxyPort <= 0) return;
            _proxyPreflight = true;
            if (await ProtonTransport.WaitListeningAsync(_proxyPort, ProxyWait, ct).ConfigureAwait(false))
                SimpleLogger.Log($"[Proton] 127.0.0.1:{_proxyPort} is listening.");
        }

        private async Task<HttpResponseMessage> SendWithEgressFallbackAsync(
            HttpMethod method,
            string path,
            JObject? body,
            CancellationToken ct,
            string query,
            Dictionary<string, string>? verification,
            HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
        {
            try
            {
                await WaitForProxyListeningAsync(ct).ConfigureAwait(false);
                return await SendOnceAsync(method, path, body, ct, query, verification, completion).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception first) when (first is HttpRequestException || first is OperationCanceledException)
            {
                Exception last = first;

                if (_viaProxy && !_proxyWaited && _proxyPort > 0)
                {
                    _proxyWaited = true;
                    if (await ProtonTransport.WaitListeningAsync(_proxyPort, ProxyWait, ct).ConfigureAwait(false))
                    {
                        SimpleLogger.Log($"[Proton] 127.0.0.1:{_proxyPort} is up; the request goes back through the tunnel.");
                        try
                        {
                            return await SendOnceAsync(method, path, body, ct, query, verification, completion).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception retry) when (retry is HttpRequestException || retry is OperationCanceledException)
                        {
                            last = retry;
                        }
                    }
                }

                if (!SwitchEgress())
                    throw new ProtonException("proton_api_unreachable", 0, 0, false, null, last.Message);
                try
                {
                    return await SendOnceAsync(method, path, body, ct, query, verification, completion).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception again) when (again is HttpRequestException || again is OperationCanceledException)
                {
                    throw new ProtonException("proton_api_unreachable", 0, 0, false, null, again.Message);
                }
            }
        }

        private async Task<HttpResponseMessage> SendOnceAsync(
            HttpMethod method,
            string path,
            JObject? body,
            CancellationToken ct,
            string query,
            Dictionary<string, string>? verification,
            HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
        {
            EnsureTransportForEgress();
            using var request = new HttpRequestMessage(method, Base + path + query);
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.protonmail.v1+json");
            request.Headers.TryAddWithoutValidation("x-pm-appversion", AppVersion);
            request.Headers.TryAddWithoutValidation("User-Agent", ProtonDeviceFrame.UserAgent);
            request.Headers.TryAddWithoutValidation("x-pm-locale", ProtonDeviceFrame.Locale);
            if (_uid.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("x-pm-uid", _uid);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            }
            if (verification != null)
            {
                foreach (var pair in verification) request.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
            }
            if (body != null)
                request.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");

            return await _http.SendAsync(request, completion, ct).ConfigureAwait(false);
        }

        private static string Message(int code, int status) => code switch
        {
            9001 => "human_verification_required",
            9002 => "device_verification_required",
            8002 => "wrong_password",
            8004 => "session_not_allowed",
            10200 => "credentialless_disabled",
            12087 => "human_verification_invalid",
            5003 => "unsupported_client_version",
            5005 => "unsupported_api_version",
            429 => "rate_limited",
            _ => status == 401 ? "unauthorized" : status == 429 ? "rate_limited" : "api_rejected"
        };
    }
}
