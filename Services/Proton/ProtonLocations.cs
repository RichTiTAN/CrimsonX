using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using Newtonsoft.Json.Linq;

namespace CrimsonX.Services.Proton
{
    public static class ProtonLocations
    {
        private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(30);
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static readonly object StateLock = new();
        private static readonly StringComparer PersianNames =
            StringComparer.Create(CultureInfo.GetCultureInfo("fa-IR"), ignoreCase: true);

        private static List<string> _codes = new();
        private static bool _loaded;
        private static bool _loading;
        private static string _lastError = "";
        private static DateTime _lastFetchUtc = DateTime.MinValue;
        private static DateTime _lastAttemptUtc = DateTime.MinValue;
        private static bool _attemptedThisSession;

        public static event Action? Changed;

        public static IReadOnlyList<string> Codes
        {
            get { lock (StateLock) return _codes.ToList(); }
        }

        public static bool Loaded
        {
            get { lock (StateLock) return _loaded; }
        }

        public static bool Loading
        {
            get { lock (StateLock) return _loading; }
        }

        public static string LastError
        {
            get { lock (StateLock) return _lastError; }
        }

        public static DateTime LastFetchUtc
        {
            get { lock (StateLock) return _lastFetchUtc; }
        }

        public static bool NeedsRetry
        {
            get
            {
                lock (StateLock)
                    return _attemptedThisSession && (_lastError.Length > 0 || !_loaded);
            }
        }

        public static async Task<bool> EnsureLoadedAsync(AppConfig? config, CancellationToken ct = default)
        {
            if (AttemptedThisSession()) return Loaded;
            if (!Loaded) TryLoadCache(config);
            if (AttemptedThisSession()) return Loaded;
            if (RecentFailure()) return Loaded;
            using var silent = ProtonVerificationPolicy.SuppressPrompt();
            return await RefreshAsync(config, ct, force: false).ConfigureAwait(false);
        }

        public static void LoadCached(AppConfig? config)
        {
            if (Loaded) return;
            TryLoadCache(config);
        }

        private static bool AttemptedThisSession()
        {
            lock (StateLock) return _attemptedThisSession;
        }

        private static bool RecentFailure()
        {
            lock (StateLock)
                return _lastError.Length > 0 && DateTime.UtcNow - _lastAttemptUtc < RetryPause;
        }

        public static async Task<bool> RefreshAsync(AppConfig? config, CancellationToken ct = default, bool force = true)
        {
            if (!force && AttemptedThisSession()) return Loaded;
            bool entered;
            try
            {
                entered = await Gate.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            if (!entered) return false;
            try
            {
                if (!force && AttemptedThisSession()) return Loaded;
                lock (StateLock)
                {
                    _lastAttemptUtc = DateTime.UtcNow;
                    _attemptedThisSession = true;
                }
                SetLoading(true);
                try
                {
                    if (config == null)
                    {
                        SetError(Localization.AppStrings.ProtonErrorUnreachable);
                        return false;
                    }
                    var codes = await ProtonExitSource.RefreshDirectoryAsync(config, ct).ConfigureAwait(false);
                    if (codes.Count == 0)
                    {
                        SetError(Localization.AppStrings.ProtonErrorRejected(0));
                        return false;
                    }
                    SetCodes(codes, "");
                    ProtonVerificationPolicy.ClearDeferred();
                    SaveCache(config);
                    SimpleLogger.Log($"[Proton] locations refreshed: {codes.Count} free locations");
                    return true;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    SetError(Localization.AppStrings.ProtonErrorTimeout);
                    return false;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (ProtonException ex)
                {
                    SimpleLogger.Log($"[Proton] countries: {ex.Message} ({ex.Status}/{ex.Code}) {ex.Detail}".TrimEnd());
                    SetError(Describe(ex));
                    return false;
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log(ex);
                    string detail = (ex.Message ?? "").Trim();
                    if (detail.Length > 80) detail = detail.Substring(0, 80);
                    SetError(detail.Length == 0
                        ? Localization.AppStrings.ProtonErrorUnreachable
                        : Localization.AppStrings.ProtonErrorUnreachableDetail(detail));
                    return false;
                }
                finally
                {
                    SetLoading(false);
                }
            }
            finally
            {
                Gate.Release();
            }
        }

        internal static string Describe(ProtonException ex) => ex.Status == 429
            ? Localization.AppStrings.ProtonErrorRateLimited
            : ex.Code switch
        {
            8004 => Localization.AppStrings.ProtonErrorRefusedSession,
            9001 or 9002 or 12087 => Localization.AppStrings.ProtonErrorVerification,
            429 => Localization.AppStrings.ProtonErrorRateLimited,
            10200 => Localization.AppStrings.ProtonErrorCredentiallessDisabled,
            _ => ex.Message is "proton_api_unreachable" or "config_missing"
                ? Localization.AppStrings.ProtonErrorUnreachable
                : Localization.AppStrings.ProtonErrorRejected(ex.Code)
        };

        public static void Publish(AppConfig? config, IEnumerable<string>? codes)
        {
            var list = codes?
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Select(code => code.Trim().ToUpperInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(code => code, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (list == null || list.Count == 0) return;
            bool same;
            lock (StateLock)
                same = _loaded && _lastError.Length == 0 && _codes.SequenceEqual(list, StringComparer.OrdinalIgnoreCase);
            if (same) return;
            SetCodes(list, "");
            SaveCache(config);
        }

        public static string DisplayName(string code, bool persian)
        {
            string text = (code ?? "").Trim().ToUpperInvariant();
            if (text.Length == 0) return "";
            if (text == CrimsonX.Models.ProfilePaths.AutoLocation) return Localization.AppStrings.ProfilesLocationAuto;
            string english = CrimsonX.Localization.GeoTranslation.GetCountryEn(text, text);
            return persian ? CrimsonX.Localization.GeoTranslation.GetCountryFa(text, english) : english;
        }

        public static IEnumerable<string> DisplayOrder(IEnumerable<string> codes, bool persian)
            => persian
                ? codes.OrderBy(code => DisplayName(code, true), PersianNames)
                : codes.OrderBy(code => DisplayName(code, false), StringComparer.OrdinalIgnoreCase);

        internal static void SeedForTests(IEnumerable<string> codes)
        {
            lock (StateLock)
            {
                _codes = (codes ?? Array.Empty<string>()).Select(code => code.Trim().ToUpperInvariant())
                    .Where(code => code.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(code => code, StringComparer.OrdinalIgnoreCase).ToList();
                _loaded = _codes.Count > 0;
                _loading = false;
                _lastError = "";
                _lastFetchUtc = DateTime.UtcNow;
                _attemptedThisSession = true;
            }
        }

        internal static void ResetForTests()
        {
            lock (StateLock)
            {
                _codes = new List<string>();
                _loaded = false;
                _loading = false;
                _lastError = "";
                _lastFetchUtc = DateTime.MinValue;
                _lastAttemptUtc = DateTime.MinValue;
                _attemptedThisSession = false;
            }
        }

        private static void SetLoading(bool value)
        {
            lock (StateLock) _loading = value;
            Raise();
        }

        private static void SetCodes(IEnumerable<string> codes, string error, DateTime? fetchedUtc = null)
        {
            lock (StateLock)
            {
                _codes = codes.Select(code => code.Trim().ToUpperInvariant())
                    .Where(code => code.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(code => code, StringComparer.OrdinalIgnoreCase).ToList();
                _loaded = _codes.Count > 0;
                _lastError = error;
                _lastFetchUtc = fetchedUtc ?? DateTime.UtcNow;
            }
            Raise();
        }

        private static void SetError(string error)
        {
            lock (StateLock) _lastError = error;
            Raise();
        }

        private static void Raise()
        {
            try { Changed?.Invoke(); }
            catch (Exception ex) { SimpleLogger.Log(ex); }
        }

        private static string CachePath(AppConfig? config)
        {
            string baseDir = config?.BaseDir ?? "";
            if (baseDir.Length == 0) baseDir = AppContext.BaseDirectory;
            return Path.Combine(baseDir, "Data", "cache", "proton-locations.json");
        }

        private static void TryLoadCache(AppConfig? config)
        {
            try
            {
                string text = ConfigCache.LoadString(CachePath(config));
                if (string.IsNullOrWhiteSpace(text)) return;
                var root = JObject.Parse(text);
                var array = root["codes"] as JArray;
                if (array == null) return;
                var codes = array.Values<string>()
                    .Where(code => !string.IsNullOrWhiteSpace(code))
                    .Select(code => code!.Trim().ToUpperInvariant())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (codes.Count == 0) return;
                DateTime? fetched = root["fetchedUtc"]?.Value<DateTime?>();
                SetCodes(codes, "", fetched);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] cached locations unreadable: {ex.Message}");
            }
        }

        private static void SaveCache(AppConfig? config)
        {
            try
            {
                var root = new JObject
                {
                    ["codes"] = new JArray(Codes.Select(code => (object)code).ToArray()),
                    ["fetchedUtc"] = DateTime.UtcNow
                };
                ConfigCache.SaveString(CachePath(config), root.ToString());
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] cached locations could not be saved: {ex.Message}");
            }
        }
    }
}
