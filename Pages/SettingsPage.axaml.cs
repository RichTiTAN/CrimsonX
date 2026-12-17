/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CrimsonX.Models;

namespace CrimsonX.Pages
{
    public class ExcludedContinentItem
    {
        public string Key { get; set; } = "";
        public string Display { get; set; } = "";
    }

    public partial class SettingsPage : SettingsSectionBase
    {
        private bool _settingsInitialSyncDone;
        private int _settingsSyncDepth;
        private SettingsSectionBase[] _sections = Array.Empty<SettingsSectionBase>();
        private ScrollViewer? _scroller;
        public static SettingsPage? Instance { get; private set; }

        internal StartupSection? Startup => this.FindControl<StartupSection>("sectionStartup");
        internal ConnectionSection? Connection => this.FindControl<ConnectionSection>("sectionConnection");
        internal PersonalizationSection? Personalization => this.FindControl<PersonalizationSection>("sectionPersonalization");
        internal SystemSection? System => this.FindControl<SystemSection>("sectionSystem");
        internal AdvancedSection? Advanced => this.FindControl<AdvancedSection>("sectionAdvanced");

        internal T? FindSettingControl<T>(string name) where T : Control
        {
            T? found = this.FindControl<T>(name);
            if (found != null) return found;
            found = Startup?.FindControl<T>(name);
            if (found != null) return found;
            found = Connection?.FindControl<T>(name);
            if (found != null) return found;
            found = Personalization?.FindControl<T>(name);
            if (found != null) return found;
            found = System?.FindControl<T>(name);
            if (found != null) return found;
            return Advanced?.FindControl<T>(name);
        }

        public SettingsPage()
        {
            InitializeComponent();
            Instance = this;
            var startup = Startup;
            var connection = Connection;
            var personalization = Personalization;
            var system = System;
            var advanced = Advanced;
            if (startup != null) startup.Page = this;
            if (connection != null) connection.Page = this;
            if (personalization != null) personalization.Page = this;
            if (system != null) system.Page = this;
            if (advanced != null) advanced.Page = this;
            var sectionList = new List<SettingsSectionBase>(5);
            if (startup != null) sectionList.Add(startup);
            if (connection != null) sectionList.Add(connection);
            if (personalization != null) sectionList.Add(personalization);
            if (system != null) sectionList.Add(system);
            if (advanced != null) sectionList.Add(advanced);
            _sections = sectionList.ToArray();
            _scroller = this.FindControl<ScrollViewer>("Scroller");
            _settingsContent = this.FindControl<Border>("settingsContent");
            if (_settingsContent != null)
            {
                _settingsContentMargin = _settingsContent.Margin;
                _settingsContent.SizeChanged += (_, _) => ApplyReadoutInset();
            }
            if (_scroller != null)
            {
                _scroller.ScrollChanged += OnScrollerScrollChanged;
                _scroller.SizeChanged += OnScrollerSizeChanged;
            }
            connection?.AttachSubscriptionDrag();
            CrimsonX.Services.CountryExitFeed.Changed += OnCountryFeedChanged;
            CrimsonX.Services.Proton.ProtonLocations.Changed += OnProtonLocationsChanged;
        }

        internal static void ClearInstance() { Instance?.Connection?.CancelSubscriptionWork(); Instance = null; }

        internal void ReleaseTransientData() => Connection?.ReleaseTransientData();

        private void OnProtonLocationsChanged()
        {
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                Connection?.RefreshExitNodePane();
                Advanced?.RefreshProtonCard();
            });
        }

        private void OnCountryFeedChanged()
        {
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => Connection?.RefreshExitNodePane());
        }

        internal void ShowSettingsPage()
        {
            var carousel = this.FindControl<Carousel>("settingsCarousel");
            if (carousel != null) carousel.SelectedIndex = 0;
            ApplyReadoutInset();
            RefreshStickyHeaders();
            Connection?.RefreshOnShow();
        }

        internal void RefreshStickyHeaders() => UpdateStickyHeaders();

        private void OnScrollerScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            UpdateStickyHeaders();
            ApplyReadoutInset();
        }

        private void OnScrollerSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            UpdateStickyHeaders();
            ApplyReadoutInset();
        }

        private void UpdateStickyHeaders()
        {
            if (_scroller == null) return;
            for (int i = 0; i < _sections.Length; i++) _sections[i].UpdateSticky(_scroller);
        }

        // ── The pinned readout bar ──

        private double _readoutInset;
        private double _appliedInset = -1;
        private Avalonia.Thickness? _settingsContentMargin;
        private Border? _settingsContent;

        internal void SetReadoutInset(double barHeight)
        {
            _readoutInset = barHeight > 0 ? barHeight : 0;
            ApplyReadoutInset();
        }

        private void ApplyReadoutInset()
        {
            var scroller = _scroller;
            var content = _settingsContent;
            if (scroller == null || content == null || !_settingsContentMargin.HasValue) return;
            double contentHeight = content.Bounds.Height > 0 ? content.Bounds.Height : content.DesiredSize.Height;
            double viewport = scroller.Viewport.Height;
            double inset = viewport > 0 && contentHeight > 0
                ? Math.Clamp(contentHeight - viewport + 2 * _readoutInset, 0, _readoutInset)
                : 0;
            if (Math.Abs(inset - _appliedInset) < 0.5) return;
            _appliedInset = inset;
            var margin = _settingsContentMargin.Value;
            content.Margin = new Avalonia.Thickness(margin.Left, margin.Top, margin.Right, margin.Bottom + inset);
        }

        public void SyncUI()
        {
            if (_settingsSyncDepth == 0) _isInitializingSettings = true;
            _settingsSyncDepth++;
            try
            {
                Startup?.SyncFromConfig();
                Connection?.SyncFromConfig();
                Advanced?.SyncFromConfig();
                System?.SyncFromConfig();
                Personalization?.SyncFromConfig();
                var _cfg = MainWindow.Instance.Config;
                var btnAdBlockTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnAdBlockTog");
                if (btnAdBlockTog != null) btnAdBlockTog.IsChecked = _cfg.EnableAdBlock;
            }
            finally
            {
                _settingsSyncDepth--;
                if (_settingsSyncDepth == 0) _isInitializingSettings = false;
            }
            if (!_settingsInitialSyncDone)
            {
                _settingsInitialSyncDone = true;
                Connection?.ResetInitialSyncState();
            }
        }

        public void ApplyLanguage()
        {
            Startup?.ApplyLanguage();
            Connection?.ApplyLanguage();
            Advanced?.ApplyLanguage();
            System?.ApplyLanguage();
            Personalization?.ApplyLanguage();
            SyncUI();
        }

        public void SetAdBlockToggle(bool enabled)
        {
            var toggle = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnAdBlockTog");
            if (toggle != null && toggle.IsChecked != enabled) toggle.IsChecked = enabled;
        }

        private async void SettingTog_CheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            try
            {
                if (_isInitializingSettings) return;
                var tog = sender as global::Avalonia.Controls.ToggleSwitch;
                if (tog == null) return;
                bool val = tog.IsChecked ?? false;
                if (tog.Name == "btnAdBlockTog")
                    MainWindow.Instance.SetAdBlock(val);
                MainWindow.Instance.RequestConfigSave();
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        public void ClosePopups()
        {
            System?.ClosePopups();
            Advanced?.ClosePopups();
        }

        internal void UpdateLightDismissOverlay()
        {
            bool anyPopupOpen = System?.IsLanguagePopupOpen == true || Advanced?.IsLbPolicyPopupOpen == true;
            if (anyPopupOpen) return;
            var sld = MainWindow.Instance?.FindControl<global::Avalonia.Controls.Border>("LightDismissOverlay");
            if (sld != null) sld.IsVisible = false;
        }

        public void SyncWarpUI() => Advanced?.SyncWarpUI();
        internal void RefreshProtonCard() => Advanced?.RefreshProtonCard();
        internal void RefreshExitNodePane() => Connection?.RefreshExitNodePane();
        internal void RefreshDummyXrayButton() => Advanced?.RefreshDummyXrayButton();
        public void ApplyConnectionModeUI(string mode) => Connection?.ApplyConnectionModeUI(mode);
        internal void SyncLbAdapterPanel() => Advanced?.SyncLbAdapterPanel();
        internal void SyncDpiBypassFromConfig() => Advanced?.SyncDpiBypassFromConfig();
        internal void ScanAdapters()
        {
            Connection?.ScanOwnAdapters();
            Advanced?.RefreshAfterAdapterScan();
        }
        internal void OpenCustomConfigsSection() => Connection?.OpenCustomConfigsSection();
        public void SubmitCustomConfigs() => Connection?.SubmitCustomConfigs();
        public void SubmitCustomConfigsFromQuickSettings() => Connection?.SubmitCustomConfigsFromQuickSettings();
        public string ImportCustomConfig(int slot, string text) => Connection?.ImportCustomConfig(slot, text) ?? "";
        public void PingCustomConfig(int slot, string text) => Connection?.PingCustomConfig(slot, text);
        public void SaveCustomConfig(int slot, string text) => Connection?.SaveCustomConfig(slot, text);
        internal void SetCustomConfigSlotEnabled(int slot, bool enabled) => Connection?.SetCustomConfigSlotEnabled(slot, enabled);
        internal void NotifySubscriptionsChanged() => Connection?.NotifySubscriptionsChanged();
        internal void RefreshSavedConfigs() => Connection?.RefreshSavedConfigs();
        internal void AttachQuickSettingsConfigBoxes(ComboBox? box1, ComboBox? box2) => Connection?.AttachQuickSettingsConfigBoxes(box1, box2);
        internal void ShowQuickSettingsConfigs() => Connection?.ShowQuickSettingsConfigs();
        internal void RefreshCustomConfigsSubmit() => Connection?.RefreshCustomConfigsSubmit();
        internal async Task<string> PickConfigFileTextAsync() => Connection != null ? await Connection.PickConfigFileTextAsync() : "";
        internal static bool ConfigBoxMatchesStored(string visible, string stored, string title) => ConnectionSection.ConfigBoxMatchesStored(visible, stored, title);
        internal static void EnterPerConfigMode(AppConfig cfg) => ConnectionSection.EnterPerConfigMode(cfg);
        internal static bool LeavePerConfigMode(AppConfig cfg) => ConnectionSection.LeavePerConfigMode(cfg);
        internal static string SlotBoxKey(int slot) => ConnectionSection.SlotBoxKey(slot);
        internal static string QuickSlotBoxKey(int slot) => ConnectionSection.QuickSlotBoxKey(slot);
        internal static string ConfigBoxTitle(string raw) => ConnectionSection.ConfigBoxTitle(raw);
    }
}
