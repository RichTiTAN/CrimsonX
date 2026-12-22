/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;

namespace CrimsonX.Services.Proton
{
    internal static class ProtonAutoSync
    {
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static bool _launchStarted;
        private static bool _guestReady;
        private static bool _guestFresh;
        private static int _scheduled;

        internal static async Task OnLaunchAsync(AppConfig? config)
        {
            if (_launchStarted || config == null) return;
            _launchStarted = true;
            ProtonLocations.LoadCached(config);
            await RunAsync(config, afterConnect: false).ConfigureAwait(false);
        }

        private static bool ProtonExitActive(AppConfig config)
            => ProtonExitSource.IsSelected(config) && !config.ExitNodeAuto;

        private static bool IsSettled(AppConfig config)
            => _guestReady && _guestFresh && !ProtonLocations.NeedsRetry && !ProtonExitActive(config);

        internal static Task AfterConnectAsync(AppConfig? config)
        {
            if (config == null) return Task.CompletedTask;
            if (ProtonVerificationPolicy.Deferred) return Task.CompletedTask;
            if (IsSettled(config)) return Task.CompletedTask;
            if (Interlocked.Exchange(ref _scheduled, 1) == 1) return Task.CompletedTask;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(RetryDelay).ConfigureAwait(false);
                    if (IsSettled(config)) return;
                    await RunAsync(config, afterConnect: true).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log($"[Proton] the delayed sync failed: {ex.Message}");
                }
                finally
                {
                    Volatile.Write(ref _scheduled, 0);
                }
            });
            return Task.CompletedTask;
        }

        private static async Task RunAsync(AppConfig config, bool afterConnect)
        {
            bool entered;
            try
            {
                entered = await Gate.WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            if (!entered)
            {
                SimpleLogger.Log($"[Proton] {(afterConnect ? "after-connect" : "launch")} sync skipped: another Proton sync is still running.");
                return;
            }
            try
            {
                if (ProtonVerificationPolicy.Deferred) return;
                using var silent = ProtonVerificationPolicy.SuppressPrompt();
                if (!afterConnect && !_guestReady)
                {
                    if (await ProtonExitSource.RefreshGuestOnceAsync(config, CancellationToken.None).ConfigureAwait(false))
                    {
                        _guestReady = true;
                        _guestFresh = true;
                        if (ProtonLocations.Loaded)
                        {
                            SimpleLogger.Log($"[Proton] fresh guest ready: {ProtonLocations.Codes.Count} free locations");
                            if (ProtonExitActive(config))
                                await ProtonExitSource.EnsureExitAsync(config, CancellationToken.None).ConfigureAwait(false);
                            return;
                        }
                    }
                }
                if (afterConnect && !_guestFresh && !ProtonVerificationPolicy.Deferred)
                {
                    if (await ProtonExitSource.RefreshGuestOnceAsync(config, CancellationToken.None).ConfigureAwait(false))
                    {
                        _guestReady = true;
                        _guestFresh = true;
                        if (ProtonLocations.Loaded)
                        {
                            if (ProtonExitActive(config))
                                await ProtonExitSource.EnsureExitAsync(config, CancellationToken.None).ConfigureAwait(false);
                            SimpleLogger.Log($"[Proton] fresh guest ready: {ProtonLocations.Codes.Count} free locations");
                            return;
                        }
                    }
                }
                if (!_guestReady && !ProtonVerificationPolicy.Deferred)
                    _guestReady = await ProtonExitSource.EnsureGuestAsync(config, CancellationToken.None).ConfigureAwait(false);
                if (!_guestReady) return;
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                bool refreshed = await ProtonLocations.RefreshAsync(config, cts.Token, force: afterConnect).ConfigureAwait(false);
                if (refreshed && ProtonExitActive(config))
                {
                    using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await ProtonExitSource.EnsureExitAsync(config, exitCts.Token).ConfigureAwait(false);
                }
                SimpleLogger.Log(refreshed
                    ? $"[Proton] {(afterConnect ? "after-connect" : "launch")} sync: {ProtonLocations.Codes.Count} free locations"
                    : $"[Proton] {(afterConnect ? "after-connect" : "launch")} sync could not refresh the list: {ProtonLocations.LastError}");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Proton] the automatic sync failed: {ex.Message}");
            }
            finally
            {
                Gate.Release();
            }
        }

        internal static void ResetForTests()
        {
            _launchStarted = false;
            _guestReady = false;
            _guestFresh = false;
            Volatile.Write(ref _scheduled, 0);
            ProtonVerificationPolicy.ResetForTests();
        }
    }
}
