/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
    public partial class AdvancedSection : SettingsSectionBase
    {
        private bool _lbResetByPage;

        public AdvancedSection()
        {
            InitializeComponent();
        }

        // ── Page Sync & Localization ──

        public void SyncWarpUI()
        {
            var cmb = this.FindControl<ComboBox>("cmbWarpProtocol");
            if (cmb == null) return;
            bool previous = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                var cfg = MainWindow.Instance?.Config;
                string resolvedEngine = CrimsonX.Services.WarpEngines.Resolve(cfg);
                string protocol = CrimsonX.Services.WarpProtocols.ForEngine(cfg?.WarpProtocol, resolvedEngine);
                if (cfg != null && !string.Equals(cfg.WarpProtocol, protocol, StringComparison.Ordinal))
                    cfg.WarpProtocol = protocol;
                int index = Array.IndexOf(CrimsonX.Services.WarpProtocols.All, protocol);
                cmb.SelectedIndex = index >= 0 ? index : 0;
                ApplyEngineProtocolFilter(cfg);
                var cmbEngine = this.FindControl<ComboBox>("cmbWarpEngine");
                if (cmbEngine != null)
                {
                    int engineIndex = Array.IndexOf(CrimsonX.Services.WarpEngines.All, resolvedEngine);
                    cmbEngine.SelectedIndex = engineIndex >= 0 ? engineIndex : 0;
                }
                var cmbFamily = this.FindControl<ComboBox>("cmbWarpFamily");
                if (cmbFamily != null)
                {
                    string family = CrimsonX.Services.WarpProtocols.ResolveFamily(cfg);
                    int familyIndex = Array.IndexOf(CrimsonX.Services.WarpProtocols.Families, family);
                    cmbFamily.SelectedIndex = familyIndex >= 0 ? familyIndex : 0;
                }
                var cmbConnections = this.FindControl<ComboBox>("cmbWarpConnections");
                if (cmbConnections != null)
                {
                    int connections = Math.Clamp(cfg?.WarpConnections ?? 1, 1, 8);
                    cmbConnections.SelectedIndex = connections - 1;
                    cmbConnections.IsEnabled = CrimsonX.Services.WarpEngines.UsesUsque(resolvedEngine);
                }
                var togSni = this.FindControl<ToggleSwitch>("togWarpSni");
                if (togSni != null) togSni.IsChecked = cfg?.WarpSniCustom == true;
            }
            finally
            {
                _isInitializingSettings = previous;
            }
            RefreshWarpSniBox();
            RefreshWarpCaption();
        }

        private void RefreshWarpSniBox()
        {
            var box = this.FindControl<TextBox>("txtWarpSni");
            if (box == null) return;
            var cfg = MainWindow.Instance?.Config;
            bool custom = cfg?.WarpSniCustom == true;
            box.IsEnabled = custom;
            box.Opacity = custom ? 1 : 0.5;
            box.Text = custom ? (cfg?.WarpSni ?? "") : "";
        }

        private void RefreshWarpCaption()
        {
            var caption = this.FindControl<TextBlock>("lblWarpCaption");
            var combo = this.FindControl<ComboBox>("cmbWarpProtocol");
            if (caption == null) return;
            caption.Text = (combo?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "MASQUE HTTP/2";
        }

        private void ApplyEngineProtocolFilter(CrimsonX.Models.AppConfig? cfg)
        {
            var combo = this.FindControl<ComboBox>("cmbWarpProtocol");
            if (combo == null) return;
            bool usque = CrimsonX.Services.WarpEngines.UsesUsque(CrimsonX.Services.WarpEngines.Resolve(cfg));
            var items = (System.Collections.IList)combo.Items;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is not ComboBoxItem item) continue;
                string tag = item.Tag?.ToString() ?? "";
                bool masque = tag == "masque-h2" || tag == "masque-h3";
                item.IsEnabled = !usque || masque;
            }
        }

        private void UpdateProtonCaption()
        {
            var caption = this.FindControl<TextBlock>("lblProtonCaption");
            if (caption == null) return;
            caption.Text = "WIREGUARD";
        }

        private void SyncProtonUI()
        {
            UpdateProtonCaption();
            RefreshProtonCard();
        }

        internal void RefreshProtonCard()
        {
            UpdateProtonStatus();
        }

        private void UpdateProtonStatus()
        {
            var status = this.FindControl<TextBlock>("lblProtonStatus");
            var fetch = this.FindControl<Button>("btnProtonFetch");
            var refresh = this.FindControl<Button>("btnProtonRefreshGuest");
            if (fetch != null) fetch.IsEnabled = !ProtonLocations.Loading;
            if (refresh != null) refresh.IsEnabled = !_protonGuestBusy;
            if (status == null) return;
            if (_protonStatusOverride.Length > 0)
            {
                status.Text = _protonStatusOverride;
                return;
            }
            var cfg = MainWindow.Instance?.Config;
            if (ProtonLocations.Loading)
            {
                status.Text = CrimsonX.Localization.AppStrings.ProtonFetching;
                return;
            }
            if (ProtonLocations.Codes.Count > 0)
            {
                string loaded = CrimsonX.Localization.AppStrings.ProtonLocationsLoaded(ProtonLocations.Codes.Count);
                string country = (cfg?.ProtonCountry ?? "").Trim();
                status.Text = country.Length == 0
                    ? loaded
                    : loaded + " · " + ProtonLocations.DisplayName(country, CrimsonX.Localization.AppStrings.IsPersian);
                return;
            }
            status.Text = ProtonLocations.LastError.Length > 0
                ? CrimsonX.Localization.AppStrings.ProtonFetchFailed(ProtonLocations.LastError)
                : CrimsonX.Localization.AppStrings.ProtonStatusIdle;
        }

        // ── LAN Connections & Authentication ──

        private void btnLanAuthSave_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var txtUser = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanUser");
        var txtPass = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanPass");
        var tog     = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togLanAuth");
        var user = txtUser?.Text?.Trim() ?? "";
        var pass = txtPass?.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(user))
        {
            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastUsernameEmpty, ToastKind.Error);
            return;
        }
        MainWindow.Instance.Config.LanAuthUsername = user;
        MainWindow.Instance.Config.LanAuthPassword = pass;
        MainWindow.Instance.Config.EnableLanAuth   = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => {
            if (tog != null) tog.IsChecked = true;
        });
        MainWindow.Instance.RequestConfigSave();
        if (MainWindow.Instance.State.IsEngineRunning)
        {
            if (MainWindow.Instance._pollMode == "VPN Mode")
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
            else
                MainWindow.Instance.SmartRestartXray();
        }
        else
        {
            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastLanAuthSaved, kind: ToastKind.Success);
        }
    }

    private bool _lanPassVisible = false;

    private void btnLanPassEye_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var txtPass = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanPass");
        var ico     = this.FindControl<global::Avalonia.Controls.PathIcon>("icoLanPassEye");
        if (txtPass == null) return;
        _lanPassVisible = !_lanPassVisible;
        txtPass.PasswordChar = _lanPassVisible ? '\0' : '\u2022';
        if (ico != null)
            ico.Data = _lanPassVisible
                ? global::Avalonia.Media.Geometry.Parse("M12 7c2.76 0 5 2.24 5 5 0 .65-.13 1.26-.36 1.83l2.92 2.92c1.51-1.26 2.7-2.89 3.43-4.75-1.73-4.39-6-7.5-11-7.5-1.4 0-2.74.25-3.98.7l2.16 2.16C10.74 7.13 11.35 7 12 7zM2 4.27l2.28 2.28.46.46C3.08 8.3 1.78 10.02 1 12c1.73 4.39 6 7.5 11 7.5 1.55 0 3.03-.3 4.38-.84l.42.42L19.73 22 21 20.73 3.27 3 2 4.27zM7.53 9.8l1.55 1.55c-.05.21-.08.43-.08.65 0 1.66 1.34 3 3 3 .22 0 .44-.03.65-.08l1.55 1.55c-.67.33-1.41.53-2.2.53-2.76 0-5-2.24-5-5 0-.79.2-1.53.53-2.2zm4.31-.78l3.15 3.15.02-.16c0-1.66-1.34-3-3-3l-.17.01z")
                : global::Avalonia.Media.Geometry.Parse("M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z");
    }

    private void btnLanToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var src = e.Source as global::Avalonia.Controls.Control;
        while (src != null)
        {
            if (src.Name == "btnLanTog" || src.Name == "togLanAuth") return;
            src = src.Parent as global::Avalonia.Controls.Control;
        }
        var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panLanToggle");
        var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnLanToggle");
        var pan       = this.FindControl<global::Avalonia.Controls.Border>("panLanSettings");
        var ico       = this.FindControl<global::Avalonia.Controls.PathIcon>("icoLanExpander");
        if (pan == null || ico == null) return;
        if (pan.MaxHeight == 0)
        {
            var txtUser = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanUser");
            var txtPass = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanPass");
            var tog     = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togLanAuth");
            if (txtUser != null) txtUser.Text = MainWindow.Instance.Config.LanAuthUsername;
            if (txtPass != null) txtPass.Text = MainWindow.Instance.Config.LanAuthPassword;
            if (tog     != null) tog.IsChecked = MainWindow.Instance.Config.EnableLanAuth;
            pan.MaxHeight = 160;
            pan.Opacity   = 1;
            ico.RenderTransform = new global::Avalonia.Media.RotateTransform(180);
            if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
            if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8, 8, 0, 0);
        }
        else
        {
            pan.MaxHeight = 0;
            pan.Opacity   = 0;
            ico.RenderTransform = new global::Avalonia.Media.RotateTransform(0);
            if (panToggle != null) panToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = new global::Avalonia.CornerRadius(8);
        }
    }

        // ── Load-Balanced Adapters ──

        private const int LbAdapterMaxSlots = 4;
        private const int LbAdapterMinSlots = 2;

        internal const string DefaultAdapterPolicy = "roundrobin";

        private static readonly string[] LbPolicyTags = { "leastload", "roundrobin", "leastping", "random" };

        private global::Avalonia.Controls.ComboBox? LbCombo(int slot) =>
            this.FindControl<global::Avalonia.Controls.ComboBox>("cmbLbAdapter" + slot);

        private global::Avalonia.Controls.Grid? LbRow(int slot) =>
            this.FindControl<global::Avalonia.Controls.Grid>("rowLbAdapter" + slot);

        private int LbVisibleSlots()
        {
            int stored = MainWindow.Instance.Config.LoadBalanceAdapters?.Count ?? 0;
            return Math.Max(LbAdapterMinSlots, Math.Min(LbAdapterMaxSlots, stored));
        }

        private string[] LbSlotValues()
        {
            var values = new string[LbAdapterMaxSlots];
            for (int slot = 1; slot <= LbAdapterMaxSlots; slot++)
                values[slot - 1] = LbCombo(slot)?.SelectedItem as string ?? "";
            return values;
        }


        private void RefreshLbAdapterCombos()
        {
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                int visible = LbVisibleSlots();
                bool showSecondRow = visible >= 3;
                var secondRowPan = this.FindControl<global::Avalonia.Controls.Border>("panLbAdapterRow2");
                if (secondRowPan != null)
                {
                    secondRowPan.MaxHeight = showSecondRow ? 36 : 0;
                    secondRowPan.Opacity = showSecondRow ? 1 : 0;
                }
                var stored  = MainWindow.Instance.Config.LoadBalanceAdapters ?? new List<string>();
                var all     = AdapterItems();
                for (int slot = 1; slot <= LbAdapterMaxSlots; slot++)
                {
                    var cmb = LbCombo(slot);
                    var row = LbRow(slot);
                    if (cmb == null || row == null) continue;
                    row.IsVisible = true;
                    row.Opacity = slot == 4 && visible < 4 ? 0 : 1;
                    row.IsHitTestVisible = slot != 4 || visible >= 4;
                    if (slot == 4) row.IsEnabled = visible >= 4;
                    if (slot > visible)
                    {
                        cmb.ItemsSource = null;
                        continue;
                    }
                    string keep = slot <= stored.Count ? stored[slot - 1] ?? "" : "";
                    var taken = new List<string>();
                    for (int other = 1; other <= visible; other++)
                    {
                        if (other == slot) continue;
                        string value = other <= stored.Count ? stored[other - 1] ?? "" : "";
                        if (!string.IsNullOrWhiteSpace(value)) taken.Add(value);
                    }
                    var items = all.Where(a => !taken.Contains(a)).ToList();
                    cmb.ItemsSource  = items;
                    cmb.SelectedItem = items.Contains(keep) ? keep : null;
                }
                var add = this.FindControl<global::Avalonia.Controls.Button>("btnLbAddAdapter");
                if (add != null) add.IsVisible = visible < LbAdapterMaxSlots;
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        private void PruneLbAdapterConfig()
        {
            var list = MainWindow.Instance.Config.LoadBalanceAdapters;
            if (list == null || list.Count == 0) return;
            var available = AdapterItems();
            bool changed  = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(list[i]) || available.Contains(list[i])) continue;
                list[i] = "";
                changed = true;
            }
            if (changed) MainWindow.Instance.RequestConfigSave();
        }

        private void StoreLbSlot(int slot, string picked)
        {
            var cfg  = MainWindow.Instance.Config;
            var list = cfg.LoadBalanceAdapters ??= new List<string>();
            while (list.Count < LbVisibleSlots()) list.Add("");
            if (slot < 1 || slot > list.Count) return;
            if (list[slot - 1] == picked) return;
            list[slot - 1] = picked;
            MainWindow.Instance.RequestConfigSave();
        }

        private void btnLbScanAdapters_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e) => Host?.ScanAdapters();

        private void btnLbAdapterAdd_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            var cfg  = MainWindow.Instance.Config;
            var list = cfg.LoadBalanceAdapters ??= new List<string>();
            while (list.Count < LbVisibleSlots()) list.Add("");
            if (list.Count >= LbAdapterMaxSlots) return;
            list.Add("");
            MainWindow.Instance.RequestConfigSave();
            RefreshLbAdapterCombos();
        }

        private void btnLbAdapterRemove_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (sender is not global::Avalonia.Controls.Button btn || btn.Tag is not string slotText) return;
            if (!int.TryParse(slotText, out int slot) || slot <= LbAdapterMinSlots) return;
            var cfg  = MainWindow.Instance.Config;
            var list = cfg.LoadBalanceAdapters ??= new List<string>();
            if (slot > list.Count) return;
            bool hadPick = !string.IsNullOrWhiteSpace(list[slot - 1]);
            list.RemoveAt(slot - 1);
            MainWindow.Instance.RequestConfigSave();
            RefreshLbAdapterCombos();
            if (hadPick && cfg.EnableLoadBalanceAdapters && MainWindow.Instance.State.IsEngineRunning)
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
        }

        private void cmbLbAdapter_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            if (sender is not global::Avalonia.Controls.ComboBox cmb) return;
            string name = cmb.Name ?? "";
            if (!int.TryParse(name.Replace("cmbLbAdapter", ""), out int slot)) return;
            string picked = cmb.SelectedItem as string ?? "";
            StoreLbSlot(slot, picked);
            RefreshLbAdapterCombos();
            if (!string.IsNullOrWhiteSpace(picked)
                && MainWindow.Instance.Config.EnableLoadBalanceAdapters
                && MainWindow.Instance.State.IsEngineRunning)
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
        }

        private void cmbWarpProtocol_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            if (sender is not ComboBox cmb || cmb.SelectedIndex < 0) return;
            int index = Math.Min(cmb.SelectedIndex, CrimsonX.Services.WarpProtocols.All.Length - 1);
            string protocol = CrimsonX.Services.WarpProtocols.All[index];
            var window = MainWindow.Instance;
            if (window == null || string.Equals(window.Config.WarpProtocol, protocol, StringComparison.Ordinal)) return;
            window.Config.WarpProtocol = protocol;
            RefreshWarpCaption();
            window.RequestSave();
            if (window.State.IsEngineRunning)
                window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, CrimsonX.ToastKind.Info);
        }

        private void cmbWarpEngine_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            if (sender is not ComboBox cmb || cmb.SelectedIndex < 0) return;
            int index = Math.Min(cmb.SelectedIndex, CrimsonX.Services.WarpEngines.All.Length - 1);
            string engine = CrimsonX.Services.WarpEngines.All[index];
            var window = MainWindow.Instance;
            if (window == null) return;
            if (string.Equals(window.Config.WarpEngine, engine, StringComparison.Ordinal)
                && string.Equals(CrimsonX.Services.WarpEngines.Resolve(window.Config), engine, StringComparison.Ordinal)) return;
            window.Config.WarpEngine = engine;
            window.Config.WarpEngineChosen = true;
            string effective = CrimsonX.Services.WarpProtocols.ForEngine(window.Config.WarpProtocol, engine);
            bool protocolChanged = !string.Equals(window.Config.WarpProtocol, effective, StringComparison.Ordinal);
            if (protocolChanged)
            {
                window.Config.WarpProtocol = effective;
                bool wasInit = _isInitializingSettings;
                _isInitializingSettings = true;
                try
                {
                    var protocolCombo = this.FindControl<ComboBox>("cmbWarpProtocol");
                    if (protocolCombo != null)
                    {
                        int protocolIndex = Array.IndexOf(CrimsonX.Services.WarpProtocols.All, effective);
                        if (protocolIndex >= 0) protocolCombo.SelectedIndex = protocolIndex;
                    }
                }
                finally { _isInitializingSettings = wasInit; }
                RefreshWarpCaption();
            }
            ApplyEngineProtocolFilter(window.Config);
            var cmbConnections = this.FindControl<ComboBox>("cmbWarpConnections");
            if (cmbConnections != null) cmbConnections.IsEnabled = CrimsonX.Services.WarpEngines.UsesUsque(engine);
            window.RequestSave();
            if (window.State.IsEngineRunning)
                window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, CrimsonX.ToastKind.Info);
        }

        private void btnWarpSettingsToggle_Click(object? sender, RoutedEventArgs e)
        {
            var pan = this.FindControl<Border>("panWarpSettings");
            var ico = this.FindControl<PathIcon>("icoWarpSettingsExpander");
            var panToggle = this.FindControl<Border>("panWarpSettingsToggle");
            var btnToggle = this.FindControl<Button>("btnWarpSettingsToggle");
            if (pan == null) return;
            bool open = pan.MaxHeight == 0;
            pan.MaxHeight = open ? 260 : 0;
            pan.Opacity = open ? 1 : 0;
            if (ico != null) ico.RenderTransform = new Avalonia.Media.RotateTransform(open ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = open ? new Avalonia.CornerRadius(8, 8, 0, 0) : new Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = open ? new Avalonia.CornerRadius(8, 8, 0, 0) : new Avalonia.CornerRadius(8);
        }

        private void togWarpSni_IsCheckedChanged(object? sender, RoutedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var window = MainWindow.Instance;
            if (window == null) return;
            bool on = (sender as ToggleSwitch)?.IsChecked == true;
            if (window.Config.WarpSniCustom == on) return;
            window.Config.WarpSniCustom = on;
            RefreshWarpSniBox();
            window.RequestSave();
            if (window.Config.EnableWarp && (window.State.IsEngineRunning || window.State.IsConnected))
                window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, CrimsonX.ToastKind.Info);
        }

        private void cmbWarpFamily_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
            int index = Math.Min(combo.SelectedIndex, CrimsonX.Services.WarpProtocols.Families.Length - 1);
            string family = CrimsonX.Services.WarpProtocols.Families[index];
            var window = MainWindow.Instance;
            if (window == null) return;
            if (string.Equals(CrimsonX.Services.WarpProtocols.ResolveFamily(window.Config), family, StringComparison.Ordinal)) return;
            window.Config.WarpFamily = family;
            window.Config.WarpFamilyChosen = true;
            window.RequestSave();
            if (window.Config.EnableWarp && (window.State.IsEngineRunning || window.State.IsConnected))
                window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, CrimsonX.ToastKind.Info);
        }

        private void cmbWarpConnections_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            if (sender is not ComboBox combo || combo.SelectedIndex < 0) return;
            int connections = Math.Clamp(combo.SelectedIndex + 1, 1, 8);
            var window = MainWindow.Instance;
            if (window == null || window.Config.WarpConnections == connections) return;
            window.Config.WarpConnections = connections;
            window.RequestSave();
            if (window.Config.EnableWarp && (window.State.IsEngineRunning || window.State.IsConnected))
                window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, CrimsonX.ToastKind.Info);
        }

        private void btnProtonSettingsToggle_Click(object? sender, RoutedEventArgs e)
        {
            var pan = this.FindControl<Border>("panProtonSettings");
            var ico = this.FindControl<PathIcon>("icoProtonSettingsExpander");
            var panToggle = this.FindControl<Border>("panProtonSettingsToggle");
            var btnToggle = this.FindControl<Button>("btnProtonSettingsToggle");
            if (pan == null) return;
            bool open = pan.MaxHeight == 0;
            pan.MaxHeight = open ? 240 : 0;
            pan.Opacity = open ? 1 : 0;
            if (ico != null) ico.RenderTransform = new Avalonia.Media.RotateTransform(open ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = open ? new Avalonia.CornerRadius(8, 8, 0, 0) : new Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = open ? new Avalonia.CornerRadius(8, 8, 0, 0) : new Avalonia.CornerRadius(8);
            if (open)
            {
                _protonStatusOverride = "";
                RefreshProtonCard();
            }
        }

        private bool _protonGuestBusy;
        private string _protonStatusOverride = "";

        private async void btnProtonRefreshGuest_Click(object? sender, RoutedEventArgs e)
        {
            var window = MainWindow.Instance;
            if (window == null || _protonGuestBusy) return;
            var button = sender as Button;
            _protonGuestBusy = true;
            if (button != null) button.IsEnabled = false;
            _protonStatusOverride = CrimsonX.Localization.AppStrings.ProtonGuestRefreshing;
            RefreshProtonCard();
            try
            {
                bool ok = await ProtonExitSource.RefreshGuestAsync(window.Config, System.Threading.CancellationToken.None);
                _protonStatusOverride = ok
                    ? CrimsonX.Localization.AppStrings.ProtonGuestRefreshed
                    : CrimsonX.Localization.AppStrings.ProtonGuestRefreshFailed(ProtonExitSource.LastError);
                window.ShowToast(_protonStatusOverride, ok ? CrimsonX.ToastKind.Success : CrimsonX.ToastKind.Error);
            }
            finally
            {
                _protonGuestBusy = false;
                if (button != null) button.IsEnabled = true;
                RefreshProtonCard();
            }
        }

        private async void btnProtonFetch_Click(object? sender, RoutedEventArgs e)
        {
            var window = MainWindow.Instance;
            if (window == null) return;
            var button = sender as Button;
            if (button != null) button.IsEnabled = false;
            _protonStatusOverride = "";
            UpdateProtonStatus();
            try
            {
                bool ok = await ProtonLocations.RefreshAsync(window.Config, System.Threading.CancellationToken.None, force: true);
                if (ok)
                    window.ShowToast(CrimsonX.Localization.AppStrings.ToastProtonLocationsUpdated(ProtonLocations.Codes.Count), CrimsonX.ToastKind.Success);
                else
                    window.ShowToast(CrimsonX.Localization.AppStrings.ToastProtonLocationsFailed(ProtonLocations.LastError), CrimsonX.ToastKind.Error);
            }
            finally
            {
                RefreshProtonCard();
            }
        }

        private void txtWarpSni_LostFocus(object? sender, RoutedEventArgs e)
        {
            CommitWarpSni(sender as TextBox);
        }

        private void txtWarpSni_KeyDown(object? sender, global::Avalonia.Input.KeyEventArgs e)
        {
            if (e.Key != global::Avalonia.Input.Key.Enter) return;
            CommitWarpSni(sender as TextBox);
            e.Handled = true;
        }

        private void CommitWarpSni(TextBox? box)
        {
            if (box == null || _isInitializingSettings) return;
            var window = MainWindow.Instance;
            if (window == null) return;
            string text = (box.Text ?? "").Trim();
            if (string.Equals(text, (window.Config.WarpSni ?? "").Trim(), StringComparison.Ordinal)) return;
            window.Config.WarpSni = text;
            window.RequestSave();
            if (window.Config.WarpSniCustom && window.Config.EnableWarp
                && (window.State.IsEngineRunning || window.State.IsConnected))
                window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, CrimsonX.ToastKind.Info);
        }

        private void cmbLbPolicy_SelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            if (sender is not global::Avalonia.Controls.ComboBox cmb) return;
            int index = cmb.SelectedIndex;
            if (index < 0 || index >= LbPolicyTags.Length) return;
            string policy = LbPolicyTags[index];
            if (MainWindow.Instance.Config.AdapterBalancePolicy == policy) return;
            bool wasRunning = MainWindow.Instance.State.IsConnected || MainWindow.Instance.State.IsEngineRunning;
            MainWindow.Instance.Config.AdapterBalancePolicy = policy;
            MainWindow.Instance.SaveConfig();
            if (wasRunning) MainWindow.Instance.SmartRestartXray();
        }

        private int AdapterPolicyIndex()
        {
            int index = Array.IndexOf(LbPolicyTags, MainWindow.Instance.Config.AdapterBalancePolicy ?? "");
            return index >= 0 ? index : Math.Max(0, Array.IndexOf(LbPolicyTags, DefaultAdapterPolicy));
        }

        internal void RefreshCurrentLbPolicyLabel()
        {
            var lbl = this.FindControl<global::Avalonia.Controls.TextBlock>("lblCurrentLbPolicy");
            if (lbl != null)
                lbl.Text = CrimsonX.Localization.AppStrings.LoadBalancePolicyName(MainWindow.Instance.Config.XrayBalancePolicy);
        }

        private void ExpandLbPanel(bool open)
        {
            var pan       = this.FindControl<global::Avalonia.Controls.Border>("panLoadBalance");
            var ico       = this.FindControl<global::Avalonia.Controls.PathIcon>("icoLoadBalanceExpander");
            var panToggle = this.FindControl<global::Avalonia.Controls.Border>("panLoadBalanceToggle");
            var btnToggle = this.FindControl<global::Avalonia.Controls.Button>("btnLoadBalanceToggle");
            if (pan == null) return;
            pan.MaxHeight = open ? 320 : 0;
            pan.Opacity   = open ? 1 : 0;
            if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(open ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = open ? new global::Avalonia.CornerRadius(8, 8, 0, 0) : new global::Avalonia.CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = open ? new global::Avalonia.CornerRadius(8, 8, 0, 0) : new global::Avalonia.CornerRadius(8);
            if (open) RefreshLbAdapterCombos();
        }

        private void btnLoadBalanceToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            var src = e.Source as global::Avalonia.Controls.Control;
            while (src != null)
            {
                if (src.Name == "togLoadBalance") return;
                src = src.Parent as global::Avalonia.Controls.Control;
            }
            var pan = this.FindControl<global::Avalonia.Controls.Border>("panLoadBalance");
            ExpandLbPanel(pan == null || pan.MaxHeight == 0);
        }

        private void togLoadBalance_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var tog = sender as global::Avalonia.Controls.ToggleSwitch;
            if (tog == null) return;
            var cfg = MainWindow.Instance.Config;
            if (tog.IsChecked == true)
            {
                _lbResetByPage = false;
                if (CrimsonX.Services.XrayConfigWriter.AvailableAdapterIps(cfg.LoadBalanceAdapters).Count < 2)
                {
                    _lbResetByPage = true;
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                    ExpandLbPanel(true);
                    MainWindow.Instance.ShowToast(
                        CrimsonX.Localization.AppStrings.ToastLoadBalanceNeedsTwoAdapters, ToastKind.Error);
                    return;
                }
                if (cfg.EnablePerConfigAdapters)
                {
                    cfg.EnablePerConfigAdapters = false;
                    Host?.Connection?.DisablePerConfigAdapters();
                }
                cfg.AdapterBindingBeforePerConfig = false;
                cfg.AdapterBalanceBeforePerConfig = false;
                if (cfg.EnableAdapterBinding)
                {
                    cfg.EnableAdapterBinding = false;
                    Host?.Connection?.DisableAdapterBindingFromLoadBalance();
                }
                if (!cfg.EnableLoadBalanceAdapters)
                {
                    cfg.EnableLoadBalanceAdapters = true;
                    MainWindow.Instance.RequestConfigSave();
                    if (MainWindow.Instance.State.IsEngineRunning)
                        MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                }
            }
            else
            {
                if (_lbResetByPage)
                {
                    _lbResetByPage = false;
                    return;
                }
                if (cfg.EnableLoadBalanceAdapters)
                {
                    cfg.EnableLoadBalanceAdapters = false;
                    MainWindow.Instance.RequestConfigSave();
                    if (MainWindow.Instance.State.IsEngineRunning)
                        MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                }
                ExpandLbPanel(false);
            }
        }

        internal void SyncLbAdapterPanel()
        {
            var cfg = MainWindow.Instance.Config;
            RefreshLbAdapterCombos();
            var policy = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbLbPolicy");
            if (policy != null)
            {
                if (policy.ItemsSource == null)
                    policy.ItemsSource = LbPolicyTags.Select(CrimsonX.Localization.AppStrings.LoadBalancePolicyName).ToList();
                policy.SelectedIndex = AdapterPolicyIndex();
            }
            RefreshCurrentLbPolicyLabel();
            ExpandLbPanel(false);
        }

        private void ApplyLoadBalanceLanguage()
        {
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                var title = this.FindControl<TextBlock>("lblLoadBalanceTitle");
                CrimsonX.Localization.AppStrings.Apply(title, CrimsonX.Localization.AppStrings.LoadBalanceAdaptersTitle);
                CrimsonX.Localization.AppStrings.ApplyToolTip(title, CrimsonX.Localization.AppStrings.TtLoadBalanceAdapters);
                var udpTitle = this.FindControl<TextBlock>("lblUdpCapableTitle");
                CrimsonX.Localization.AppStrings.Apply(udpTitle, CrimsonX.Localization.AppStrings.UdpCapableNodesTitle);
                CrimsonX.Localization.AppStrings.ApplyToolTip(udpTitle, CrimsonX.Localization.AppStrings.TtUdpCapableNodes);
                var dummyTitle = this.FindControl<TextBlock>("lblDummyXrayTitle");
                CrimsonX.Localization.AppStrings.Apply(dummyTitle, CrimsonX.Localization.AppStrings.DummyXrayConfigTitle);
                CrimsonX.Localization.AppStrings.ApplyToolTip(dummyTitle, CrimsonX.Localization.AppStrings.TtDummyXrayConfig);
                RefreshDummyXrayButton();
                CrimsonX.Localization.AppStrings.Apply(this.FindControl<TextBlock>("lblLbPolicyTitle"), CrimsonX.Localization.AppStrings.LoadBalancePolicyTitle);
                CrimsonX.Localization.AppStrings.ApplyBtn(this.FindControl<Button>("btnLbAddAdapter"), CrimsonX.Localization.AppStrings.LoadBalanceAddAdapter);
                CrimsonX.Localization.AppStrings.ApplyBtn(this.FindControl<Button>("btnLbScanAdapters"), CrimsonX.Localization.AppStrings.OverlayScanAdapters);
                for (int slot = 1; slot <= LbAdapterMaxSlots; slot++)
                {
                    CrimsonX.Localization.AppStrings.Apply(this.FindControl<TextBlock>("lblLbAdapter" + slot), CrimsonX.Localization.AppStrings.AdapterSlot(slot));
                    CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<Button>("btnLbRemove" + slot), CrimsonX.Localization.AppStrings.TtLbRemoveAdapter);
                }
                var policy = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbLbPolicy");
                if (policy != null)
                {
                    policy.ItemsSource = LbPolicyTags.Select(CrimsonX.Localization.AppStrings.LoadBalancePolicyName).ToList();
                    policy.SelectedIndex = AdapterPolicyIndex();
                    CrimsonX.Localization.AppStrings.ApplyToolTip(policy, CrimsonX.Localization.AppStrings.TtAdapterBalancePolicy);
                }
                RefreshCurrentLbPolicyLabel();
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        // ── Startup & System Setting Toggles ──

        internal void RefreshDummyXrayButton()
        {
            var button = this.FindControl<Button>("btnDummyXrayConnect");
            var label = this.FindControl<TextBlock>("lblDummyXrayConnect");
            if (button == null || label == null) return;
            var main = MainWindow.Instance;
            if (main == null)
            {
                label.Text = CrimsonX.Localization.AppStrings.StatusConnect;
                button.IsEnabled = true;
                return;
            }
            if (main.DummyXrayActive && main.State.IsConnected)
            {
                label.Text = CrimsonX.Localization.AppStrings.StatusDisconnect;
                button.IsEnabled = true;
                return;
            }
            if (main.DummyXrayActive && (main.State.IsEngineRunning || main.State.IsReconnecting))
            {
                label.Text = CrimsonX.Localization.AppStrings.StatusConnecting;
                button.IsEnabled = false;
                return;
            }
            label.Text = CrimsonX.Localization.AppStrings.StatusConnect;
            button.IsEnabled = true;
        }

        private async void BtnDummyXrayConnect_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            var main = MainWindow.Instance;
            if (main == null) return;
            if (main.DummyXrayActive && main.State.IsConnected)
            {
                main.ConnectDisconnect();
                return;
            }
            if (main.State.IsConnected || main.State.IsEngineRunning || main.State.IsReconnecting)
            {
                main.ShowToast(CrimsonX.Localization.AppStrings.ToastDummyXrayBusy, ToastKind.Info);
                return;
            }
            await main.ConnectDummyXrayAsync();
        }

    private void togLanAuth_IsCheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isInitializingSettings) return;
        var tog = sender as global::Avalonia.Controls.ToggleSwitch;
        if (tog == null) return;
        if (tog.IsChecked == true)
        {
            var txtUser = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanUser");
            var txtPass = this.FindControl<global::Avalonia.Controls.TextBox>("txtLanPass");
            var liveUser = txtUser?.Text?.Trim() ?? "";
            var livePass = txtPass?.Text?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(liveUser))
            {
                MainWindow.Instance.Config.LanAuthUsername = liveUser;
                MainWindow.Instance.Config.LanAuthPassword = livePass;
            }
            if (string.IsNullOrWhiteSpace(MainWindow.Instance.Config.LanAuthUsername))
            {
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { tog.IsChecked = false; });
                return;
            }
            MainWindow.Instance.Config.EnableLanAuth = true;
            MainWindow.Instance.RequestConfigSave();
            if (MainWindow.Instance.State.IsEngineRunning)
            {
                if (MainWindow.Instance._pollMode == "VPN Mode")
                    MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                else
                    MainWindow.Instance.SmartRestartXray();
            }
        }
        else
        {
            if (MainWindow.Instance.Config.EnableLanAuth)
            {
                MainWindow.Instance.Config.EnableLanAuth = false;
                MainWindow.Instance.RequestConfigSave();
                if (MainWindow.Instance.State.IsEngineRunning)
                {
                    if (MainWindow.Instance._pollMode == "VPN Mode")
                        MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
                    else
                        MainWindow.Instance.SmartRestartXray();
                }
            }
        }
    }

    private async void BtnLbPolicy_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
        bool isSelf = LbPolicyPopup != null && LbPolicyPopup.IsOpen && LbPolicyPopup.PlacementTarget?.Name == "btnLbPolicy";
        if (isSelf)
        {
            _ = CloseLbPolicyPopupAsync();
            return;
        }
        if (LbPolicyPopup != null && LbPolicyPopup.IsOpen)
        {
            LbPolicyPopup.IsOpen = false;
            if (LbPolicyPopup.Child is Border oldBorder) oldBorder.Classes.Remove("popupOpen");
        }
        _ = CloseLbPolicyPopupAsync();
        if (LbPolicyPopup != null)
        {
            LbPolicyPopup.PlacementTarget  = this.FindControl<Control>("btnLbPolicy");
            LbPolicyPopup.Placement        = PlacementMode.Bottom;
            LbPolicyPopup.HorizontalOffset = 0;
            LbPolicyPopup.VerticalOffset   = 5;
            LbPolicyPopup.IsOpen           = true;
            var sld = MainWindow.Instance.FindControl<global::Avalonia.Controls.Border>("LightDismissOverlay");
            if (sld != null) sld.IsVisible = true;
            await Task.Delay(10);
            if (LbPolicyPopup.Child is Border border) border.Classes.Add("popupOpen");
        }
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
        }
    }

    private void LbPolicyOption_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string policy)
        {
            bool wasConnected = MainWindow.Instance.State.IsConnected || MainWindow.Instance.State.IsEngineRunning;
            MainWindow.Instance.Config.XrayBalancePolicy = policy;
            MainWindow.Instance.SaveConfig();
            RefreshCurrentLbPolicyLabel();
            if (wasConnected)
                MainWindow.Instance.SmartRestartXray();
            _ = CloseLbPolicyPopupAsync();
        }
    }

        private void SectionToggle_Click(object? sender, RoutedEventArgs e) => ToggleSection();

        internal void SyncFromConfig()
        {
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                SyncWarpUI();
                SyncProtonUI();
                RefreshCurrentLbPolicyLabel();
                SyncDpiBypassFromConfig();
                var _cfg = MainWindow.Instance.Config;
                var btnLanTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnLanTog");
                if (btnLanTog != null) btnLanTog.IsChecked = _cfg.AllowLanConnections;
                var togLanAuth = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togLanAuth");
                if (togLanAuth != null) togLanAuth.IsChecked = _cfg.EnableLanAuth;
                if (_cfg.EnableLoadBalanceAdapters
                    && CrimsonX.Services.XrayConfigWriter.AvailableAdapterIps(_cfg.LoadBalanceAdapters).Count < 2)
                {
                    _cfg.EnableLoadBalanceAdapters = false;
                    MainWindow.Instance.RequestConfigSave();
                }
                var togLoadBalance = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togLoadBalance");
                if (togLoadBalance != null) togLoadBalance.IsChecked = _cfg.EnableLoadBalanceAdapters;
                var togUdpCapable = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togUdpCapable");
                if (togUdpCapable != null) togUdpCapable.IsChecked = _cfg.EnableUdpCapableNodes;
                SyncLbAdapterPanel();
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        internal void ApplyLanguage()
        {
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            Button? B(string name)    => this.FindControl<Button>(name);
            CrimsonX.Localization.AppStrings.Apply(F("lblSectionAdvanced"), CrimsonX.Localization.AppStrings.SectionAdvancedSettings);
            ApplyDpiBypassLanguage();
            ApplyLoadBalanceLanguage();
            CrimsonX.Localization.AppStrings.Apply(F("lblWarpEngine"), CrimsonX.Localization.AppStrings.WarpEngineLabel);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblWarpEngine"), CrimsonX.Localization.AppStrings.TtWarpEngine);
            CrimsonX.Localization.AppStrings.Apply(F("lblWarpProtocol"), CrimsonX.Localization.AppStrings.WarpProtocolLabel);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblWarpProtocol"), CrimsonX.Localization.AppStrings.TtWarpProtocol);
            CrimsonX.Localization.AppStrings.Apply(F("lblWarpSettings"), CrimsonX.Localization.AppStrings.WarpSettings);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblWarpSettings"), CrimsonX.Localization.AppStrings.TtWarpSettings);
            CrimsonX.Localization.AppStrings.Apply(F("lblWarpSni"), CrimsonX.Localization.AppStrings.WarpSniLabel);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblWarpSni"), CrimsonX.Localization.AppStrings.TtWarpSni);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togWarpSni"), CrimsonX.Localization.AppStrings.TtWarpSni);
            CrimsonX.Localization.AppStrings.Apply(F("lblWarpFamily"), CrimsonX.Localization.AppStrings.WarpFamilyLabel);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblWarpFamily"), CrimsonX.Localization.AppStrings.TtWarpFamily);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<global::Avalonia.Controls.ComboBox>("cmbWarpFamily"), CrimsonX.Localization.AppStrings.TtWarpFamily);
            CrimsonX.Localization.AppStrings.Apply(F("lblWarpConnections"), CrimsonX.Localization.AppStrings.WarpConnectionsLabel);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblWarpConnections"), CrimsonX.Localization.AppStrings.TtWarpConnections);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<global::Avalonia.Controls.ComboBox>("cmbWarpConnections"), CrimsonX.Localization.AppStrings.TtWarpConnections);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnProtonRefreshGuest"), CrimsonX.Localization.AppStrings.ProtonRefreshGuestButton);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnProtonRefreshGuest"), CrimsonX.Localization.AppStrings.TtProtonRefreshGuest);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnProtonFetch"), CrimsonX.Localization.AppStrings.ProtonFetchButton);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnProtonFetch"), CrimsonX.Localization.AppStrings.TtProtonFetch);
            var lblProton = F("lblProtonSettings");
            CrimsonX.Localization.AppStrings.Apply(lblProton, CrimsonX.Localization.AppStrings.ProtonExitTitle);
            CrimsonX.Localization.AppStrings.ApplyToolTip(lblProton, CrimsonX.Localization.AppStrings.TtProtonExitSettings);
            RefreshProtonCard();
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnLanAuthSave"), CrimsonX.Localization.AppStrings.Save);
            var tbAllowLan = this.FindControl<TextBlock>("lblAllowLanSetting");
            CrimsonX.Localization.AppStrings.Apply(tbAllowLan, CrimsonX.Localization.AppStrings.AllowLan);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbAllowLan, CrimsonX.Localization.AppStrings.TtAllowLan);
            CrimsonX.Localization.AppStrings.Apply(this.FindControl<TextBlock>("lblLanAuthTitle"), CrimsonX.Localization.AppStrings.Authentication);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<global::Avalonia.Controls.TextBlock>("lblLanAuthTitle"), CrimsonX.Localization.AppStrings.TtLanAuth);
            CrimsonX.Localization.AppStrings.Apply(F("lblLbPolicy"), CrimsonX.Localization.AppStrings.LbPolicy);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblLbPolicy"), CrimsonX.Localization.AppStrings.TtLbPolicy);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnLbLeastLoad"), CrimsonX.Localization.AppStrings.TtLbLeastLoad);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnLbRoundRobin"), CrimsonX.Localization.AppStrings.TtLbRoundRobin);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnLbLeastPing"), CrimsonX.Localization.AppStrings.TtLbLeastPing);
            CrimsonX.Localization.AppStrings.ApplyToolTip(B("btnLbRandom"), CrimsonX.Localization.AppStrings.TtLbRandom);
        }

        private void SettingTog_CheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            try
            {
                if (_isInitializingSettings) return;
                var tog = sender as global::Avalonia.Controls.ToggleSwitch;
                if (tog == null) return;
                bool val = tog.IsChecked ?? false;
                switch (tog.Name)
                {
                    case "btnLanTog":
                        MainWindow.Instance.Config.AllowLanConnections = val;
                        MainWindow.Instance.UpdateLanPortUI();
                        MainWindow.Instance.SmartRestartXray();
                        break;
                    case "togUdpCapable":
                        MainWindow.Instance.Config.EnableUdpCapableNodes = val;
                        break;
                }
                MainWindow.Instance.RequestConfigSave();
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        internal void TurnOffLoadBalanceForBinding()
        {
            if (!MainWindow.Instance.Config.EnableLoadBalanceAdapters) return;
            MainWindow.Instance.Config.EnableLoadBalanceAdapters = false;
            var lbTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togLoadBalance");
            if (lbTog != null) global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { lbTog.IsChecked = false; });
            ExpandLbPanel(false);
            MainWindow.Instance.RequestConfigSave();
        }

        internal void CollapseLbPanel() => ExpandLbPanel(false);

        internal void SyncLoadBalanceSwitchFromConfig()
        {
            var lbTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togLoadBalance");
            if (lbTog == null) return;
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try { lbTog.IsChecked = MainWindow.Instance?.Config.EnableLoadBalanceAdapters == true; }
            finally { _isInitializingSettings = wasInit; }
        }

        internal void RefreshAfterAdapterScan()
        {
            PruneLbAdapterConfig();
            RefreshLbAdapterCombos();
        }

        internal bool IsLbPolicyPopupOpen => LbPolicyPopup != null && LbPolicyPopup.IsOpen;

        private async Task CloseLbPolicyPopupAsync()
        {
            if (LbPolicyPopup != null && LbPolicyPopup.IsOpen)
            {
                var popBorder = LbPolicyPopup.Child as Border;
                if (popBorder != null)
                {
                    popBorder.Classes.Remove("popupOpen");
                    await Task.Delay(200);
                }
                LbPolicyPopup.IsOpen = false;
            }
            Host?.System?.ClosePopups();
            Host?.UpdateLightDismissOverlay();
        }

        internal void ClosePopups() => _ = CloseLbPolicyPopupAsync();
    }
}


