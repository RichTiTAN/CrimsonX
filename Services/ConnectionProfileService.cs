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
using System.Threading;
using System.Threading.Tasks;
using CrimsonX.Models;
using CrimsonX.Services.Proton;
using AS = CrimsonX.Localization.AppStrings;

namespace CrimsonX.Services
{
    public static class ConnectionProfileService
    {
        private sealed class ProfileStore
        {
            public bool Seeded { get; set; }
            public int Schema { get; set; }
            public List<ConnectionProfile> Profiles { get; set; } = new List<ConnectionProfile>();
            public string ActiveId { get; set; } = "";
            public ProfileSnapshot? Baseline { get; set; }
            public ProfileSnapshot? Applied { get; set; }
            public ulong WrittenMask { get; set; }
            public ulong CompareMask { get; set; }
        }

        internal sealed class ResolvedNodes
        {
            public string EntryProtonConfig { get; set; } = "";
            public string ExitCountry { get; set; } = "";
            public string ExitChainJson { get; set; } = "";
            public string ExitProtonCountry { get; set; } = "";
        }

        public const string WarpOnlyId = "builtin-warp";
        public const string WarpToProtonId = "builtin-warp-proton";
        public const string WarpToDefaultId = "builtin-warp-default";
        public const string DefaultToProtonId = "builtin-default-proton";
        public const string ProtonOnlyId = "builtin-proton";

        private const int DefaultBuiltInCount = 5;

        private const int ProfileSchema = 1;

        internal static readonly string[] LocationOptions = { "ALL", "North America", "South America", "Europe", "Asia", "Africa", "Oceania" };

        private static readonly string[] Palette = { "#68D391", "#63B3ED", "#B794F4", "#F687B3", "#F6AD55", "#4FD1C5", "#F56565", "#E2E8F0" };

        private static readonly object Sync = new object();
        private static ProfileStore _store = new ProfileStore();
        private static bool _loaded;
        private static bool _applying;
        private static bool _pendingMiddleRepair;

        public static event Action? Changed;

        public static string[] PaletteColors => Palette;

        private static string StorePath() => SecureJsonStore.PathFor("connection_profiles.bin");

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (Sync)
            {
                if (_loaded) return;
                LoadCore();
                _loaded = true;
            }
        }

        public static void Release()
        {
            lock (Sync)
            {
                if (_applying || !_loaded || !string.IsNullOrEmpty(_store.ActiveId)) return;
                _store = new ProfileStore();
                _loaded = false;
                _pendingMiddleRepair = false;
            }
        }

        private static void LoadCore()
        {
            ProfileStore? store = null;
            try
            {
                string path = StorePath();
                if (File.Exists(path)) store = SecureJsonStore.Load<ProfileStore>(path);
            }
            catch (Exception ex) { SimpleLogger.Log(ex); store = null; }
            _store = store ?? new ProfileStore();
            _store.Profiles ??= new List<ConnectionProfile>();
            _store.Profiles.RemoveAll(profile => profile == null || string.IsNullOrEmpty(profile.Id));
            _pendingMiddleRepair = false;
            bool normalizedChanged = false;
            foreach (var profile in _store.Profiles)
            {
                bool droppedMiddle = NormalizeEntryPath(profile.Entry?.Path) == ProfilePaths.Default
                    && string.Equals((profile.Middle?.Path ?? "").Trim(), ProfilePaths.Custom, StringComparison.OrdinalIgnoreCase);
                Normalize(profile);
                if (!droppedMiddle) continue;
                normalizedChanged = true;
                if (string.Equals(profile.Id, _store.ActiveId, StringComparison.Ordinal)) _pendingMiddleRepair = true;
            }
            if (!_store.Seeded)
            {
                SeedDefaults();
                _store.Seeded = true;
                _store.Schema = ProfileSchema;
                SaveStore();
            }
            else
            {
                bool migrated = false;
                if (_store.Schema < ProfileSchema)
                {
                    UpgradeAutoProton(_store.Profiles);
                    _store.Schema = ProfileSchema;
                    migrated = true;
                }
                if (EnsureBuiltIns() || normalizedChanged || migrated)
                {
                    SaveStore();
                }
            }
            if (!string.IsNullOrEmpty(_store.ActiveId) && _store.Profiles.All(profile => profile.Id != _store.ActiveId))
                ClearActiveLocked();
        }

        private static void Normalize(ConnectionProfile profile)
        {
            profile.Name = (profile.Name ?? "").Trim();
            profile.Color = NormalizeColor(profile.Color);
            profile.Entry ??= new ProfileEntryNode();
            profile.Middle ??= new ProfileMiddleNode();
            profile.Exit ??= new ProfileExitNode();
            profile.Entry.Path = NormalizeEntryPath(profile.Entry.Path);
            profile.Entry.Location = NormalizeLocation(profile.Entry.Location);
            profile.Entry.Engine = NormalizeEngine(profile.Entry.Engine);
            profile.Entry.Config ??= "";
            profile.Entry.ProtonCountry = NormalizeProtonCountry(profile.Entry.ProtonCountry);
            profile.Middle.Path = NormalizeMiddlePath(profile.Middle.Path, profile.Entry.Path);
            profile.Middle.Config ??= "";
            profile.Exit.Path = NormalizeExitPath(profile.Exit.Path, profile.Entry.Path);
            profile.Exit.Location = NormalizeCountry(profile.Exit.Location);
            profile.Exit.Config ??= "";
            profile.Exit.ProtonCountry = NormalizeProtonCountry(profile.Exit.ProtonCountry);
        }

        private static void UpgradeAutoProton(IReadOnlyList<ConnectionProfile> profiles)
        {
            if (profiles == null) return;
            for (int i = 0; i < profiles.Count; i++)
            {
                var profile = profiles[i];
                if (profile == null || !profile.IsBuiltIn) continue;
                if (profile.Exit != null
                    && profile.Exit.Path == ProfilePaths.Proton
                    && NormalizeProtonCountry(profile.Exit.ProtonCountry).Length == 0)
                    profile.Exit.ProtonCountry = ProfilePaths.AutoLocation;
                if (profile.Entry != null
                    && profile.Entry.Path == ProfilePaths.Proton
                    && NormalizeProtonCountry(profile.Entry.ProtonCountry).Length == 0)
                    profile.Entry.ProtonCountry = ProfilePaths.AutoLocation;
            }
        }

        private static void SeedDefaults() => InsertMissingBuiltIns(_store.Profiles);

        private static bool EnsureBuiltIns() => InsertMissingBuiltIns(_store.Profiles) > 0;

        internal static int InsertMissingBuiltIns(List<ConnectionProfile> list)
        {
            var defaults = CreateDefaultProfiles(PickDefaultColors(list));
            int inserted = 0;
            for (int i = 0; i < defaults.Count; i++)
            {
                if (list.Any(profile => profile.Id == defaults[i].Id)) continue;
                list.Insert(Math.Min(i, list.Count), defaults[i]);
                inserted++;
            }
            return inserted;
        }

        private static string[] PickDefaultColors(IReadOnlyList<ConnectionProfile> existing)
        {
            var used = new HashSet<string>(existing.Select(profile => NormalizeColor(profile.Color)), StringComparer.OrdinalIgnoreCase);
            var free = Palette.Where(color => !used.Contains(color)).ToList();
            var picked = new string[DefaultBuiltInCount];
            for (int i = 0; i < picked.Length; i++)
            {
                if (free.Count > 0)
                {
                    int index = Random.Shared.Next(free.Count);
                    picked[i] = free[index];
                    free.RemoveAt(index);
                }
                else picked[i] = Palette[Random.Shared.Next(Palette.Length)];
            }
            return picked;
        }

        internal static List<ConnectionProfile> CreateDefaultProfiles(IReadOnlyList<string> colors)
        {
            string Color(int index)
                => colors != null && index < colors.Count && !string.IsNullOrWhiteSpace(colors[index])
                    ? colors[index]
                    : Palette[index % Palette.Length];
            return new List<ConnectionProfile>
            {
                new ConnectionProfile
                {
                    Id = WarpOnlyId,
                    Name = AS.ProfilesWarpOnly,
                    Color = Color(0),
                    IsBuiltIn = true,
                    Entry = new ProfileEntryNode { Path = ProfilePaths.Warp, Engine = WarpEngines.Usque },
                    Middle = new ProfileMiddleNode { Path = ProfilePaths.None },
                    Exit = new ProfileExitNode { Path = ProfilePaths.None }
                },
                new ConnectionProfile
                {
                    Id = WarpToProtonId,
                    Name = AS.ProfilesWarpToProton,
                    Color = Color(1),
                    IsBuiltIn = true,
                    Entry = new ProfileEntryNode { Path = ProfilePaths.Warp, Engine = WarpEngines.Usque },
                    Middle = new ProfileMiddleNode { Path = ProfilePaths.None },
                    Exit = new ProfileExitNode { Path = ProfilePaths.Proton, ProtonCountry = ProfilePaths.AutoLocation }
                },
                new ConnectionProfile
                {
                    Id = WarpToDefaultId,
                    Name = AS.ProfilesWarpToDefault,
                    Color = Color(2),
                    IsBuiltIn = true,
                    Entry = new ProfileEntryNode { Path = ProfilePaths.Warp, Engine = WarpEngines.Usque },
                    Middle = new ProfileMiddleNode { Path = ProfilePaths.None },
                    Exit = new ProfileExitNode { Path = ProfilePaths.Default }
                },
                new ConnectionProfile
                {
                    Id = DefaultToProtonId,
                    Name = AS.ProfilesDefaultToProton,
                    Color = Color(3),
                    IsBuiltIn = true,
                    Entry = new ProfileEntryNode { Path = ProfilePaths.Default, Location = ProfilePaths.AllLocations },
                    Middle = new ProfileMiddleNode { Path = ProfilePaths.None },
                    Exit = new ProfileExitNode { Path = ProfilePaths.Proton, ProtonCountry = ProfilePaths.AutoLocation }
                },
                new ConnectionProfile
                {
                    Id = ProtonOnlyId,
                    Name = AS.ProfilesProtonOnly,
                    Color = Color(4),
                    IsBuiltIn = true,
                    Entry = new ProfileEntryNode { Path = ProfilePaths.Proton, ProtonCountry = ProfilePaths.AutoLocation },
                    Middle = new ProfileMiddleNode { Path = ProfilePaths.None },
                    Exit = new ProfileExitNode { Path = ProfilePaths.None }
                }
            };
        }
        private static void SaveStore()
        {
            try { SecureJsonStore.Save(StorePath(), _store); }
            catch (Exception ex) { SimpleLogger.Log(ex); }
        }

        public static List<ConnectionProfile> Profiles
        {
            get { EnsureLoaded(); return _store.Profiles; }
        }

        public static string ActiveId
        {
            get { EnsureLoaded(); return _store.ActiveId ?? ""; }
        }

        public static ConnectionProfile? ActiveProfile
        {
            get
            {
                EnsureLoaded();
                string id = _store.ActiveId ?? "";
                return id.Length == 0 ? null : _store.Profiles.FirstOrDefault(profile => profile.Id == id);
            }
        }

        public static bool IsActive(string? profileId)
            => !string.IsNullOrEmpty(profileId) && string.Equals(ActiveId, profileId, StringComparison.Ordinal);

        public static int IndexOf(string? profileId)
            => string.IsNullOrEmpty(profileId) ? -1 : Profiles.FindIndex(profile => profile.Id == profileId);

        public static ConnectionProfile? Find(string? profileId)
            => string.IsNullOrEmpty(profileId) ? null : Profiles.FirstOrDefault(profile => profile.Id == profileId);

        public static void SaveProfiles() => SaveStore();

        public static string NormalizeColor(string? color)
        {
            string text = (color ?? "").Trim();
            if (text.Length == 0) return Palette[0];
            try { global::Avalonia.Media.Color.Parse(text); } catch { return Palette[0]; }
            return text;
        }

        public static string[] EntryPathOptions() => new[] { ProfilePaths.Default, ProfilePaths.Warp, ProfilePaths.Custom, ProfilePaths.Proton };

        public static string[] MiddlePathOptions(string? entryPath) => NormalizeEntryPath(entryPath) switch
        {
            ProfilePaths.Warp => new[] { ProfilePaths.None, ProfilePaths.Default, ProfilePaths.Custom },
            ProfilePaths.Proton => new[] { ProfilePaths.None, ProfilePaths.Custom },
            _ => new[] { ProfilePaths.None }
        };

        public static string[] ExitPathOptions(string? entryPath) => NormalizeEntryPath(entryPath) == ProfilePaths.Proton
            ? new[] { ProfilePaths.None, ProfilePaths.Custom, ProfilePaths.Default }
            : new[] { ProfilePaths.None, ProfilePaths.Custom, ProfilePaths.Default, ProfilePaths.Proton };

        public static string NormalizeEntryPath(string? path) => (path ?? "").Trim().ToUpperInvariant() switch
        {
            ProfilePaths.Warp => ProfilePaths.Warp,
            ProfilePaths.Custom => ProfilePaths.Custom,
            ProfilePaths.Proton => ProfilePaths.Proton,
            _ => ProfilePaths.Default
        };

        public static string NormalizeMiddlePath(string? path, string? entryPath)
        {
            string entry = NormalizeEntryPath(entryPath);
            string text = (path ?? "").Trim().ToUpperInvariant();
            if (text == ProfilePaths.Custom) return entry == ProfilePaths.Warp || entry == ProfilePaths.Proton ? ProfilePaths.Custom : ProfilePaths.None;
            if (text == ProfilePaths.Default) return entry == ProfilePaths.Warp ? ProfilePaths.Default : ProfilePaths.None;
            return ProfilePaths.None;
        }

        public static string NormalizeExitPath(string? path, string? entryPath)
        {
            string entry = NormalizeEntryPath(entryPath);
            string text = (path ?? "").Trim().ToUpperInvariant();
            if (text == ProfilePaths.Custom) return ProfilePaths.Custom;
            if (text == ProfilePaths.Default) return ProfilePaths.Default;
            if (text == ProfilePaths.Proton) return entry == ProfilePaths.Proton ? ProfilePaths.None : ProfilePaths.Proton;
            return ProfilePaths.None;
        }

        public static string NormalizeLocation(string? location)
        {
            string text = (location ?? "").Trim();
            if (text.Length == 0 || string.Equals(text, ProfilePaths.AllLocations, StringComparison.OrdinalIgnoreCase)) return ProfilePaths.AllLocations;
            foreach (string name in CrimsonX.Controls.NavigationBar.ContinentNames)
                if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase)) return name;
            return ProfilePaths.AllLocations;
        }

        public static string NormalizeEngine(string? engine) => WarpEngines.Normalise(engine);

        public static string NormalizeCountry(string? country)
        {
            string text = (country ?? "").Trim().ToUpperInvariant();
            return text.Length == 2 ? text : "";
        }

        public static string NormalizeProtonCountry(string? country)
        {
            string text = (country ?? "").Trim().ToUpperInvariant();
            if (text == ProfilePaths.AutoLocation) return ProfilePaths.AutoLocation;
            return text.Length == 2 ? text : "";
        }
        public static async Task<bool> ApplyAsync(string? profileId)
        {
            var window = MainWindow.Instance;
            if (window == null) return false;
            EnsureLoaded();
            var profile = Find(profileId);
            if (profile == null || _applying) return false;
            _applying = true;
            try
            {
                var cfg = window.Config;
                Normalize(profile);
                var resolved = await ResolveAsync(profile, cfg, window).ConfigureAwait(true);
                if (resolved == null) return false;
                ProfileSnapshot baseline;
                if (!string.IsNullOrEmpty(_store.ActiveId) && _store.Baseline != null)
                {
                    baseline = _store.Baseline.Clone();
                    _store.Baseline.Write(cfg, (ProfileField)_store.WrittenMask);
                }
                else baseline = ProfileSnapshot.Capture(cfg);
                var target = ProfileSnapshot.Capture(cfg);
                var mask = BuildTarget(profile, target, resolved);
                target.Write(cfg, mask);
                _store.ActiveId = profile.Id;
                _store.Baseline = baseline;
                _store.Applied = target.Clone();
                _store.WrittenMask = (ulong)mask;
                _store.CompareMask = (ulong)CompareMaskFor(profile, mask);
                window.SaveConfig();
                SaveStore();
                RaiseChanged();
                window.ShowToast(AS.ToastProfileApplied(profile.Name, window.State.IsEngineRunning), ToastKind.Success);
                return true;
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                window.ShowToast(AS.ToastProfileApplyFailed, ToastKind.Error);
                return false;
            }
            finally { _applying = false; }
        }

        public static bool Deactivate()
        {
            var window = MainWindow.Instance;
            if (window == null) return false;
            EnsureLoaded();
            if (string.IsNullOrEmpty(_store.ActiveId) || _store.Baseline == null)
            {
                ClearActiveLocked();
                SaveStore();
                return false;
            }
            if (_applying) return false;
            _applying = true;
            try
            {
                bool running = window.State.IsEngineRunning;
                _store.Baseline.Write(window.Config, (ProfileField)_store.WrittenMask);
                ClearActiveLocked();
                window.SaveConfig();
                SaveStore();
                RaiseChanged();
                window.ShowToast(AS.ToastProfileDisabled(running), ToastKind.Info);
                return true;
            }
            finally { _applying = false; }
        }

        public static bool RepairActiveForConfig()
        {
            var window = MainWindow.Instance;
            if (window == null) return false;
            EnsureLoaded();
            if (!_pendingMiddleRepair) return false;
            _pendingMiddleRepair = false;
            if (string.IsNullOrEmpty(_store.ActiveId) || _store.Baseline == null)
            {
                ClearActiveLocked();
                SaveStore();
                return false;
            }
            _applying = true;
            try
            {
                _store.Baseline.Write(window.Config, (ProfileField)_store.WrittenMask);
                ClearActiveLocked();
                window.SaveConfig();
                SaveStore();
                RaiseChanged();
                SimpleLogger.Log("[Profiles] The active profile's middle node was removed for a default entry; previous settings restored.");
                return true;
            }
            finally { _applying = false; }
        }

        public static void OnConfigSaved(AppConfig? cfg)
        {
            if (_applying || cfg == null || !_loaded) return;
            if (string.IsNullOrEmpty(_store.ActiveId) || _store.Applied == null || _store.Baseline == null) return;
            var changed = _store.Applied.Changed(cfg, (ProfileField)_store.CompareMask);
            if (changed == ProfileField.None) return;
            var written = (ProfileField)_store.WrittenMask;
            var restore = RestoreMaskFor(written, changed);
            _applying = true;
            try
            {
                _store.Baseline.Write(cfg, restore);
                ClearActiveLocked();
                SaveStore();
            }
            finally { _applying = false; }
            SimpleLogger.Log($"[Profiles] The active profile was dropped after a manual change ({changed}); restored {restore}.");
            var window = MainWindow.Instance;
            if (window == null) return;
            RaiseChanged();
            window.ShowToast(AS.ToastProfileDropped, ToastKind.Info);
        }

        internal static ProfileField RestoreMaskFor(ProfileField written, ProfileField changed)
        {
            if ((changed & (ProfileField.ExitFields & ~ProfileField.ExitNodeAuto)) != 0)
                changed |= ProfileField.ExitFields;
            if ((changed & (ProfileField.CustomConfig1 | ProfileField.CustomConfig2)) != 0)
                changed |= ProfileField.CustomFields;
            return written & ~changed;
        }

        private static void ClearActiveLocked()
        {
            _store.ActiveId = "";
            _store.Baseline = null;
            _store.Applied = null;
            _store.WrittenMask = 0;
            _store.CompareMask = 0;
        }

        private static void RaiseChanged()
        {
            try { Changed?.Invoke(); }
            catch (Exception ex) { SimpleLogger.Log(ex); }
        }

        internal static void ResetForTests()
        {
            lock (Sync)
            {
                _store = new ProfileStore();
                _loaded = false;
                _applying = false;
                _pendingMiddleRepair = false;
            }
            Changed = null;
        }

        internal static void SeedActiveForTests(ConnectionProfile profile, AppConfig baseline, AppConfig applied)
        {
            _store = new ProfileStore { Seeded = true };
            _store.Profiles.Add(profile);
            _store.ActiveId = profile.Id;
            _store.Baseline = ProfileSnapshot.Capture(baseline);
            _store.Applied = ProfileSnapshot.Capture(applied);
            _store.WrittenMask = (ulong)ProfileField.All;
            _store.CompareMask = (ulong)ProfileField.All;
            _loaded = true;
        }        private static async Task<ResolvedNodes?> ResolveAsync(ConnectionProfile profile, AppConfig cfg, MainWindow window)
        {
            var resolved = new ResolvedNodes();
            string entryPath = NormalizeEntryPath(profile.Entry?.Path);
            string exitPath = NormalizeExitPath(profile.Exit?.Path, entryPath);
            if (entryPath == ProfilePaths.Proton)
            {
                string country = NormalizeProtonCountry(profile.Entry?.ProtonCountry);
                if (ProtonAutoPicker.IsAuto(country)) country = await ProtonAutoPicker.SeedCountryAsync(cfg, CancellationToken.None).ConfigureAwait(true);
                string config = await BuildProtonEntryAsync(cfg, country, window).ConfigureAwait(true);
                if (config.Length == 0) return null;
                resolved.EntryProtonConfig = config;
            }
            if (exitPath == ProfilePaths.Default)
            {
                var picked = await ResolveDefaultExitAsync(profile, cfg, window).ConfigureAwait(true);
                if (picked == null) return null;
                resolved.ExitCountry = picked.Code;
                resolved.ExitChainJson = picked.Link;
            }
            else if (exitPath == ProfilePaths.Proton)
            {
                string country = NormalizeProtonCountry(profile.Exit?.ProtonCountry);
                if (ProtonAutoPicker.IsAuto(country)) country = await ProtonAutoPicker.SeedCountryAsync(cfg, CancellationToken.None).ConfigureAwait(true);
                if (country.Length == 0)
                {
                    country = await PickRandomProtonAsync(cfg, window).ConfigureAwait(true);
                    if (country.Length == 0) return null;
                }
                resolved.ExitProtonCountry = country;
            }
            return resolved;
        }

        private static async Task<string> BuildProtonEntryAsync(AppConfig cfg, string country, MainWindow window)
        {
            if (ProtonLocations.Codes.Count == 0)
            {
                try { await ProtonLocations.EnsureLoadedAsync(cfg, CancellationToken.None).ConfigureAwait(true); }
                catch (Exception ex) { SimpleLogger.Log(ex); }
            }
            var codes = ProtonLocations.Codes;
            if (codes.Count == 0)
            {
                window.ShowToast(AS.ToastProfileProtonSetupRequired, ToastKind.Error);
                return "";
            }
            if (country.Length == 0) country = PickRandom(codes);
            if (!codes.Any(code => string.Equals(code, country, StringComparison.OrdinalIgnoreCase)))
            {
                window.ShowToast(AS.ToastProfileProtonLocationMissing(ProtonLocations.DisplayName(country, AS.IsPersian)), ToastKind.Error);
                return "";
            }
            try
            {
                var exit = await ProtonExitSource.EntryConfigAsync(cfg, country, CancellationToken.None).ConfigureAwait(true);
                return exit?.Config ?? "";
            }
            catch (ProtonException ex)
            {
                SimpleLogger.Log($"[Profiles] the Proton entry could not be prepared: {ex.Message} ({ex.Status}/{ex.Code})");
                window.ShowToast(ex.Message == "no_free_server_in_country"
                    ? AS.ProtonNoFreeServer(ProtonLocations.DisplayName(country, AS.IsPersian))
                    : AS.ToastProfileProtonEntryFailed(ProtonLocations.Describe(ex)), ToastKind.Error);
                return "";
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                window.ShowToast(AS.ToastProfileProtonEntryFailed(ex.Message), ToastKind.Error);
                return "";
            }
        }

        private static async Task<string> PickRandomProtonAsync(AppConfig cfg, MainWindow window)
        {
            if (ProtonLocations.Codes.Count == 0)
            {
                try { await ProtonLocations.EnsureLoadedAsync(cfg, CancellationToken.None).ConfigureAwait(true); }
                catch (Exception ex) { SimpleLogger.Log(ex); }
            }
            var codes = ProtonLocations.Codes;
            if (codes.Count == 0)
            {
                window.ShowToast(AS.ToastProfileProtonSetupRequired, ToastKind.Error);
                return "";
            }
            return PickRandom(codes);
        }

        private static async Task<CountryNode?> ResolveDefaultExitAsync(ConnectionProfile profile, AppConfig cfg, MainWindow window)
        {
            if (CountryExitFeed.Nodes.Count == 0)
            {
                try { await CountryExitFeed.EnsureFreshAsync(cfg).ConfigureAwait(true); }
                catch (Exception ex) { SimpleLogger.Log(ex); }
            }
            var nodes = CountryExitFeed.Nodes;
            if (nodes.Count == 0)
            {
                window.ShowToast(AS.ExitNodeSourceUnavailable, ToastKind.Error);
                return null;
            }
            string code = NormalizeCountry(profile.Exit?.Location);
            if (code.Length > 0)
            {
                var chosen = CountryExitFeed.NodeFor(code);
                if (chosen != null) return chosen;
                window.ShowToast(AS.ToastProfileExitLocationMissing(CountryExitFeed.DisplayName(new CountryNode { Code = code }, AS.IsPersian)), ToastKind.Error);
                return null;
            }
            var allowed = AllowedExitContinents(profile, cfg);
            var visible = nodes.Where(node => CountryExitFeed.IsVisible(node, allowed)).ToList();
            var pool = visible.Count > 0 ? visible : nodes.ToList();
            return pool[Random.Shared.Next(pool.Count)];
        }

        private static HashSet<string>? AllowedExitContinents(ConnectionProfile profile, AppConfig cfg)
        {
            if (NormalizeEntryPath(profile.Entry?.Path) == ProfilePaths.Default)
            {
                string location = NormalizeLocation(profile.Entry?.Location);
                if (!string.Equals(location, ProfilePaths.AllLocations, StringComparison.Ordinal))
                    return new HashSet<string>(StringComparer.Ordinal) { location };
            }
            return CountryExitFeed.AllowedContinents(cfg);
        }

        private static string PickRandom(IReadOnlyList<string> options)
            => options == null || options.Count == 0 ? "" : options[Random.Shared.Next(options.Count)];

        public static async Task RefreshRandomForConnectAsync(AppConfig? cfg, CancellationToken ct = default)
        {
            if (cfg == null) return;
            EnsureLoaded();
            var profile = ActiveProfile;
            if (profile == null) return;
            string entry = NormalizeEntryPath(profile.Entry?.Path);
            string exit = NormalizeExitPath(profile.Exit?.Path, entry);
            var notes = new List<string>();
            if (exit == ProfilePaths.Default && NormalizeCountry(profile.Exit?.Location).Length == 0)
            {
                if (CountryExitFeed.Nodes.Count == 0)
                {
                    try { await CountryExitFeed.EnsureFreshAsync(cfg, ct).ConfigureAwait(false); }
                    catch (Exception ex) { SimpleLogger.Log(ex); }
                }
                var nodes = CountryExitFeed.Nodes;
                var allowed = AllowedExitContinents(profile, cfg);
                var visible = nodes.Where(node => CountryExitFeed.IsVisible(node, allowed)).ToList();
                var pool = visible.Count > 0 ? visible : nodes.ToList();
                if (pool.Count > 0)
                {
                    var picked = pool[Random.Shared.Next(pool.Count)];
                    cfg.ExitNodeSource = "DEFAULT";
                    cfg.ExitNodeCountry = picked.Code;
                    cfg.V2rayChainJson = picked.Link;
                    cfg.EnableV2rayChain = true;
                    cfg.ExitNodeSuspended = false;
                    cfg.ExitNodeAuto = false;
                    notes.Add($"exit DEFAULT -> {picked.Code}");
                }
            }
            else if (exit == ProfilePaths.Proton && NormalizeProtonCountry(profile.Exit?.ProtonCountry).Length == 0)
            {
                var codes = ProtonLocations.Codes;
                if (codes.Count == 0)
                {
                    try { await ProtonLocations.EnsureLoadedAsync(cfg, ct).ConfigureAwait(false); }
                    catch (Exception ex) { SimpleLogger.Log(ex); }
                    codes = ProtonLocations.Codes;
                }
                if (codes.Count > 0)
                {
                    string pick = codes[Random.Shared.Next(codes.Count)];
                    cfg.ProtonCountry = pick;
                    notes.Add($"exit PROTON -> {pick}");
                }
            }
            if (entry == ProfilePaths.Proton)
            {
                string entryCountry = NormalizeProtonCountry(profile.Entry?.ProtonCountry);
                bool auto = ProtonAutoPicker.IsAuto(entryCountry);
                if (auto || entryCountry.Length == 0)
                {
                    var codes = ProtonLocations.Codes;
                    if (codes.Count == 0)
                    {
                        try { await ProtonLocations.EnsureLoadedAsync(cfg, ct).ConfigureAwait(false); }
                        catch (Exception ex) { SimpleLogger.Log(ex); }
                        codes = ProtonLocations.Codes;
                    }
                    if (codes.Count > 0)
                    {
                        string pick = entryCountry.Length == 0 ? codes[Random.Shared.Next(codes.Count)] : "";
                        if (auto)
                        {
                            var best = await ProtonAutoPicker.PickAsync(cfg, throughTunnel: false, ct).ConfigureAwait(false);
                            pick = best?.Country ?? await ProtonAutoPicker.SeedCountryAsync(cfg, ct).ConfigureAwait(false);
                        }
                        if (pick.Length > 0)
                        {
                            try
                            {
                                var config = await ProtonExitSource.EntryConfigAsync(cfg, pick, ct).ConfigureAwait(false);
                                string raw = config?.Config ?? "";
                                if (raw.Length > 0)
                                {
                                    cfg.CustomConfig2 = raw;
                                    notes.Add($"entry PROTON -> {pick}");
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { SimpleLogger.Log($"[Profiles] the Proton entry could not be re-rolled: {ex.Message}"); }
                        }
                    }
                }
            }
            if (notes.Count == 0) return;
            if (_store.Applied != null) _store.Applied = ProfileSnapshot.Capture(cfg);
            SaveStore();
            SimpleLogger.Log($"[Profiles] connect roll: {string.Join(", ", notes)}");
            var window = MainWindow.Instance;
            if (window == null) return;
            try { window.SaveConfig(); }
            catch (Exception ex) { SimpleLogger.Log(ex); }
        }

        internal static async Task<bool> ResolveProtonAutoExitForConnectAsync(AppConfig? cfg, CancellationToken ct = default)
        {
            if (cfg == null) return false;
            EnsureLoaded();
            var profile = ActiveProfile;
            if (profile == null) return false;
            string entry = NormalizeEntryPath(profile.Entry?.Path);
            if (NormalizeExitPath(profile.Exit?.Path, entry) != ProfilePaths.Proton) return false;
            if (!ProtonAutoPicker.IsAuto(profile.Exit?.ProtonCountry)) return false;
            ProtonAutoPicker.Pick? pick;
            try
            {
                pick = await ProtonAutoPicker.PickAsync(cfg, throughTunnel: true, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Profiles] the Proton auto roll failed: {ex.Message}");
                return false;
            }
            if (pick == null || pick.Country.Length == 0)
            {
                SimpleLogger.Log($"[Profiles] the Proton auto roll kept {cfg.ProtonCountry}");
                return false;
            }
            cfg.ProtonCountry = pick.Country;
            if (_store.Applied != null) _store.Applied = ProfileSnapshot.Capture(cfg);
            SaveStore();
            SimpleLogger.Log($"[Profiles] connect roll: exit PROTON -> {pick.Country} (auto {pick.Ms} ms via {pick.Route}, {pick.Answered}/{pick.Probed} answered)");
            var window = MainWindow.Instance;
            if (window == null) return true;
            try { window.SaveConfig(); }
            catch (Exception ex) { SimpleLogger.Log(ex); }
            return true;
        }

        internal static ProfileField BuildTarget(ConnectionProfile profile, ProfileSnapshot target, ResolvedNodes resolved)
        {
            ProfileField mask = ProfileField.None;
            string entry = NormalizeEntryPath(profile.Entry?.Path);
            string middle = NormalizeMiddlePath(profile.Middle?.Path, entry);
            string exit = NormalizeExitPath(profile.Exit?.Path, entry);
            if (entry == ProfilePaths.Warp)
            {
                target.EnableWarp = true;
                target.WarpEngine = NormalizeEngine(profile.Entry?.Engine);
                target.WarpEngineChosen = true;
                mask |= ProfileField.EnableWarp | ProfileField.WarpEngine | ProfileField.WarpEngineChosen;
            }
            else
            {
                target.EnableWarp = false;
                mask |= ProfileField.EnableWarp;
                if (entry == ProfilePaths.Default)
                {
                    string location = NormalizeLocation(profile.Entry?.Location);
                    if (string.Equals(location, ProfilePaths.AllLocations, StringComparison.Ordinal))
                    {
                        target.EnableExcludedContinents = false;
                        target.ExcludedContinents = new List<string>();
                    }
                    else
                    {
                        target.EnableExcludedContinents = true;
                        target.ExcludedContinents = CrimsonX.Controls.NavigationBar.ExcludedContinentsFor(new[] { location });
                    }
                    mask |= ProfileField.RegionFields;
                }
            }
            if (entry == ProfilePaths.Custom)
            {
                target.EnableCustomConfigs = true;
                target.CustomConfig1 = (profile.Entry?.Config ?? "").Trim();
                target.CustomConfig1Enabled = true;
                target.CustomConfig1Auto = false;
                target.CustomConfig2Enabled = false;
                target.CustomConfig2Auto = false;
                mask |= ProfileField.EnableCustomConfigs | ProfileField.CustomConfig1 | ProfileField.CustomConfig1Enabled
                      | ProfileField.CustomConfig1Auto | ProfileField.CustomConfig2Enabled | ProfileField.CustomConfig2Auto;
            }
            else if (entry == ProfilePaths.Proton)
            {
                bool midCustom = middle == ProfilePaths.Custom;
                target.EnableCustomConfigs = true;
                target.CustomConfig2 = resolved?.EntryProtonConfig ?? "";
                target.CustomConfig2Enabled = true;
                target.CustomConfig2Auto = false;
                target.CustomConfig1Enabled = midCustom;
                target.CustomConfig1Auto = false;
                if (midCustom) target.CustomConfig1 = (profile.Middle?.Config ?? "").Trim();
                mask |= ProfileField.EnableCustomConfigs | ProfileField.CustomConfig2 | ProfileField.CustomConfig2Enabled
                      | ProfileField.CustomConfig2Auto | ProfileField.CustomConfig1Enabled | ProfileField.CustomConfig1Auto;
                if (midCustom) mask |= ProfileField.CustomConfig1;
            }
            else if (middle == ProfilePaths.Custom)
            {
                target.EnableCustomConfigs = true;
                target.CustomConfig1 = (profile.Middle?.Config ?? "").Trim();
                target.CustomConfig1Enabled = true;
                target.CustomConfig1Auto = false;
                target.CustomConfig2Enabled = false;
                target.CustomConfig2Auto = false;
                mask |= ProfileField.EnableCustomConfigs | ProfileField.CustomConfig1 | ProfileField.CustomConfig1Enabled
                      | ProfileField.CustomConfig1Auto | ProfileField.CustomConfig2Enabled | ProfileField.CustomConfig2Auto;
            }
            else if (middle == ProfilePaths.Default || middle == ProfilePaths.None)
            {
                target.EnableCustomConfigs = false;
                mask |= ProfileField.EnableCustomConfigs;
            }
            switch (exit)
            {
                case ProfilePaths.Default:
                    target.ExitNodeSource = "DEFAULT";
                    target.ExitNodeCountry = resolved?.ExitCountry ?? "";
                    target.ExitNodeAuto = false;
                    target.ExitNodeSuspended = false;
                    target.EnableV2rayChain = true;
                    target.V2rayChainJson = resolved?.ExitChainJson ?? "";
                    mask |= ProfileField.ExitNodeSource | ProfileField.ExitNodeCountry | ProfileField.ExitNodeAuto
                          | ProfileField.ExitNodeSuspended | ProfileField.EnableV2rayChain | ProfileField.V2rayChainJson;
                    break;
                case ProfilePaths.Custom:
                    target.ExitNodeSource = "CUSTOM";
                    target.V2rayChainJson = (profile.Exit?.Config ?? "").Trim();
                    target.ExitNodeCustomJson = (profile.Exit?.Config ?? "").Trim();
                    target.ExitNodeCustomEnabled = true;
                    target.ExitNodeAuto = false;
                    target.ExitNodeSuspended = false;
                    target.EnableV2rayChain = true;
                    mask |= ProfileField.ExitNodeSource | ProfileField.V2rayChainJson | ProfileField.ExitNodeCustomJson
                          | ProfileField.ExitNodeCustomEnabled | ProfileField.ExitNodeAuto | ProfileField.ExitNodeSuspended
                          | ProfileField.EnableV2rayChain;
                    break;
                case ProfilePaths.Proton:
                    target.ExitNodeSource = "PROTON";
                    target.ProtonCountry = resolved?.ExitProtonCountry ?? "";
                    target.ExitNodeAuto = false;
                    target.ExitNodeSuspended = false;
                    target.EnableV2rayChain = true;
                    mask |= ProfileField.ExitNodeSource | ProfileField.ProtonCountry | ProfileField.ExitNodeAuto
                          | ProfileField.ExitNodeSuspended | ProfileField.EnableV2rayChain;
                    break;
                default:
                    target.ExitNodeAuto = true;
                    target.EnableV2rayChain = false;
                    target.ExitNodeSuspended = false;
                    mask |= ProfileField.ExitNodeAuto | ProfileField.EnableV2rayChain | ProfileField.ExitNodeSuspended;
                    break;
            }
            return mask;
        }

        internal static ProfileField CompareMaskFor(ConnectionProfile profile, ProfileField written)
        {
            ProfileField compare = written & ~ProfileField.ExitNodeSuspended;
            string entry = NormalizeEntryPath(profile.Entry?.Path);
            string exit = NormalizeExitPath(profile.Exit?.Path, entry);
            if (exit != ProfilePaths.Custom)
                compare &= ~(ProfileField.V2rayChainJson | ProfileField.EnableV2rayChain);
            return compare;
        }

        public static bool IsProtonEntryChain(AppConfig? cfg)
        {
            var active = ActiveProfile;
            if (active == null) return false;
            string entry = NormalizeEntryPath(active.Entry?.Path);
            string middle = NormalizeMiddlePath(active.Middle?.Path, entry);
            return entry == ProfilePaths.Proton && middle == ProfilePaths.Custom;
        }

        public static bool IsWarpOnly(AppConfig? cfg)
        {
            if (cfg == null || !cfg.EnableWarp) return false;
            var active = ActiveProfile;
            if (active == null) return false;
            string entry = NormalizeEntryPath(active.Entry?.Path);
            string middle = NormalizeMiddlePath(active.Middle?.Path, entry);
            return entry == ProfilePaths.Warp && middle == ProfilePaths.None;
        }

        internal static string BuildTunnelEntryChain(string middleDoc, int tunnelPort)
        {
            if (string.IsNullOrWhiteSpace(middleDoc) || tunnelPort <= 0) return "";
            if (!ConfigConverter.TryXrayChain(middleDoc, out var hops, out _, out _) || hops.Count == 0) return "";
            var socks = TunnelEngine.BuildXraySocksOutbound(tunnelPort);
            if (socks["outbounds"] is not Newtonsoft.Json.Linq.JArray array || array.Count == 0) return "";
            if (array[0] is not Newtonsoft.Json.Linq.JObject socksHop) return "";
            hops.Add((Newtonsoft.Json.Linq.JObject)socksHop.DeepClone());
            return ConfigConverter.BuildXrayChain(hops);
        }    }
}
