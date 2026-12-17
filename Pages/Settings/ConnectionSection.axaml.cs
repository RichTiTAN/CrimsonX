/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using CrimsonX.Services.Proton;

namespace CrimsonX.Pages
{
    public partial class ConnectionSection : SettingsSectionBase
    {
        public ConnectionSection()
        {
            InitializeComponent();
        }

        protected override void OnSectionExpandedChanged(bool expanded)
        {
            if (expanded)
            {
                RefreshExitNodePane();
                if (_exitNodeExpanded) _ = EnsureProtonLocationsAsync();
                if (_subscriptionsExpanded)
                {
                    if (!_subscriptionsLoaded) RefreshSubscriptionChips();
                    RefreshSubscriptionConfigs();
                }
                if (_savedConfigsExpanded) RefreshSavedConfigs();
            }
            else
            {
                ReleaseTransientData();
            }
        }

        internal void ReleaseTransientData()
        {
            ReleaseSubscriptions();
            ReleaseSavedConfigs();
            CrimsonX.Services.AppCustomConfigStore.ReleaseCache();
        }

        public void ApplyConnectionModeUI(string mode)
        {
            string wanted = CrimsonX.Services.ConnectionModes.Normalise(mode);
            this.FindControl<Button>("btnSetProxyMode")?.Classes.Remove("activeMode");
            this.FindControl<Button>("btnSetVpnMode")?.Classes.Remove("activeMode");
            this.FindControl<Button>("btnSetClearProxy")?.Classes.Remove("activeMode");
            string active = wanted switch
            {
                CrimsonX.Services.ConnectionModes.Vpn   => "btnSetVpnMode",
                CrimsonX.Services.ConnectionModes.Clear => "btnSetClearProxy",
                _                                        => "btnSetProxyMode"
            };
            this.FindControl<Button>(active)?.Classes.Add("activeMode");
        }

        private async void ConnectionMode_Click(object? sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is not Button button) return;
                var main = MainWindow.Instance;
                if (main == null) return;
                await main.SetConnectionModeAsync(CrimsonX.Services.ConnectionModes.Normalise(button.Tag as string));
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        // ── Custom Configs ──

        private void SetCustomConfigsExpanded(bool expanded, bool revertPending = true)
    {
        var pan = this.FindControl<global::Avalonia.Controls.Border>("panCustomConfigs");
        var ico = this.FindControl<global::Avalonia.Controls.PathIcon>("icoCustomConfigsExpander");
        var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panCustomConfigsToggle");
        var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnCustomConfigsToggle");
        if (!expanded && revertPending) DiscardCustomConfigsDraft();
        _customConfigsExpanded = expanded;
        if (pan != null)
        {
            pan.MaxHeight = expanded ? 250 : 0;
            pan.Opacity = expanded ? 1 : 0;
            if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(expanded ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = expanded ? new global::Avalonia.CornerRadius(8, 8, 0, 0) : new global::Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = expanded ? new global::Avalonia.CornerRadius(8, 8, 0, 0) : new global::Avalonia.CornerRadius(8);
            if (expanded)
            {
                ResyncCustomConfigsFromConfig();
                RecalculateCustomConfigsDirty();
            }
        }
        UpdateCustomConfigsSubmitVisibility();
    }

    internal void OpenCustomConfigsSection()
    {
        SetSectionExpanded(true);
        SetCustomConfigsExpanded(true);
        this.FindControl<global::Avalonia.Controls.Border>("panCustomConfigsToggle")?.BringIntoView();
    }

    private void btnCustomConfigsToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var src = e.Source as global::Avalonia.Controls.Control;
        while (src != null)
        {
            if (src.Name == "togCustomConfigs") return;
            src = src.Parent as global::Avalonia.Controls.Control;
        }
        SetCustomConfigsExpanded(!_customConfigsExpanded);
    }

    private void togCustomConfigs_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isInitializingSettings) return;
        var tog = sender as global::Avalonia.Controls.ToggleSwitch;
        if (tog != null && tog.IsChecked != null)
        {
            if (tog.IsChecked == true)
            {
                bool anyEnabled = AnyCustomConfigSlotEnabledForUi(MainWindow.Instance.Config);
                if (!anyEnabled)
                {
                    if (CustomAutoNeedsPair(MainWindow.Instance.Config))
                        MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.CustomAutoNeedsConfig, ToastKind.Error);
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                    SetCustomConfigsExpanded(true);
                    return;
                }
                ResolveCustomConfigSlots();
                CommitCustomConfigRawDraft();
                _customConfigDraftActive = false;
                _draftConfig1 = "";
                _draftConfig2 = "";
                _draftAuto1 = false;
                _draftAuto2 = false;
                _customConfigsTextDirty = false;
                ScheduleConfigCombosRefresh();
            }
            MainWindow.Instance.Config.EnableCustomConfigs = tog.IsChecked.Value;
            if (tog.IsChecked != true)
            {
                ClearPerConfigAdapterMode(save: false);
                SyncPerConfigAdapterPanel();
            }
            else
            {
                RecalculateCustomConfigsDirty();
                var perTog = this.FindControl<global::Avalonia.Controls.Primitives.ToggleButton>("togPerConfigAdapter");
                if (perTog != null) perTog.IsEnabled = true;
                ApplyPerConfigAdapterVisibility();
                if (!_customConfigsDirty) SyncPerConfigAdapterPanel();
            }
            RecalculateCustomConfigsDirty();
            MainWindow.Instance.RequestConfigSave();
            NotifyCustomConfigsChanged(showSaveToast: false);
        }
    }

    private void NotifyCustomConfigsChanged(bool showSaveToast, bool allowRestart = true)
    {
        if (allowRestart && CrimsonX.Services.CustomConfigSelection.AnyTunnelRaw(MainWindow.Instance.Config))
            allowRestart = false;
        if (MainWindow.Instance.State.IsEngineRunning)
        {
            if (!allowRestart || MainWindow.Instance.Config.LastXrayMode == "VPN Mode")
            {
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
            }
            else
            {
                MainWindow.Instance.SmartRestartXray();
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastSaved, kind: ToastKind.Success);
            }
        }
        else if (showSaveToast)
        {
            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastSaved, kind: ToastKind.Success);
        }
    }

    private void btnCustomConfigsSubmit_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        => SubmitCustomConfigs();


    public void SubmitCustomConfigsFromQuickSettings()
    {
        SyncCustomConfigSwitchesFromConfig();
        BeginCustomConfigsSubmit(QuickSlotBoxKey(1), QuickSlotBoxKey(2), keepAdapterPicks: true);
    }

    private void BeginCustomConfigsSubmit(string key1, string key2, bool keepAdapterPicks)
        => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.custom-configs.submit",
            () => SubmitCustomConfigsAsync(key1, key2, keepAdapterPicks));

    private void SetCustomConfigSlotText(int slot, string text)
    {
        var combo = this.FindControl<global::Avalonia.Controls.ComboBox>(slot == 2 ? "cbCustomConfig2" : "cbCustomConfig1");
        if (combo != null) combo.Text = text;
    }

    public string ImportCustomConfig(int slot, string text)
    {
        SetCustomConfigSlotText(slot, text);
        if (slot == 2) btnCustomConfigImport2_Click(this, new global::Avalonia.Interactivity.RoutedEventArgs());
        else          btnCustomConfigImport1_Click(this, new global::Avalonia.Interactivity.RoutedEventArgs());
        var combo = this.FindControl<global::Avalonia.Controls.ComboBox>(slot == 2 ? "cbCustomConfig2" : "cbCustomConfig1");
        return combo?.Text ?? "";
    }

    public void PingCustomConfig(int slot, string text)
    {
        SetCustomConfigSlotText(slot, text);
        if (slot == 2) btnCustomConfigsPing2_Click(this, new global::Avalonia.Interactivity.RoutedEventArgs());
        else          btnCustomConfigsPing1_Click(this, new global::Avalonia.Interactivity.RoutedEventArgs());
    }

    public void SaveCustomConfig(int slot, string text)
    {
        SetCustomConfigSlotText(slot, text);
        if (slot == 2) btnCustomConfigsSave2_Click(this, new global::Avalonia.Interactivity.RoutedEventArgs());
        else          btnCustomConfigsSave1_Click(this, new global::Avalonia.Interactivity.RoutedEventArgs());
    }

    public void SubmitCustomConfigs() => BeginCustomConfigsSubmit(SlotBoxKey(1), SlotBoxKey(2), keepAdapterPicks: false);

    private async Task SubmitCustomConfigsAsync(string key1, string key2, bool keepAdapterPicks)
    {
        var main = MainWindow.Instance;
        var cfg = main.Config;
        bool tunnelBefore = CrimsonX.Services.CustomConfigSelection.AnyTunnelRaw(cfg);
        bool rejected1 = !await AcceptTypedConfigAsync(key1);
        bool rejected2 = !await AcceptTypedConfigAsync(key2);
        var togPerConfig = this.FindControl<global::Avalonia.Controls.Primitives.ToggleButton>("togPerConfigAdapter");

        ResolveCustomConfigSlots(key1, key2, rejected1, rejected2);
        CommitCustomConfigRawDraft();

        bool autoOrphan = CrimsonX.Services.CustomConfigSelection.AutoOrphan(cfg);
        if (autoOrphan) main?.ShowToast(CrimsonX.Localization.AppStrings.CustomAutoNeedsConfig, ToastKind.Error);
        bool perOn = togPerConfig?.IsChecked == true;
        bool perConfigReady = togPerConfig != null;
        bool hasEnabledConfig = CrimsonX.Services.CustomConfigSelection.AnySlotEnabled(cfg) && !autoOrphan;
        cfg.EnableCustomConfigs = hasEnabledConfig;
        bool perConfigWasOn = cfg.EnablePerConfigAdapters;
        bool perConfigNow = perConfigReady && perOn && hasEnabledConfig;
        bool restoredBinding = false;
        if (perConfigNow)
            EnterPerConfigMode(cfg);
        else if (perConfigReady && perConfigWasOn)
            restoredBinding = LeavePerConfigMode(cfg);
        else if (perConfigReady)
            cfg.EnablePerConfigAdapters = false;

        if (cfg.EnablePerConfigAdapters)
        {
            string pick1 = "";
            string pick2 = "";
            if (CrimsonX.Services.CustomConfigSelection.SlotEnabled(cfg, 1))
            {
                pick1 = StagedAdapterPick(1);
                if (pick1.Length == 0 && keepAdapterPicks) pick1 = PerConfigAdapterPick(cfg, 1);
            }
            if (CrimsonX.Services.CustomConfigSelection.SlotEnabled(cfg, 2))
            {
                pick2 = StagedAdapterPick(2);
                if (pick2.Length == 0 && keepAdapterPicks) pick2 = PerConfigAdapterPick(cfg, 2);
            }
            if (pick1.Length > 0 && string.Equals(pick1, pick2, StringComparison.Ordinal)) pick2 = "";
            StorePerConfigAdapterPick(cfg, 1, pick1);
            StorePerConfigAdapterPick(cfg, 2, pick2);
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                SyncAdapterBindingSwitchFromConfig();
                Host?.Advanced?.SyncLoadBalanceSwitchFromConfig();
            }
            finally { _isInitializingSettings = wasInit; }
            CollapseAdapterBindingPanel();
            Host?.Advanced?.CollapseLbPanel();
        }

        else if (restoredBinding)
        {
            SyncAdapterBindingSwitchFromConfig();
            Host?.Advanced?.SyncLoadBalanceSwitchFromConfig();
        }

        var tog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togCustomConfigs");
        if (tog != null && tog.IsChecked != hasEnabledConfig)
        {
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try { tog.IsChecked = hasEnabledConfig; }
            finally { _isInitializingSettings = wasInit; }
        }
        SyncCustomConfigSlotSwitches();
        SyncCustomConfigMasterSwitch();
        if (!hasEnabledConfig) ClearPerConfigAdapterMode(save: false);
        SyncPerConfigAdapterPanel();

        _customConfigDraftActive = false;
        _draftConfig1 = "";
        _draftConfig2 = "";
        _draftAuto1 = false;
        _draftAuto2 = false;
        _customConfigsTextDirty = false;
        _customConfigsDirty = false;
        ShowCustomConfigSlotsFromConfig();
        SetCustomConfigsExpanded(false, revertPending: false);
        UpdateCustomConfigsSubmitVisibility();
        ShowQuickSettingsConfigs();
        ScheduleConfigCombosRefresh();
        main.RequestConfigSave();
        bool tunnelAfter = CrimsonX.Services.CustomConfigSelection.AnyTunnelRaw(cfg);
        NotifyCustomConfigsChanged(showSaveToast: true, allowRestart: hasEnabledConfig && !(tunnelBefore || tunnelAfter));
    }

    private bool _isPinging1 = false;
    private bool _isPinging2 = false;

    private static string ReasonOf(CrimsonX.Services.ConfigTestResult res) =>
        res != null && res.Reason.Length > 0
            ? " " + CrimsonX.Localization.AppStrings.InvalidConfigReason + res.Reason
            : "";

    private async void btnCustomConfigsPing1_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_isPinging1) return;
            _isPinging1 = true;
            var btn = sender as global::Avalonia.Controls.Button;
            if (btn != null) btn.IsEnabled = false;
            ResolveCustomConfigSlots();
            long ping1 = -1;
            bool timedOut1 = false;
            CrimsonX.Services.ConfigTestResult res1 = null;
            using var cts1 = new System.Threading.CancellationTokenSource(15000);
            var ct = cts1.Token;
            string raw1 = GetConfigRaw(MainWindow.Instance.Config, 1);
            if (!string.IsNullOrWhiteSpace(raw1))
            {
                var adapter1 = CrimsonX.Services.XrayConfigWriter.CustomConfigAdapter(MainWindow.Instance.Config, 1);
                res1 = await CrimsonX.Services.CustomConfigPinger.ProbeAsync(
                    raw1, MainWindow.Instance.Config, adapter1.Name, adapter1.Ip, ct);
                if (res1 != null && res1.Success) ping1 = res1.Ping;
                else timedOut1 = res1 != null && res1.TimedOut;
            }
            if (btn != null) btn.IsEnabled = true;
            bool measured1 = res1 != null && res1.Measured;
            string msg = measured1 ? res1.Text("Config 1")
                       : timedOut1 ? CrimsonX.Localization.AppStrings.CustomProxyNoResponse
                       : CrimsonX.Localization.AppStrings.InvalidConfig + ReasonOf(res1);
            MainWindow.Instance.ShowToast(msg, measured1 ? ToastKind.Success : ToastKind.Error);
            _isPinging1 = false;
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            _isPinging1 = false;
            if (sender is global::Avalonia.Controls.Button b) b.IsEnabled = true;
        }
    }

    private async void btnCustomConfigsPing2_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (_isPinging2) return;
            _isPinging2 = true;
            var btn = sender as global::Avalonia.Controls.Button;
            if (btn != null) btn.IsEnabled = false;
            ResolveCustomConfigSlots();
            long ping2 = -1;
            bool timedOut2 = false;
            CrimsonX.Services.ConfigTestResult res2 = null;
            using var cts2 = new System.Threading.CancellationTokenSource(15000);
            var ct = cts2.Token;
            string raw2 = GetConfigRaw(MainWindow.Instance.Config, 2);
            if (!string.IsNullOrWhiteSpace(raw2))
            {
                var adapter2 = CrimsonX.Services.XrayConfigWriter.CustomConfigAdapter(MainWindow.Instance.Config, 2);
                res2 = await CrimsonX.Services.CustomConfigPinger.ProbeAsync(
                    raw2, MainWindow.Instance.Config, adapter2.Name, adapter2.Ip, ct);
                if (res2 != null && res2.Success) ping2 = res2.Ping;
                else timedOut2 = res2 != null && res2.TimedOut;
            }
            if (btn != null) btn.IsEnabled = true;
            bool measured2 = res2 != null && res2.Measured;
            string msg = measured2 ? res2.Text("Config 2")
                       : timedOut2 ? CrimsonX.Localization.AppStrings.CustomProxyNoResponse
                       : CrimsonX.Localization.AppStrings.InvalidConfig + ReasonOf(res2);
            MainWindow.Instance.ShowToast(msg, measured2 ? ToastKind.Success : ToastKind.Error);
            _isPinging2 = false;
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            _isPinging2 = false;
            if (sender is global::Avalonia.Controls.Button b) b.IsEnabled = true;
        }
    }

        // ── Adapter Binding Panel ──

        private void btnAdapterBindingToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var src = e.Source as global::Avalonia.Controls.Control;
        while (src != null)
        {
            if (src.Name == "togAdapterBinding") return;
            src = src.Parent as global::Avalonia.Controls.Control;
        }
        var pan = this.FindControl<global::Avalonia.Controls.Border>("panAdapterBinding");
        var ico = this.FindControl<global::Avalonia.Controls.PathIcon>("icoAdapterBindingExpander");
        var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panAdapterBindingToggle");
        var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnAdapterBindingToggle");
        if (pan != null)
        {
            if (pan.MaxHeight == 0)
            {
                pan.MaxHeight = 200;
                pan.Opacity = 1;
                if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(180);
                if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
                if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
                var cmb = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbAdapters");
                if (cmb != null && cmb.Items.Count == 0)
                {
                    btnScanAdapters_Click(null, null);
                }
            }
            else
            {
                pan.MaxHeight = 0;
                pan.Opacity = 0;
                if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(0);
                if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
                if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
            }
        }
    }

        private void btnDnsToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var src = e.Source as global::Avalonia.Controls.Control;
        while (src != null)
        {
            if (src.Name == "togDnsSettings" || src.Name == "togSysDns")
                return;
            src = src.Parent as global::Avalonia.Controls.Control;
        }
        var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panDnsToggle");
        var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnDnsToggle");
        var pan       = this.FindControl<global::Avalonia.Controls.Border>("panDnsSettings");
        var ico       = this.FindControl<global::Avalonia.Controls.PathIcon>("icoDnsExpander");
        var cmbDohUrl = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbDohUrl");
        if (pan != null && ico != null && cmbDohUrl != null)
        {
            if (pan.MaxHeight == 0)
            {
                cmbDohUrl.Text = MainWindow.Instance.Config.UpstreamDohUrl;
                var txtPrimary   = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsPrimary");
                var txtSecondary = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsSecondary");
                if (txtPrimary   != null) txtPrimary.Text   = MainWindow.Instance.Config.SystemDnsPrimary;
                if (txtSecondary != null) txtSecondary.Text = MainWindow.Instance.Config.SystemDnsSecondary;
                pan.MaxHeight = 340;
                pan.Opacity   = 1;
                var transform = new global::Avalonia.Media.RotateTransform(180);
                ico.RenderTransform = transform;
                if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
                if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
            }
            else
            {
                pan.MaxHeight = 0;
                pan.Opacity   = 0;
                var transform = new global::Avalonia.Media.RotateTransform(0);
                ico.RenderTransform = transform;
                if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
                if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
            }
        }
    }

    private void btnDohSave_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var cmbDohUrl = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbDohUrl");
        var tog       = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togDnsSettings");
        if (cmbDohUrl != null && tog != null)
        {
            var url = cmbDohUrl.Text?.Trim() ?? "";
            MainWindow.Instance.Config.UpstreamDohUrl    = url;
            MainWindow.Instance.Config.EnableUpstreamDoh = true;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                tog.IsChecked = true;
            });
            MainWindow.Instance.RequestConfigSave();
            if (MainWindow.Instance.State.IsEngineRunning) MainWindow.Instance.SmartRestartXray();
        }
    }

        private void CollapseAdapterBindingPanel()
        {
            var pan = this.FindControl<global::Avalonia.Controls.Border>("panAdapterBinding");
            var ico = this.FindControl<global::Avalonia.Controls.PathIcon>("icoAdapterBindingExpander");
            var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panAdapterBindingToggle");
            var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnAdapterBindingToggle");
            if (pan != null)
            {
                pan.MaxHeight = 0;
                pan.Opacity   = 0;
            }
            if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(0);
            if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
        }

        private void btnSysDnsSave_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var txtPrimary   = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsPrimary");
        var txtSecondary = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsSecondary");
        var tog          = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togSysDns");
        var primary   = txtPrimary?.Text?.Trim()   ?? "";
        var secondary = txtSecondary?.Text?.Trim() ?? "";
        if (!CrimsonX.Services.DnsService.IsValidIpv4(primary))
        {
            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastInvalidDnsPrimary, ToastKind.Error);
            return;
        }
        if (!string.IsNullOrWhiteSpace(secondary) && !CrimsonX.Services.DnsService.IsValidIpv4(secondary))
        {
            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastInvalidDnsSecondary, ToastKind.Error);
            return;
        }
        MainWindow.Instance.Config.SystemDnsPrimary   = primary;
        MainWindow.Instance.Config.SystemDnsSecondary = secondary;
        MainWindow.Instance.Config.EnableSystemDns    = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => {
            if (tog != null) tog.IsChecked = true;
        });
        MainWindow.Instance.RequestConfigSave();
        if (MainWindow.Instance.State.IsEngineRunning)
            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
    }

        // ── Custom exit node: label, apply, validate, pool storage ──────────────────────────────

        // ── Custom exit node: presentation (the shared ConfigBoxPresenter) ───────────────────

        internal const string ExitNodeBoxKey = "exit-node";
        internal const string CustomConfigSlot1Key = "custom-config-1";
        internal const string CustomConfigSlot2Key = "custom-config-2";
        internal const string SavedConfigImportKey = "saved-config-import";

        internal static string SlotBoxKey(int slot) => slot == 2 ? CustomConfigSlot2Key : CustomConfigSlot1Key;

        internal const string QuickConfigSlot1Key = "quick-custom-config-1";
        internal const string QuickConfigSlot2Key = "quick-custom-config-2";

        internal static string QuickSlotBoxKey(int slot) => slot == 2 ? QuickConfigSlot2Key : QuickConfigSlot1Key;

        private ConfigBoxPresenter? _configBoxes;

        internal ConfigBoxPresenter ConfigBoxes
            => _configBoxes ??= new ConfigBoxPresenter(ReadConfigBoxRaw, WriteConfigBoxRaw, ConfigBoxTitle);

        private string ReadConfigBoxRaw(string key)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return "";
            return key switch
            {
                ExitNodeBoxKey       => cfg.V2rayChainJson ?? "",
                CustomConfigSlot1Key => _customConfigDraftActive ? _draftConfig1 : cfg.CustomConfig1 ?? "",
                CustomConfigSlot2Key => _customConfigDraftActive ? _draftConfig2 : cfg.CustomConfig2 ?? "",
                QuickConfigSlot1Key  => _customConfigDraftActive ? _draftConfig1 : cfg.CustomConfig1 ?? "",
                QuickConfigSlot2Key  => _customConfigDraftActive ? _draftConfig2 : cfg.CustomConfig2 ?? "",
                _                    => ""
            };
        }

        private void WriteConfigBoxRaw(string key, string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            switch (key)
            {
                case ExitNodeBoxKey:
                    cfg.V2rayChainJson = raw;
                    break;
                case CustomConfigSlot1Key:
                case QuickConfigSlot1Key:
                    if (_customConfigDraftActive) _draftConfig1 = raw ?? "";
                    else cfg.CustomConfig1 = raw;
                    break;
                case CustomConfigSlot2Key:
                case QuickConfigSlot2Key:
                    if (_customConfigDraftActive) _draftConfig2 = raw ?? "";
                    else cfg.CustomConfig2 = raw;
                    break;
            }
        }

        internal static string ConfigBoxTitle(string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg != null)
            {
                string stored = CrimsonX.Services.AppCustomConfigStore.LabelFor(cfg, raw);
                if (stored.Length > 0 && !string.Equals(stored, raw, StringComparison.Ordinal)) return stored;
            }
            return CrimsonX.Services.ConfigConverter.LabelFor(raw);
        }

        private void ShowExitNodeRaw(string raw) => ConfigBoxes.Show(ExitNodeBoxKey, raw);

        private static void ApplyExitNodeChange() => MainWindow.Instance?.SmartRestartXray();

        private void StoreExitNodeInPool(CrimsonX.Models.AppConfig cfg, string raw)
        {
            try
            {
                switch (CrimsonX.Services.AppCustomConfigStore.Store(cfg, raw, out string label))
                {
                    case CrimsonX.Services.CustomConfigSaveResult.Saved:
                    case CrimsonX.Services.CustomConfigSaveResult.Updated:
                        MainWindow.Instance?.ShowToast($"{CrimsonX.Localization.AppStrings.ToastCustomProxySaved}: {label}", ToastKind.Success);
                        RefreshSavedConfigs();
                        RefreshConfigCombos();
                        break;
                    case CrimsonX.Services.CustomConfigSaveResult.PoolFull:
                        MainWindow.Instance?.ShowToast(CrimsonX.Localization.AppStrings.ToastCustomProxyPoolFull, ToastKind.Error);
                        break;
                }
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        private static async Task<bool> ValidateTunnelExitNodeAsync(CrimsonX.Services.TunnelParseResult tunnel)
        {
            if (tunnel != null && tunnel.RequiresAwg)
            {
                CrimsonX.Services.SimpleLogger.Log("[ExitNode] An AmneziaWG config cannot be used as the exit node.");
                MainWindow.Instance?.ShowToast(CrimsonX.Localization.AppStrings.ToastNotSupportedPrefix + CrimsonX.Localization.AppStrings.PaneExitNode, ToastKind.Error);
                return false;
            }
            if (tunnel != null && tunnel.RequiresIpsec)
            {
                CrimsonX.Services.SimpleLogger.Log("[ExitNode] An IKEv2 config cannot be used as the exit node.");
                MainWindow.Instance?.ShowToast(CrimsonX.Localization.AppStrings.ToastNotSupportedPrefix + CrimsonX.Localization.AppStrings.PaneExitNode, ToastKind.Error);
                return false;
            }
            if (!await CrimsonX.Services.TunnelCredentialResolver.ApplyAsync(tunnel))
            {
                MainWindow.Instance?.ShowToast(CrimsonX.Localization.AppStrings.ToastTunnelNeedsCredentials, ToastKind.Error);
                return false;
            }
            return true;
        }

        private async Task<bool> ApplyExitNodeRawAsync(string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null || string.IsNullOrWhiteSpace(raw)) return false;
            raw = raw.Trim();
            _exitNodeNoneSelected = false;
            if (CrimsonX.Services.TunnelConfigParser.TryParse(raw, out var tunnel) && tunnel.Success)
            {
                if (!await ValidateTunnelExitNodeAsync(tunnel))
                {
                    cfg.V2rayChainJson   = raw;
                    cfg.EnableV2rayChain = false;
                    cfg.ExitNodeSource = "CUSTOM";
                    cfg.ExitNodeCustomJson = raw;
                    cfg.ExitNodeCustomEnabled = false;
                    var authTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togXrayExitNode");
                    if (authTog != null) authTog.IsChecked = false;
                    ShowExitNodeRaw(raw);
                    MainWindow.Instance?.RequestConfigSave();
                    CrimsonX.Services.SimpleLogger.Log("[ExitNode] Saved without credentials; the exit node stays off until they are provided.");
                    return true;
                }
            }
            else
            {
                bool singboxExit = CrimsonX.Services.ExitNodeChain.IsPlainTcpVless(raw);
                var verdict = await CrimsonX.Services.ConfigIntake.AcceptAsync(
                    raw, cfg,
                    singboxExit ? CrimsonX.Services.ConfigTarget.Singbox : CrimsonX.Services.ConfigTarget.Xray,
                    CrimsonX.Localization.AppStrings.PaneExitNode, exitNode: true);
                if (!verdict.Accepted)
                {
                    MainWindow.Instance?.ShowToast(verdict.Toast, ToastKind.Error);
                    return false;
                }
                if (verdict.Toast.Length > 0) MainWindow.Instance?.ShowToast(verdict.Toast, ToastKind.Error);
                raw = verdict.Raw;
                if (singboxExit)
                    CrimsonX.Services.SimpleLogger.Log("[ExitNode] A plain-TCP vless exit node is carried by sing-box, not xray.");
            }
            cfg.V2rayChainJson   = raw;
            cfg.EnableV2rayChain = true;
            cfg.ExitNodeSource = "CUSTOM";
            cfg.ExitNodeCustomJson = raw;
            cfg.ExitNodeCustomEnabled = true;
            cfg.ExitNodeSuspended = false;
            cfg.ExitNodeAuto = false;
            var tog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togXrayExitNode");
            if (tog != null) tog.IsChecked = true;
            ShowExitNodeRaw(raw);
            MainWindow.Instance?.RequestConfigSave();
            ApplyExitNodeChange();
            return true;
        }

        private void XrayExitNode_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings || _suppressConfigComboSync || ConfigBoxes.Suppressed) return;
            if (sender is not global::Avalonia.Controls.ComboBox cb) return;
            if (cb.SelectedIndex == 0)
            {
                _exitNodeNoneSelected = true;
                MarkExitNodeDirty();
                return;
            }
            if (cb.SelectedIndex <= 0) return;
            int index = cb.SelectedIndex - 1;
            if (index >= _configComboEntries.Count) return;
            _exitNodeNoneSelected = false;
            MarkExitNodeDirty();
        }

        private void btnXrayExitImport_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.exit-node.import", () => ExitNodeImportAsync());

        private async Task ExitNodeImportAsync()
        {
            string text = await PickConfigFileTextAsync();
            if (text.Length > 0 && await ApplyExitNodeRawAsync(text))
            {
                _exitNodeDirty = false;
                UpdateExitNodeSubmitVisibility();
            }
        }

        private bool _isPingingExitNode;

        private async void btnXrayExitPing_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_isPingingExitNode) return;
            var cfg = MainWindow.Instance?.Config;
            var btn = sender as global::Avalonia.Controls.Button;
            if (cfg == null) return;
            string raw = VisibleExitNodeRaw(cfg);
            if (raw.Length == 0) return;
            _isPingingExitNode = true;
            if (btn != null) btn.IsEnabled = false;
            try
            {
                var adapter = CrimsonX.Services.XrayConfigWriter.ProbeAdapter(cfg);
                var result = await CrimsonX.Services.CustomConfigPinger.ProbeAsync(
                    raw, cfg, adapter.Name, adapter.Ip, CancellationToken.None, useConfiguredAdapter: false);
                bool measured = result != null && result.Measured;
                string msg = measured ? result.Text(CrimsonX.Localization.AppStrings.ExitNodeCustom)
                           : result != null && result.TimedOut ? CrimsonX.Localization.AppStrings.CustomProxyNoResponse
                           : CrimsonX.Localization.AppStrings.InvalidConfig;
                MainWindow.Instance?.ShowToast(msg, measured ? ToastKind.Success : ToastKind.Error);
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
                MainWindow.Instance?.ShowToast(CrimsonX.Localization.AppStrings.InvalidConfig, ToastKind.Error);
            }
            finally
            {
                if (btn != null) btn.IsEnabled = true;
                _isPingingExitNode = false;
            }
        }

        // ── Custom Xray Exit Node Panel ──

        private void btnXrayCancel_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
            => CollapseExitNodePane();

        private void CollapseExitNodePane(bool discardPending = true)
        {
            var pan = this.FindControl<global::Avalonia.Controls.Border>("panXrayExitNode");
            var ico = this.FindControl<global::Avalonia.Controls.PathIcon>("icoXrayExitNodeExpander");
            var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panXrayExitNodeToggle");
            var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnXrayExitNodeToggle");
            _exitNodeExpanded = false;
            if (pan != null)
            {
                pan.MaxHeight = 0;
                pan.Opacity = 0;
            }
            if (ico != null)
                ico.RenderTransform = new global::Avalonia.Media.RotateTransform(0);
            if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
            if (discardPending && _exitNodeDirty) DiscardPendingExitNodeEdit();
            UpdateExitNodeSubmitVisibility();
        }

    private void btnXrayExitNodeToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var src = e.Source as global::Avalonia.Controls.Control;
        while (src != null)
        {
            if (src.Name == "togXrayExitNode")
                return;
            src = src.Parent as global::Avalonia.Controls.Control;
        }
        var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panXrayExitNodeToggle");
        var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnXrayExitNodeToggle");
        var pan = this.FindControl<global::Avalonia.Controls.Border>("panXrayExitNode");
        var ico = this.FindControl<global::Avalonia.Controls.PathIcon>("icoXrayExitNodeExpander");
        var tog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togXrayExitNode");
        if (pan != null && ico != null && tog != null)
        {
            bool expanding = !_exitNodeExpanded;
            _exitNodeExpanded = expanding;
            if (expanding)
            {
                if (!_exitNodeDirty) ShowExitNodeRaw(MainWindow.Instance.Config.V2rayChainJson);
                bool wasInit = _isInitializingSettings;
                _isInitializingSettings = true;
                try
                {
                    var cfg = MainWindow.Instance.Config;
                    bool protonOn = string.Equals(cfg.ExitNodeSource, "PROTON", StringComparison.OrdinalIgnoreCase)
                                    && !cfg.ExitNodeAuto;
                    tog.IsChecked = cfg.EnableV2rayChain || protonOn;
                }
                finally { _isInitializingSettings = wasInit; }
                _ = EnsureProtonLocationsAsync();
                pan.MaxHeight = 200;
                pan.Opacity = 1;
                var transform = new global::Avalonia.Media.RotateTransform(180);
                ico.RenderTransform = transform;
                if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
                if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
            }
            else
            {
                pan.MaxHeight = 0;
                pan.Opacity = 0;
                var transform = new global::Avalonia.Media.RotateTransform(0);
                ico.RenderTransform = transform;
                if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
                if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
                if (_exitNodeDirty) DiscardPendingExitNodeEdit();
            }
        }
        UpdateExitNodeSubmitVisibility();
    }

    private void btnXraySave_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.exit-node.save", () => XraySaveAsync(sender, e));

    private async Task XraySaveAsync(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var tog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togXrayExitNode");
        if (MainWindow.Instance.Config != null && tog != null)
        {
            var text = VisibleExitNodeRaw(MainWindow.Instance.Config);
            if (string.IsNullOrWhiteSpace(text))
            {
                ClearCustomExitNode();
                return;
            }
            if (CrimsonX.Services.TunnelConfigParser.TryParse(text, out var exitTunnel) && exitTunnel.Success)
            {
                if (await ValidateTunnelExitNodeAsync(exitTunnel))
                {
                    MainWindow.Instance.Config.V2rayChainJson   = text;
                    MainWindow.Instance.Config.EnableV2rayChain = true;
                    MainWindow.Instance.Config.ExitNodeSource = "CUSTOM";
                    MainWindow.Instance.Config.ExitNodeCustomJson = text;
                    MainWindow.Instance.Config.ExitNodeCustomEnabled = true;
                    MainWindow.Instance.Config.ExitNodeSuspended = false;
                    MainWindow.Instance.Config.ExitNodeAuto = false;
                    if (tog != null) tog.IsChecked = true;
                    CrimsonX.Services.ConfigService.Save(MainWindow.Instance.Config, MainWindow.Instance.State, MainWindow.Instance.Config.CfgFile);
                    StoreExitNodeInPool(MainWindow.Instance.Config, text);
                    ShowExitNodeRaw(text);
                    _exitNodeDirty = false;
                }
                btnXrayCancel_Click(sender, e);
                return;
            }
            if (CrimsonX.Services.ExitNodeChain.IsPlainTcpVless(text))
            {
                var verdict = await CrimsonX.Services.ConfigIntake.AcceptAsync(
                    text, MainWindow.Instance.Config,
                    CrimsonX.Services.ConfigTarget.Singbox,
                    CrimsonX.Localization.AppStrings.PaneExitNode);
                if (!verdict.Accepted)
                {
                    MainWindow.Instance.ShowToast(verdict.Toast, ToastKind.Error);
                    return;
                }
                if (verdict.Toast.Length > 0) MainWindow.Instance.ShowToast(verdict.Toast, ToastKind.Error);
                text = verdict.Raw;
                CrimsonX.Services.SimpleLogger.Log("[ExitNode] A plain-TCP vless exit node is carried by sing-box, not xray.");
                MainWindow.Instance.Config.V2rayChainJson   = text;
                MainWindow.Instance.Config.EnableV2rayChain = true;
                MainWindow.Instance.Config.ExitNodeSource = "CUSTOM";
                MainWindow.Instance.Config.ExitNodeCustomJson = text;
                MainWindow.Instance.Config.ExitNodeCustomEnabled = true;
                MainWindow.Instance.Config.ExitNodeSuspended = false;
                MainWindow.Instance.Config.ExitNodeAuto = false;
                StoreExitNodeInPool(MainWindow.Instance.Config, text);
                ShowExitNodeRaw(text);
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                    tog.IsChecked = true;
                });
                CrimsonX.Services.ConfigService.Save(MainWindow.Instance.Config, MainWindow.Instance.State, MainWindow.Instance.Config.CfgFile);
                _exitNodeDirty = false;
                btnXrayCancel_Click(sender, e);
                return;
            }
            try
            {
                if (!CrimsonX.Services.ConfigConverter.TryXrayOutbound(text, out _, out _, out string resolveError))
                {
                    MainWindow.Instance.ShowToast(resolveError.Length > 0 ? resolveError : CrimsonX.Localization.AppStrings.ToastConfigUnreadable, ToastKind.Error);
                    return;
                }
                string xrayError = await CrimsonX.Services.XrayConfigValidator.CheckAsync(MainWindow.Instance.Config, text);
                if (xrayError.Length > 0)
                {
                    string shortError = CrimsonX.Services.ConfigValidator.ShortReason(xrayError);
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastXrayRejected + shortError, ToastKind.Error);
                    return;
                }
                MainWindow.Instance.Config.V2rayChainJson = text;
                MainWindow.Instance.Config.EnableV2rayChain = true;
                MainWindow.Instance.Config.ExitNodeSource = "CUSTOM";
                MainWindow.Instance.Config.ExitNodeCustomJson = text;
                MainWindow.Instance.Config.ExitNodeCustomEnabled = true;
                MainWindow.Instance.Config.ExitNodeSuspended = false;
                MainWindow.Instance.Config.ExitNodeAuto = false;
                StoreExitNodeInPool(MainWindow.Instance.Config, text);
                ShowExitNodeRaw(text);
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                    tog.IsChecked = true;
                });
                CrimsonX.Services.ConfigService.Save(MainWindow.Instance.Config, MainWindow.Instance.State, MainWindow.Instance.Config.CfgFile);
                _exitNodeDirty = false;
                btnXrayCancel_Click(sender, e);
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastXrayRejected + " " + ex.Message, ToastKind.Error);
            }
        }
    }

    private void togDnsSettings_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isInitializingSettings) return;
        var tog = sender as global::Avalonia.Controls.ToggleSwitch;
        if (tog == null) return;
        if (tog.IsChecked == true)
        {
            var cmbDohUrl = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbDohUrl");
            var liveUrl   = cmbDohUrl?.Text?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(liveUrl))
                MainWindow.Instance.Config.UpstreamDohUrl = liveUrl;
            if (string.IsNullOrWhiteSpace(MainWindow.Instance.Config.UpstreamDohUrl))
            {
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                return;
            }
            MainWindow.Instance.Config.EnableUpstreamDoh = true;
            MainWindow.Instance.RequestConfigSave();
            if (MainWindow.Instance.State.IsEngineRunning) MainWindow.Instance.SmartRestartXray();
        }
        else
        {
            if (MainWindow.Instance.Config.EnableUpstreamDoh)
            {
                MainWindow.Instance.Config.EnableUpstreamDoh = false;
                MainWindow.Instance.RequestConfigSave();
                if (MainWindow.Instance.State.IsEngineRunning) MainWindow.Instance.SmartRestartXray();
            }
        }
    }

    private void togSysDns_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isInitializingSettings) return;
        var tog = sender as global::Avalonia.Controls.ToggleSwitch;
        if (tog == null) return;
        if (tog.IsChecked == true)
        {
            var txtPrimary   = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsPrimary");
            var txtSecondary = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsSecondary");
            var livePrimary   = txtPrimary?.Text?.Trim()   ?? "";
            var liveSecondary = txtSecondary?.Text?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(livePrimary))
            {
                if (!CrimsonX.Services.DnsService.IsValidIpv4(livePrimary))
                {
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastInvalidDnsPrimary, ToastKind.Error);
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                    return;
                }
                if (!string.IsNullOrWhiteSpace(liveSecondary) && !CrimsonX.Services.DnsService.IsValidIpv4(liveSecondary))
                {
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastInvalidDnsSecondary, ToastKind.Error);
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                    return;
                }
                MainWindow.Instance.Config.SystemDnsPrimary   = livePrimary;
                MainWindow.Instance.Config.SystemDnsSecondary = liveSecondary;
            }
            if (string.IsNullOrWhiteSpace(MainWindow.Instance.Config.SystemDnsPrimary))
            {
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                return;
            }
            MainWindow.Instance.Config.EnableSystemDns = true;
            MainWindow.Instance.RequestConfigSave();
            if (MainWindow.Instance.State.IsEngineRunning)
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
        }
        else
        {
            if (MainWindow.Instance.Config.EnableSystemDns)
            {
                MainWindow.Instance.Config.EnableSystemDns = false;
                MainWindow.Instance.RequestConfigSave();
                if (MainWindow.Instance.State.IsEngineRunning)
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
            }
        }
    }

        private void togXrayExitNode_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isInitializingSettings) return;
        bool hadPending = _exitNodeDirty;
        _exitNodeDirty = false;
        var tog = sender as global::Avalonia.Controls.ToggleSwitch;
        if (tog != null)
        {
            if (tog.IsChecked == true)
            {
                var cfg = MainWindow.Instance.Config;
                bool customSource = string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase);
                if (customSource && string.IsNullOrWhiteSpace(cfg.V2rayChainJson))
                {
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() => tog.IsChecked = false);
                    var panXrayExitNode = this.FindControl<global::Avalonia.Controls.Border>("panXrayExitNode");
                    var icoXrayExitNodeExpander = this.FindControl<global::Avalonia.Controls.PathIcon>("icoXrayExitNodeExpander");
                    if (panXrayExitNode != null && panXrayExitNode.MaxHeight == 0)
                    {
                        _exitNodeExpanded = true;
                        panXrayExitNode.MaxHeight = 500;
                        panXrayExitNode.Opacity = 1;
                        if (icoXrayExitNodeExpander != null)
                            icoXrayExitNodeExpander.RenderTransform = new global::Avalonia.Media.RotateTransform(180);
                        var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panXrayExitNodeToggle");
                        var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnXrayExitNodeToggle");
                        if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
                        if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
                    }
                    if (hadPending) DiscardPendingExitNodeEdit();
                    UpdateExitNodeSubmitVisibility();
                    return;
                }
                else
                {
                    cfg.EnableV2rayChain = true;
                    cfg.ExitNodeSuspended = false;
                    cfg.ExitNodeAuto = false;
                    MainWindow.Instance.RequestConfigSave();
                    if (MainWindow.Instance.State.IsEngineRunning) MainWindow.Instance.SmartRestartXray();
                }
            }
            else
            {
                MainWindow.Instance.Config.ExitNodeSuspended = false;
                MainWindow.Instance.Config.ExitNodeAuto = true;
                if (MainWindow.Instance.Config.EnableV2rayChain)
                {
                    MainWindow.Instance.Config.EnableV2rayChain = false;
                    MainWindow.Instance.RequestConfigSave();
                    if (MainWindow.Instance.State.IsEngineRunning) MainWindow.Instance.SmartRestartXray();
                }
                else
                {
                    MainWindow.Instance.RequestConfigSave();
                }
            }
        }
        if (hadPending) DiscardPendingExitNodeEdit();
        UpdateExitNodeSubmitVisibility();
    }

    private void DiscardPendingExitNodeEdit()
    {
        var cfg = MainWindow.Instance?.Config;
        _exitNodeDirty = false;
        _exitNodeNoneSelected = false;
        if (cfg != null)
        {
            string raw = string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase)
                ? cfg.V2rayChainJson ?? ""
                : cfg.ExitNodeCustomJson ?? "";
            ShowExitNodeRaw(raw);
        }
        RefreshExitNodePane();
        UpdateExitNodeSubmitVisibility();
    }

    private void cmbAdapters_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
    {
        var cmb = sender as global::Avalonia.Controls.ComboBox;
        if (cmb != null && cmb.SelectedItem is string selectedText && !string.IsNullOrWhiteSpace(selectedText))
        {
            var parts = selectedText.Split(new[] { " - " }, StringSplitOptions.None);
            if (parts.Length >= 2)
            {
                var newIp   = parts[parts.Length - 1];
                var newName = string.Join(" - ", parts, 0, parts.Length - 1);
                bool changed = newIp != MainWindow.Instance.Config.SelectedAdapterIp;
                MainWindow.Instance.Config.SelectedAdapterName = newName;
                MainWindow.Instance.Config.SelectedAdapterIp = newIp;
                MainWindow.Instance.RequestConfigSave();
                if (changed && MainWindow.Instance.Config.EnableAdapterBinding && MainWindow.Instance.State.IsEngineRunning)
                {
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                }
            }
        }
    }

        private void SectionToggle_Click(object? sender, RoutedEventArgs e) => ToggleSection();

        internal void SyncFromConfig()
        {
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                var _cfg = MainWindow.Instance.Config;
                var togDnsSettings = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togDnsSettings");
                if (togDnsSettings != null) togDnsSettings.IsChecked = _cfg.EnableUpstreamDoh;
                var cmbDohUrl = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbDohUrl");
                if (cmbDohUrl != null) cmbDohUrl.Text = _cfg.UpstreamDohUrl;
                var togSysDns = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togSysDns");
                if (togSysDns != null) togSysDns.IsChecked = _cfg.EnableSystemDns;
                var txtSysDnsPrimary = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsPrimary");
                if (txtSysDnsPrimary != null) txtSysDnsPrimary.Text = _cfg.SystemDnsPrimary;
                var txtSysDnsSecondary = this.FindControl<global::Avalonia.Controls.TextBox>("txtSysDnsSecondary");
                if (txtSysDnsSecondary != null) txtSysDnsSecondary.Text = _cfg.SystemDnsSecondary;
                var togCustomConfigs = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togCustomConfigs");
                if (togCustomConfigs != null) togCustomConfigs.IsChecked = _cfg.EnableCustomConfigs;
                var cbCustomConfig1 = this.FindControl<global::Avalonia.Controls.ComboBox>("cbCustomConfig1");
                if (cbCustomConfig1 != null && !_customConfigDraftActive) cbCustomConfig1.Text = _cfg.CustomConfig1;
                var cbCustomConfig2 = this.FindControl<global::Avalonia.Controls.ComboBox>("cbCustomConfig2");
                if (cbCustomConfig2 != null && !_customConfigDraftActive) cbCustomConfig2.Text = _cfg.CustomConfig2;
                SyncCustomConfigSlotSwitches();
                SyncCustomConfigMasterSwitch();
                RefreshConfigCombos();
                if (!_customConfigsDirty) SyncPerConfigAdapterPanel();
                var togXrayExitNode = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togXrayExitNode");
                bool protonExitOn = string.Equals(_cfg.ExitNodeSource, "PROTON", StringComparison.OrdinalIgnoreCase) && !_cfg.ExitNodeAuto;
                if (togXrayExitNode != null) togXrayExitNode.IsChecked = (_cfg.EnableV2rayChain || protonExitOn) && !_cfg.ExitNodeAuto;
                RefreshExitNodePane();
                var togAdapterBinding = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togAdapterBinding");
                if (togAdapterBinding != null) togAdapterBinding.IsChecked = _cfg.EnableAdapterBinding;
                ApplyConnectionModeUI(_cfg.LastXrayMode);
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
            UpdateCustomConfigsSubmitVisibility();
            UpdateExitNodeSubmitVisibility();
        }

        internal void ResetInitialSyncState()
        {
            _customConfigsDirty = false;
            _customConfigsTextDirty = false;
            _customConfigDraftActive = false;
            _draftConfig1 = "";
            _draftConfig2 = "";
            _exitNodeDirty = false;
            _exitNodeNoneSelected = false;
            _customConfigsExpanded = false;
            _exitNodeExpanded = false;
        }

        internal void RefreshOnShow()
        {
            RefreshExitNodePane();
            if (SavedConfigsExpanded()) RefreshSavedConfigs();
            if (SubscriptionsExpanded())
            {
                _subscriptionsLoaded = false;
                RefreshSubscriptions();
            }
        }

        internal void ApplyLanguage()
        {
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            Button? B(string name)    => this.FindControl<Button>(name);
            CrimsonX.Localization.AppStrings.Apply(F("lblCustomConfigsTitle"), CrimsonX.Localization.AppStrings.CustomConfigsTitle);
            ApplySavedConfigsLanguage();
            ApplySubscriptionsLanguage();
            ApplyPerConfigAdapterLanguage();
            ApplyCustomConfigTitles();
            ShowQuickSettingsConfigs();
            CrimsonX.Localization.AppStrings.Apply(F("lblCustomConfig1Title"), CrimsonX.Localization.AppStrings.CustomConfigSlotTitle(1));
            CrimsonX.Localization.AppStrings.Apply(F("lblCustomConfig2Title"), CrimsonX.Localization.AppStrings.CustomConfigSlotTitle(2));
            CrimsonX.Localization.AppStrings.Apply(F("lblCustomConfig1ConfigRow"), CrimsonX.Localization.AppStrings.ConfigBadge);
            CrimsonX.Localization.AppStrings.Apply(F("lblCustomConfig2ConfigRow"), CrimsonX.Localization.AppStrings.ConfigBadge);
            foreach (var name in new[] { "btnCustomConfigsPing1", "btnCustomConfigsPing2", "btnXrayExitPing" })
                CrimsonX.Localization.AppStrings.ApplyToolTip(B(name), CrimsonX.Localization.AppStrings.PingBtn);
            foreach (var name in new[] { "btnCustomConfigsSave1", "btnCustomConfigsSave2" })
                CrimsonX.Localization.AppStrings.ApplyToolTip(B(name), CrimsonX.Localization.AppStrings.SaveToPoolTooltip);
            foreach (var name in new[] { "btnCustomConfigBuild1", "btnCustomConfigBuild2", "btnXrayExitBuild" })
                CrimsonX.Localization.AppStrings.ApplyToolTip(B(name), CrimsonX.Localization.AppStrings.BuilderNewTooltip);
            foreach (var name in new[] { "btnCustomConfigEdit1", "btnCustomConfigEdit2", "btnXrayExitEdit" })
                CrimsonX.Localization.AppStrings.ApplyToolTip(B(name), CrimsonX.Localization.AppStrings.BuilderEditTooltip);
            foreach (var name in new[] { "togCustomConfig1", "togCustomConfig2" })
                CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<global::Avalonia.Controls.ToggleSwitch>(name), CrimsonX.Localization.AppStrings.TtCustomConfigSlotEnable);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnCustomConfigsSubmit"), CrimsonX.Localization.AppStrings.Submit);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnCustomConfigsSubmit"), CrimsonX.Localization.AppStrings.SubmitTooltip);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnXraySave"), CrimsonX.Localization.AppStrings.SaveToPoolTooltip);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnDohSave"), CrimsonX.Localization.AppStrings.Save);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnSysDnsSave"), CrimsonX.Localization.AppStrings.Save);
            CrimsonX.Localization.AppStrings.Apply(F("lblSectionConnection"), CrimsonX.Localization.AppStrings.SectionConnection);
            CrimsonX.Localization.AppStrings.Apply(F("lblLegacyModes"),    CrimsonX.Localization.AppStrings.SectionLegacyModes);
            CrimsonX.Localization.AppStrings.Apply(F("lblSetProxyMode"),   CrimsonX.Localization.AppStrings.ProxyMode);
            CrimsonX.Localization.AppStrings.Apply(F("lblSetVpnMode"),     CrimsonX.Localization.AppStrings.VpnMode);
            CrimsonX.Localization.AppStrings.Apply(F("lblSetClearProxy"),  CrimsonX.Localization.AppStrings.ClearProxy);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnSetProxyMode"),  CrimsonX.Localization.AppStrings.TtProxyMode);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnSetVpnMode"),    CrimsonX.Localization.AppStrings.TtVpnMode);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnSetClearProxy"), CrimsonX.Localization.AppStrings.TtClearProxy);
            var tbCustomXray = this.FindControl<TextBlock>("lblCustomXrayExit");
            CrimsonX.Localization.AppStrings.Apply(tbCustomXray, CrimsonX.Localization.AppStrings.CustomXrayExit);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbCustomXray, CrimsonX.Localization.AppStrings.TtCustomXray);
            var lblExitDefault = this.FindControl<TextBlock>("lblExitNodeDefault");
            if (lblExitDefault != null) lblExitDefault.Text = CrimsonX.Localization.AppStrings.ExitNodeDefault;
            var lblExitCustom = this.FindControl<TextBlock>("lblExitNodeCustom");
            if (lblExitCustom != null) lblExitCustom.Text = CrimsonX.Localization.AppStrings.ExitNodeCustom;
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnXrayExitNodeSubmit"), CrimsonX.Localization.AppStrings.ExitNodeSubmit);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnXrayExitNodeSubmit"), CrimsonX.Localization.AppStrings.ExitNodeSubmit);
            var tbAdapterBinding = this.FindControl<TextBlock>("lblAdapterBindingTitle");
            CrimsonX.Localization.AppStrings.Apply(tbAdapterBinding, CrimsonX.Localization.AppStrings.AdapterBinding);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbAdapterBinding, CrimsonX.Localization.AppStrings.TtAdapterBinding);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnScanAdapters"), CrimsonX.Localization.AppStrings.ScanAdapters);
            var tbDnsSetting = this.FindControl<TextBlock>("lblDnsSettingTitle");
            CrimsonX.Localization.AppStrings.Apply(tbDnsSetting, CrimsonX.Localization.AppStrings.DnsSettings);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbDnsSetting, CrimsonX.Localization.AppStrings.TtDnsSettings);
            CrimsonX.Localization.AppStrings.Apply(F("lblUpstreamDoh"), CrimsonX.Localization.AppStrings.UpstreamDohUrl);
            CrimsonX.Localization.AppStrings.Apply(F("lblSysDnsTitle"), CrimsonX.Localization.AppStrings.SystemDns);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<global::Avalonia.Controls.TextBlock>("lblSysDnsTitle"), CrimsonX.Localization.AppStrings.TtSystemDns);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblCustomConfigsTitle"), CrimsonX.Localization.AppStrings.TtCustomConfigs);
        }

        internal void ScanOwnAdapters()
        {
            var cmb = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbAdapters");
            if (cmb == null) return;
            cmb.Items.Clear();
            foreach (var item in AdapterItems())
            {
                cmb.Items.Add(item);
            }
            if (!string.IsNullOrWhiteSpace(MainWindow.Instance.Config.SelectedAdapterName) && !string.IsNullOrWhiteSpace(MainWindow.Instance.Config.SelectedAdapterIp))
            {
                var toSelect = $"{MainWindow.Instance.Config.SelectedAdapterName} - {MainWindow.Instance.Config.SelectedAdapterIp}";
                var itemsList = cmb.Items.Cast<string>().ToList();
                var index = itemsList.IndexOf(toSelect);
                if (index >= 0)
                {
                    cmb.SelectedIndex = index;
                }
                else
                {
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastAdapterNoLongerAvail, ToastKind.Error);
                    MainWindow.Instance.Config.SelectedAdapterName = "";
                    MainWindow.Instance.Config.SelectedAdapterIp = "";
                    MainWindow.Instance.RequestConfigSave();
                    if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
                }
            }
            else if (cmb.Items.Count > 0)
            {
                cmb.SelectedIndex = 0;
            }
            PrunePerConfigAdapterConfig();
            RefreshPerConfigAdapterCombos();
        }

        private void btnScanAdapters_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs? e = null)
            => Host?.ScanAdapters();

        private void togAdapterBinding_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var tog = sender as global::Avalonia.Controls.ToggleSwitch;
            if (tog == null) return;
            if (tog.IsChecked == true)
            {
                if (string.IsNullOrWhiteSpace(MainWindow.Instance.Config.SelectedAdapterIp))
                {
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                    var pan = this.FindControl<global::Avalonia.Controls.Border>("panAdapterBinding");
                    if (pan != null && pan.MaxHeight == 0)
                    {
                        pan.MaxHeight = 200;
                        pan.Opacity = 1;
                        var ico = this.FindControl<global::Avalonia.Controls.PathIcon>("icoAdapterBindingExpander");
                        if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(180);
                        var cmb = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbAdapters");
                        if (cmb != null && cmb.Items.Count == 0)
                        {
                            btnScanAdapters_Click(null, null);
                        }
                    }
                    return;
                }
                Host?.Advanced?.TurnOffLoadBalanceForBinding();
                if (!MainWindow.Instance.Config.EnableAdapterBinding)
                {
                    if (MainWindow.Instance.Config.EnablePerConfigAdapters)
                    {
                        MainWindow.Instance.Config.EnablePerConfigAdapters = false;
                        MainWindow.Instance.Config.AdapterBindingBeforePerConfig = false;
                        MainWindow.Instance.Config.AdapterBalanceBeforePerConfig = false;
                        var perTogOff = this.FindControl<global::Avalonia.Controls.Primitives.ToggleButton>("togPerConfigAdapter");
                        if (perTogOff != null) global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { perTogOff.IsChecked = false; });
                    }
                    MainWindow.Instance.Config.EnableAdapterBinding = true;
                    MainWindow.Instance.RequestConfigSave();
                    if (MainWindow.Instance.State.IsEngineRunning)
                        MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                }
            }
            else
            {
                if (MainWindow.Instance.Config.EnableAdapterBinding)
                {
                    MainWindow.Instance.Config.EnableAdapterBinding = false;
                    MainWindow.Instance.RequestConfigSave();
                    if (MainWindow.Instance.State.IsEngineRunning) MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                }
            }
        }

        internal void DisableAdapterBindingFromLoadBalance()
        {
            var cfg = MainWindow.Instance.Config;
            cfg.EnableAdapterBinding = false;
            var bindTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togAdapterBinding");
            if (bindTog != null) global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { bindTog.IsChecked = false; });
            CollapseAdapterBindingPanel();
        }

        internal void SyncAdapterBindingSwitchFromConfig()
        {
            var bindTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togAdapterBinding");
            if (bindTog == null) return;
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try { bindTog.IsChecked = MainWindow.Instance?.Config.EnableAdapterBinding == true; }
            finally { _isInitializingSettings = wasInit; }
        }

        internal void DisablePerConfigAdapters()
        {
            MainWindow.Instance.Config.EnablePerConfigAdapters = false;
            var perTog = this.FindControl<global::Avalonia.Controls.Primitives.ToggleButton>("togPerConfigAdapter");
            if (perTog != null) global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { perTog.IsChecked = false; });
        }

        // CONNECTION_CUSTOM_2C
    }
}



