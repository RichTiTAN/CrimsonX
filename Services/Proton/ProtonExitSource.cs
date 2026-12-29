using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;

namespace CrimsonX.Services.Proton
{
    public static class ProtonExitSource
    {
        public const string Source = "PROTON";

        private static ProtonClient? _client;

        public static bool IsSelected(AppConfig? config)
            => config != null
               && string.Equals(config.ExitNodeSource, Source, StringComparison.OrdinalIgnoreCase)
               && !string.IsNullOrWhiteSpace(config.ProtonCountry);

        private static void EnsureVerificationPrompt()
        {
            if (ProtonClient.VerificationHandler == null)
                CrimsonX.Dialogs.ProtonVerificationPrompt.Install();
        }

        public static async Task<bool> EnsureGuestAsync(AppConfig config, CancellationToken ct)
        {
            if (config == null) return false;
            EnsureVerificationPrompt();
            var client = _client ??= new ProtonClient(config);
            bool ok = await client.EnsureGuestAsync(ct).ConfigureAwait(false);
            if (!ok) _client = null;
            return ok;
        }

        public static async Task<IReadOnlyList<string>> RefreshDirectoryAsync(AppConfig config, CancellationToken ct)
        {
            if (config == null) throw new ProtonException("config_missing");
            EnsureVerificationPrompt();
            var client = _client ??= new ProtonClient(config);
            try
            {
                return await client.RefreshDirectoryAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                _client = null;
                throw;
            }
        }

        public static async Task<bool> EnsureExitAsync(AppConfig config, CancellationToken ct)
        {
            if (config == null || !IsSelected(config) || config.ExitNodeAuto) return true;
            EnsureVerificationPrompt();
            string country = (config.ProtonCountry ?? "").Trim().ToUpperInvariant();
            if (ProtonAutoPicker.IsAuto(country))
            {
                var picked = await ProtonAutoPicker.PickAsync(config, throughTunnel: true, ct).ConfigureAwait(false);
                country = picked?.Country ?? await ProtonAutoPicker.SeedCountryAsync(config, ct).ConfigureAwait(false);
            }
            try
            {
                var client = _client ??= new ProtonClient(config);
                var exit = await client.EnsureExitAsync(country, ct).ConfigureAwait(false);
                config.V2rayChainJson = exit.Config;
                config.EnableV2rayChain = true;
                config.ExitNodeSuspended = false;
                ProtonLocations.Publish(config, client.CountryCodes);
                ProtonVerificationPolicy.ClearDeferred();
                SimpleLogger.Log(
                    $"[ExitNode] the Proton exit is ready: {exit.Node.Country} {exit.Node.City} " +
                    $"{exit.Node.Endpoint}:{exit.Node.Port}" + (country.Length == 0 ? " (automatic)" : $" for {country}"));
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ProtonException ex) when (ex.Message == "no_free_server_in_country")
            {
                _client = null;
                config.EnableV2rayChain = false;
                config.V2rayChainJson = "";
                config.ExitNodeSuspended = true;
                string named = ProtonLocations.DisplayName(country, Localization.AppStrings.IsPersian);
                string reason = Localization.AppStrings.ProtonNoFreeServer(named.Length > 0 ? named : country);
                SimpleLogger.Log($"[ExitNode] the Proton exit was not prepared: {reason}");
                Notify(reason);
                return false;
            }
            catch (ProtonException ex)
            {
                _client = null;
                config.EnableV2rayChain = false;
                config.V2rayChainJson = "";
                string reason = ProtonLocations.Describe(ex);
                SimpleLogger.Log($"[Proton] exit could not be prepared: {ex.Message} ({ex.Status}/{ex.Code}) {ex.Detail}".TrimEnd());
                Notify(Localization.AppStrings.ToastProtonExitNotPrepared(reason));
                return false;
            }
            catch (Exception ex)
            {
                _client = null;
                config.EnableV2rayChain = false;
                config.V2rayChainJson = "";
                SimpleLogger.Log($"[Proton] exit failed: {ex.Message}");
                Notify(Localization.AppStrings.ToastProtonExitNotPrepared(Localization.AppStrings.ProtonErrorUnreachable));
                return false;
            }
        }

        public static async Task<ProtonExit?> EntryConfigAsync(AppConfig config, string country, CancellationToken ct)
        {
            if (config == null) throw new ProtonException("config_missing");
            EnsureVerificationPrompt();
            var client = _client ??= new ProtonClient(config);
            try
            {
                return await client.EnsureExitAsync(country, ct).ConfigureAwait(false);
            }
            catch
            {
                _client = null;
                throw;
            }
        }
        private static void Notify(string message)
        {
            try
            {
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    MainWindow.Instance?.ShowToast(message, CrimsonX.ToastKind.Error));
            }
            catch
            {
            }
        }

        public static void Reset()
        {
            _client = null;
            _guestRefreshedThisSession = false;
        }

        public static string LastError { get; private set; } = "";

        private static bool _guestRefreshedThisSession;

        public static async Task<bool> RefreshGuestOnceAsync(AppConfig? config, CancellationToken ct, bool force = false)
        {
            if (config == null || (_guestRefreshedThisSession && !force)) return false;
            LastError = "";
            EnsureVerificationPrompt();
            try
            {
                var client = new ProtonClient(config, useCache: false);
                var codes = await client.GetCountryCodesAsync(ct).ConfigureAwait(false);
                _guestRefreshedThisSession = true;
                _client = client;
                ProtonLocations.Publish(config, codes);
                ProtonVerificationPolicy.ClearDeferred();
                SimpleLogger.Log($"[Proton] guest profile refreshed for this session ({codes.Count} free locations)");
                return true;
            }
            catch (OperationCanceledException)
            {
                LastError = Localization.AppStrings.ProtonErrorTimeout;
                SimpleLogger.Log("[Proton] the session refresh was canceled.");
                return false;
            }
            catch (ProtonException ex)
            {
                LastError = ProtonLocations.Describe(ex);
                SimpleLogger.Log($"[Proton] the session refresh failed; the cached guest stays: {ex.Message} ({ex.Status}/{ex.Code}) {ex.Detail}".TrimEnd());
                return false;
            }
            catch (Exception ex)
            {
                LastError = Localization.AppStrings.ProtonErrorUnreachable;
                SimpleLogger.Log($"[Proton] the session refresh failed; the cached guest stays: {ex.Message}");
                return false;
            }
        }

        public static async Task<bool> RefreshGuestAsync(AppConfig? config, CancellationToken ct)
        {
            LastError = "";
            if (config == null)
            {
                LastError = Localization.AppStrings.ProtonErrorUnreachable;
                return false;
            }
            _client = null;
            EnsureVerificationPrompt();
            try
            {
                ProtonExitCache.Clear(config);
                var client = new ProtonClient(config, useCache: false);
                var codes = await client.GetCountryCodesAsync(ct).ConfigureAwait(false);
                _guestRefreshedThisSession = true;
                _client = client;
                ProtonLocations.Publish(config, codes);
                ProtonVerificationPolicy.ClearDeferred();
                SimpleLogger.Log($"[Proton] guest profile refreshed ({codes.Count} free locations)");
                return true;
            }
            catch (OperationCanceledException)
            {
                LastError = Localization.AppStrings.ProtonErrorTimeout;
                SimpleLogger.Log("[Proton] guest refresh was canceled.");
                return false;
            }
            catch (ProtonException ex)
            {
                LastError = ProtonLocations.Describe(ex);
                SimpleLogger.Log($"[Proton] guest refresh: {ex.Message} ({ex.Status}/{ex.Code}) {ex.Detail}".TrimEnd());
                return false;
            }
            catch (Exception ex)
            {
                LastError = Localization.AppStrings.ProtonErrorUnreachable;
                SimpleLogger.Log(ex);
                return false;
            }
        }

        public static async Task<bool> RecoverGuestAsync(AppConfig? config, CancellationToken ct)
        {
            if (config == null) return false;
            bool refreshed = await RefreshGuestOnceAsync(config, ct, force: true).ConfigureAwait(false);
            if (!refreshed)
            {
                SimpleLogger.Log("[Proton] guest profile recovery failed.");
                return false;
            }
            bool rebuilt = await EnsureExitAsync(config, ct).ConfigureAwait(false);
            SimpleLogger.Log(rebuilt
                ? "[Proton] guest profile recovery succeeded; the exit was rebuilt."
                : "[Proton] guest profile recovery failed: the exit could not be rebuilt.");
            return rebuilt;
        }

        public static async Task<IReadOnlyList<string>> GetCountriesAsync(AppConfig config, CancellationToken ct)
        {
            if (config == null) throw new ProtonException("config_missing");
            EnsureVerificationPrompt();
            _client ??= new ProtonClient(config);
            var client = _client;
            try
            {
                return await client.GetCountryCodesAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                _client = null;
                throw;
            }
        }
    }
}
