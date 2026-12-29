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
using CrimsonX.Localization;
using CrimsonX.Models;
using CrimsonX.Services;

namespace CrimsonX.Pages
{
    public partial class ConnectionSection
    {
        private bool _customConfigInputAttached;
        private bool _customConfigsDirty;
        private bool _customConfigsExpanded;
        private bool _customConfigsTextDirty;
        private bool _customConfigDraftActive;
        private string _draftConfig1 = "";
        private string _draftConfig2 = "";
        private bool _draftAuto1;
        private bool _draftAuto2;

        private void MarkCustomConfigsTextDirty()
        {
            if (_isInitializingSettings) return;
            _customConfigsTextDirty = true;
            RecalculateCustomConfigsDirty();
        }

        private void RecalculateCustomConfigsDirty()
        {
            if (_isInitializingSettings) return;
            var cfg = MainWindow.Instance?.Config;
            string reason = "";
            bool dirty = CustomConfigTextDirty(cfg);
            _customConfigsTextDirty = dirty;
            if (dirty) reason = "config text";
            if (cfg != null)
            {
                var per = this.FindControl<ToggleButton>("togPerConfigAdapter");
                bool perOn = per?.IsChecked == true;
                if (perOn != cfg.EnablePerConfigAdapters)
                {
                    dirty = true;
                    if (reason.Length == 0) reason = "per-config switch";
                }
                if (perOn)
                {
                    if (!string.Equals(StagedAdapterPick(1), (cfg.CustomConfig1Adapter ?? "").Trim(), StringComparison.Ordinal))
                    {
                        dirty = true;
                        if (reason.Length == 0) reason = "adapter 1";
                    }
                    if (!string.Equals(StagedAdapterPick(2), (cfg.CustomConfig2Adapter ?? "").Trim(), StringComparison.Ordinal))
                    {
                        dirty = true;
                        if (reason.Length == 0) reason = "adapter 2";
                    }
                }
            }
            bool wasDirty = _customConfigsDirty;
            _customConfigsDirty = dirty;
            if (dirty && !wasDirty)
                SimpleLogger.Log($"[CustomConfigs] pending changes: {reason}");
            UpdateCustomConfigsSubmitVisibility();
        }

        internal void ResyncCustomConfigsFromConfig()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            SyncCustomConfigSwitchesFromConfig();
            ShowCustomConfigSlot(1, GetConfigRaw(cfg, 1));
            ShowCustomConfigSlot(2, GetConfigRaw(cfg, 2));
            SyncPerConfigAdapterPanel();
        }

        private bool CustomConfigTextDirty(AppConfig? cfg)
        {
            if (cfg == null) return _customConfigsTextDirty;
            var perTogDirty = this.FindControl<ToggleButton>("togPerConfigAdapter");
            if (perTogDirty != null && perTogDirty.IsChecked != cfg.EnablePerConfigAdapters) return true;
            if (_customConfigDraftActive
                && (!string.Equals(_draftConfig1 ?? "", cfg.CustomConfig1 ?? "", StringComparison.Ordinal)
                    || !string.Equals(_draftConfig2 ?? "", cfg.CustomConfig2 ?? "", StringComparison.Ordinal)
                    || _draftAuto1 != cfg.CustomConfig1Auto
                    || _draftAuto2 != cfg.CustomConfig2Auto))
                return true;

            for (int slot = 1; slot <= 2; slot++)
            {
                bool storedAuto = slot == 2 ? cfg.CustomConfig2Auto : cfg.CustomConfig1Auto;
                string stored = slot == 2 ? cfg.CustomConfig2 ?? "" : cfg.CustomConfig1 ?? "";
                if (storedAuto)
                {
                    if (AutoLabelDiffers(SlotBoxKey(slot)) || AutoLabelDiffers(QuickSlotBoxKey(slot))) return true;
                    continue;
                }
                string title = stored.Length == 0 ? "" : ConfigBoxTitle(stored);
                if (ConfigBoxDiffers(SlotBoxKey(slot), stored, title)
                    || ConfigBoxDiffers(QuickSlotBoxKey(slot), stored, title))
                    return true;
            }
            return false;
        }

        private bool AutoLabelDiffers(string key)
        {
            if (ConfigBoxes.Box(key) == null) return false;
            return !string.Equals(ConfigBoxes.Text(key), AppStrings.CustomProxyAuto, StringComparison.Ordinal);
        }

        private bool ConfigBoxDiffers(string key, string stored, string title)
            => ConfigBoxes.Box(key) != null
               && !ConfigBoxMatchesStored(ConfigBoxes.Text(key), stored, title);

        internal static bool ConfigBoxMatchesStored(string visible, string stored, string title)
        {
            visible = (visible ?? "").Trim();
            stored = (stored ?? "").Trim();
            if (visible.Length == 0) return stored.Length == 0;
            return string.Equals(visible, stored, StringComparison.Ordinal)
                || string.Equals(visible, title ?? "", StringComparison.Ordinal);
        }

        private string StagedAdapterPick(int slot)
        {
            var combo = this.FindControl<ComboBox>(slot == 2 ? "cmbCustomConfig2Adapter" : "cmbCustomConfig1Adapter");
            return combo?.SelectedIndex > 0 ? (combo.SelectedItem as string ?? "").Trim() : "";
        }

        private void EnsureCustomConfigDraft()
        {
            if (_customConfigDraftActive) return;
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            _draftConfig1 = cfg.CustomConfig1 ?? "";
            _draftConfig2 = cfg.CustomConfig2 ?? "";
            _draftAuto1 = cfg.CustomConfig1Auto;
            _draftAuto2 = cfg.CustomConfig2Auto;
            _customConfigDraftActive = true;
        }

        private void CommitCustomConfigRawDraft()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null || !_customConfigDraftActive) return;
            cfg.CustomConfig1 = _draftConfig1;
            cfg.CustomConfig2 = _draftConfig2;
            cfg.CustomConfig1Auto = _draftAuto1;
            cfg.CustomConfig2Auto = _draftAuto2;
            if (cfg.CustomConfig1Auto && cfg.CustomConfig2Auto) cfg.CustomConfig2Auto = false;
        }

        private void DiscardCustomConfigsDraft()
        {
            _customConfigDraftActive = false;
            _draftConfig1 = "";
            _draftConfig2 = "";
            _draftAuto1 = false;
            _draftAuto2 = false;
            _customConfigsTextDirty = false;
            _customConfigsDirty = false;

            var cfg = MainWindow.Instance?.Config;
            if (cfg == null)
            {
                UpdateCustomConfigsSubmitVisibility();
                return;
            }

            ShowCustomConfigSlot(1, cfg.CustomConfig1 ?? "");
            ShowCustomConfigSlot(2, cfg.CustomConfig2 ?? "");
            SyncCustomConfigSwitchesFromConfig();
            ScheduleConfigCombosRefresh();
            UpdateCustomConfigsSubmitVisibility();
        }

        internal void SyncCustomConfigSwitchesFromConfig()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            SyncCustomConfigSlotSwitches();
            SyncCustomConfigMasterSwitch();
            SyncPerConfigAdapterPanel();
        }

        private void togCustomConfig1_IsCheckedChanged(object? sender, RoutedEventArgs e)
            => OnCustomConfigSlotToggle(1, sender as ToggleSwitch);

        private void togCustomConfig2_IsCheckedChanged(object? sender, RoutedEventArgs e)
            => OnCustomConfigSlotToggle(2, sender as ToggleSwitch);

        private void OnCustomConfigSlotToggle(int slot, ToggleSwitch? toggle)
        {
            if (_isInitializingSettings || toggle == null) return;
            SetCustomConfigSlotEnabled(slot, toggle.IsChecked == true);
        }

        internal void SetCustomConfigSlotEnabled(int slot, bool enabled)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            if (enabled && IsAutoStaged(slot) && !OtherSlotHasRaw(cfg, slot))
            {
                MainWindow.Instance?.ShowToast(AppStrings.CustomAutoNeedsConfig, ToastKind.Error);
                SyncCustomConfigSlotSwitches();
                SyncCustomConfigMasterSwitch();
                return;
            }
            bool tunnelBefore = CustomConfigSelection.AnyTunnelRaw(cfg);
            if (!CustomConfigSlotHasVisibleRaw(cfg, slot)) enabled = false;
            bool before = slot == 2 ? cfg.CustomConfig2Enabled : cfg.CustomConfig1Enabled;
            bool masterBefore = cfg.EnableCustomConfigs;
            if (before == enabled)
            {
                SyncCustomConfigSlotSwitches();
                SyncCustomConfigMasterSwitch();
                return;
            }
            if (slot == 2) cfg.CustomConfig2Enabled = enabled;
            else cfg.CustomConfig1Enabled = enabled;
            if (enabled) cfg.EnableCustomConfigs = true;
            else if (!AnyCustomConfigSlotEnabledForUi(cfg)) cfg.EnableCustomConfigs = false;
            SyncCustomConfigSlotSwitches();
            SyncCustomConfigMasterSwitch();
            if (!_customConfigsDirty) SyncPerConfigAdapterPanel();
            MainWindow.Instance?.RequestConfigSave();
            bool tunnelAfter = CustomConfigSelection.AnyTunnelRaw(cfg);
            if (masterBefore != cfg.EnableCustomConfigs || before != enabled)
                NotifyCustomConfigsChanged(showSaveToast: false, allowRestart: !(tunnelBefore || tunnelAfter));
        }

        internal void SyncCustomConfigSlotSwitches()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            var quick = MainWindow.Instance?.FindControl<CrimsonX.Controls.QuickSettingsPanel>("quickSettings");
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                for (int slot = 1; slot <= 2; slot++)
                {
                    bool flag = slot == 2 ? cfg.CustomConfig2Enabled : cfg.CustomConfig1Enabled;
                    bool hasRaw = CustomConfigSlotHasVisibleRaw(cfg, slot);
                    bool canEnable = hasRaw && !(IsAutoStaged(slot) && !OtherSlotHasRaw(cfg, slot));
                    bool on = canEnable && flag;
                    var toggle = this.FindControl<ToggleSwitch>(slot == 2 ? "togCustomConfig2" : "togCustomConfig1");
                    if (toggle != null)
                    {
                        toggle.IsChecked = on;
                        toggle.IsEnabled = canEnable;
                    }
                    quick?.SetCustomConfigSlotToggle(slot, on, canEnable);
                }
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        private void SyncCustomConfigMasterSwitch()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            bool any = AnyCustomConfigSlotEnabledForUi(cfg);
            var toggle = this.FindControl<ToggleSwitch>("togCustomConfigs");
            if (toggle == null) return;
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                toggle.IsChecked = any && cfg.EnableCustomConfigs;
                toggle.IsEnabled = any;
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        private bool AnyCustomConfigSlotEnabledForUi(AppConfig? cfg)
        {
            if (cfg == null) return false;
            for (int slot = 1; slot <= 2; slot++)
            {
                bool flag = slot == 2 ? cfg.CustomConfig2Enabled : cfg.CustomConfig1Enabled;
                if (!flag) continue;
                if (!CustomConfigSlotHasVisibleRaw(cfg, slot)) continue;
                if (IsAutoStaged(slot) && !OtherSlotHasRaw(cfg, slot)) continue;
                return true;
            }
            return false;
        }

        private bool CustomConfigSlotHasVisibleRaw(AppConfig cfg, int slot)
            => !string.IsNullOrWhiteSpace(GetConfigRaw(cfg, slot))
               || IsAutoStaged(slot)
               || !string.IsNullOrWhiteSpace(this.FindControl<ComboBox>(ConfigComboName(slot))?.Text);

        private bool IsAutoStaged(int slot)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return false;
            if (_customConfigDraftActive) return slot == 2 ? _draftAuto2 : _draftAuto1;
            return slot == 2 ? cfg.CustomConfig2Auto : cfg.CustomConfig1Auto;
        }

        private bool OtherSlotHasRaw(AppConfig cfg, int slot)
        {
            int other = slot == 2 ? 1 : 2;
            if (IsAutoStaged(other)) return false;
            if (!string.IsNullOrWhiteSpace(GetConfigRaw(cfg, other))) return true;
            string text = (this.FindControl<ComboBox>(ConfigComboName(other))?.Text ?? "").Trim();
            return text.Length > 0 && !string.Equals(text, AppStrings.CustomProxyNone, StringComparison.Ordinal);
        }

        private bool CustomAutoNeedsPair(AppConfig? cfg)
        {
            if (cfg == null) return false;
            for (int slot = 1; slot <= 2; slot++)
            {
                if (!IsAutoStaged(slot)) continue;
                if (!OtherSlotHasRaw(cfg, slot)) return true;
            }
            return false;
        }

        private bool _configCombosRefreshScheduled;

        private void ScheduleConfigCombosRefresh()
        {
            if (_configCombosRefreshScheduled) return;
            _configCombosRefreshScheduled = true;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _configCombosRefreshScheduled = false;
                if (_isInitializingSettings) return;
                RefreshConfigCombos();
            });
        }

        private void SetSlotAuto(int slot, bool auto)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            EnsureCustomConfigDraft();
            bool was1 = _draftAuto1;
            bool was2 = _draftAuto2;
            if (auto)
            {
                if (slot == 2)
                {
                    _draftConfig2 = "";
                    _draftAuto2 = true;
                    _draftAuto1 = false;
                }
                else
                {
                    _draftConfig1 = "";
                    _draftAuto1 = true;
                    _draftAuto2 = false;
                }
                ResetStagedAdapter(slot);
            }
            else if (slot == 2) _draftAuto2 = false;
            else _draftAuto1 = false;
            if (slot == 1 || was1 != _draftAuto1) ShowCustomConfigSlot(1, GetConfigRaw(cfg, 1));
            if (slot == 2 || was2 != _draftAuto2) ShowCustomConfigSlot(2, GetConfigRaw(cfg, 2));
        }

        private void ResetStagedAdapter(int slot)
        {
            var combo = this.FindControl<ComboBox>(slot == 2 ? "cmbCustomConfig2Adapter" : "cmbCustomConfig1Adapter");
            if (combo == null) return;
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try { combo.SelectedIndex = 0; }
            finally { _isInitializingSettings = wasInit; }
        }

        private void UpdateCustomConfigsSubmitVisibility()
        {
            bool pending = _customConfigsDirty && !_isInitializingSettings;
            var submit = this.FindControl<Button>("btnCustomConfigsSubmit");
            if (submit != null)
                submit.IsVisible = pending && _customConfigsExpanded;
            MainWindow.Instance?.FindControl<CrimsonX.Controls.QuickSettingsPanel>("quickSettings")
                ?.SetCustomConfigsSubmitVisible(pending);
        }

        internal void RefreshCustomConfigsSubmit() => UpdateCustomConfigsSubmitVisibility();

        private void ConfigBoxTextChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != ComboBox.TextProperty) return;
            if (_isInitializingSettings || _suppressConfigComboSync || ConfigBoxes.Suppressed) return;
            var box = sender as ComboBox;
            string raw = box?.Text ?? "";
            if (string.Equals(box?.Name, ConfigComboName(2), StringComparison.Ordinal)) CrimsonX.Services.TunnelDrafts.SetSlot(2, raw);
            else if (string.Equals(box?.Name, ConfigComboName(1), StringComparison.Ordinal)) CrimsonX.Services.TunnelDrafts.SetSlot(1, raw);
            int slot = box?.Name != null && box.Name.EndsWith("2", StringComparison.Ordinal) ? 2 : 1;
            bool isAutoLabel = string.Equals(raw.Trim(), AppStrings.CustomProxyAuto, StringComparison.Ordinal);
            if (!isAutoLabel && IsAutoStaged(slot))
            {
                EnsureCustomConfigDraft();
                ClearStagedAuto(slot);
                SyncCustomConfigSlotSwitches();
                SyncCustomConfigMasterSwitch();
                ScheduleConfigCombosRefresh();
            }
            else if (isAutoLabel && !IsAutoStaged(slot))
            {
                SetSlotAuto(slot, true);
                ScheduleConfigCombosRefresh();
            }
            MarkCustomConfigsTextDirty();
        }

        private void ExitNodeBoxTextChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property != ComboBox.TextProperty) return;
            if (_isInitializingSettings || _suppressConfigComboSync || ConfigBoxes.Suppressed) return;
            string text = ((sender as ComboBox)?.Text ?? "").Trim();
            CrimsonX.Services.TunnelDrafts.SetExitNode(text);
            _exitNodeNoneSelected = string.Equals(text, CrimsonX.Localization.AppStrings.CustomProxyNone, StringComparison.Ordinal);
            MarkExitNodeDirty();
        }

        private static string ConfigComboName(int slot) => slot == 2 ? "cbCustomConfig2" : "cbCustomConfig1";

        private string GetConfigRaw(AppConfig cfg, int slot)
        {
            if (cfg == null) return "";
            if (_customConfigDraftActive) return slot == 2 ? _draftConfig2 : _draftConfig1;
            return slot == 2 ? cfg.CustomConfig2 ?? "" : cfg.CustomConfig1 ?? "";
        }

        private void SetConfigRaw(AppConfig cfg, int slot, string raw)
        {
            if (cfg == null) return;
            if (_customConfigDraftActive)
            {
                if (slot == 2) _draftConfig2 = raw ?? "";
                else _draftConfig1 = raw ?? "";
                return;
            }
            if (slot == 2) cfg.CustomConfig2 = raw ?? "";
            else cfg.CustomConfig1 = raw ?? "";
        }

        private static void SetConfigRawCommitted(AppConfig cfg, int slot, string raw)
        {
            if (cfg == null) return;
            if (slot == 2) cfg.CustomConfig2 = raw ?? "";
            else cfg.CustomConfig1 = raw ?? "";
        }

        internal void AttachCustomConfigInput()
        {
            if (_customConfigInputAttached) return;
            var cb1 = this.FindControl<ComboBox>("cbCustomConfig1");
            var cb2 = this.FindControl<ComboBox>("cbCustomConfig2");
            if (cb1 == null || cb2 == null) return;
            var exitBox   = this.FindControl<ComboBox>("cbXrayExitNode");
            var importBox = this.FindControl<TextBox>("txtSavedConfigImport");
            ConfigBoxes.Attach(SlotBoxKey(1), cb1);
            ConfigBoxes.Attach(SlotBoxKey(2), cb2);
            ConfigBoxes.Attach(ExitNodeBoxKey, exitBox);
            ConfigBoxes.Attach(SavedConfigImportKey, importBox);
            ConfigBoxes.AttachPaste(SlotBoxKey(1), text => OnSlotPasteAsync(1, text));
            ConfigBoxes.AttachPaste(SlotBoxKey(2), text => OnSlotPasteAsync(2, text));
            ConfigBoxes.AttachPaste(ExitNodeBoxKey, ExitNodePasteAsync);
            ConfigBoxes.AttachPaste(SavedConfigImportKey, OnSavedImportPasteAsync);
            if (exitBox != null)
                exitBox.PropertyChanged += ExitNodeBoxTextChanged;
            cb1.PropertyChanged += ConfigBoxTextChanged;
            cb2.PropertyChanged += ConfigBoxTextChanged;
            _customConfigInputAttached = true;
        }

        private async Task ExitNodePasteAsync(string text)
        {
            if (await ApplyExitNodeRawAsync(text))
            {
                _exitNodeDirty = false;
                UpdateExitNodeSubmitVisibility();
            }
        }

        private Task OnSlotPasteAsync(int slot, string text) => ApplyCustomConfigRawAsync(slot, text);

        private Task OnSavedImportPasteAsync(string text)
        {
            var box = this.FindControl<TextBox>("txtSavedConfigImport");
            if (box != null) box.Text = (text ?? "").Trim();
            return Task.CompletedTask;
        }

        internal void ApplyCustomConfigTitles() => ApplyCustomConfigTitles(false);

        internal void ApplyCustomConfigTitles(bool force)
        {
            ConfigBoxes.ShowAll(force);
            for (int slot = 1; slot <= 2; slot++)
            {
                if (!IsAutoStaged(slot)) continue;
                ConfigBoxes.ShowLabel(SlotBoxKey(slot), AppStrings.CustomProxyAuto);
                ConfigBoxes.ShowLabel(QuickSlotBoxKey(slot), AppStrings.CustomProxyAuto);
            }
        }

        internal async Task<bool> ApplyCustomConfigRawAsync(int slot, string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return false;
            EnsureCustomConfigDraft();
            raw = (raw ?? "").Trim();
            if (raw.Length == 0)
            {
                if (IsAutoStaged(slot)) ClearStagedAuto(slot);
                SetConfigRaw(cfg, slot, "");
                ShowCustomConfigSlot(slot, "");
                ResetStagedAdapter(slot);
                MarkCustomConfigsTextDirty();
                return true;
            }
            var verdict = await ConfigIntake.AcceptAsync(raw, cfg, ConfigTarget.Xray, AppStrings.PaneCustomConfig);
            if (!verdict.Accepted)
            {
                CrimsonX.Services.SimpleLogger.Log($"[Paste] {AppStrings.PaneCustomConfig}: {verdict.Reason}");
                MainWindow.Instance?.ShowToast(verdict.Toast, ToastKind.Error);
                return false;
            }
            if (verdict.Toast.Length > 0) MainWindow.Instance?.ShowToast(verdict.Toast, ToastKind.Error);
            if (verdict.Raw.Length > 0) raw = verdict.Raw;
            if (IsAutoStaged(slot)) ClearStagedAuto(slot);
            SetConfigRaw(cfg, slot, raw);
            RefreshConfigCombos();
            RefreshSavedConfigs();
            ShowCustomConfigSlot(slot, raw);
            MarkCustomConfigsTextDirty();
            return true;
        }

        private void ClearStagedAuto(int slot)
        {
            if (slot == 2) _draftAuto2 = false;
            else _draftAuto1 = false;
        }

        internal void ShowCustomConfigSlotsFromConfig()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            ShowCustomConfigSlot(1, cfg.CustomConfig1 ?? "");
            ShowCustomConfigSlot(2, cfg.CustomConfig2 ?? "");
        }

        private void ShowCustomConfigSlot(int slot, string raw)
        {
            if (IsAutoStaged(slot))
            {
                ConfigBoxes.ShowLabel(SlotBoxKey(slot), AppStrings.CustomProxyAuto);
                ConfigBoxes.ShowLabel(QuickSlotBoxKey(slot), AppStrings.CustomProxyAuto);
            }
            else
            {
                ConfigBoxes.Show(SlotBoxKey(slot), raw);
                ConfigBoxes.Show(QuickSlotBoxKey(slot), raw);
            }
            SyncCustomConfigSlotSwitches();
            SyncCustomConfigMasterSwitch();
        }

        private string ResolveCustomConfigRaw(int slot) => ResolveCustomConfigRaw(SlotBoxKey(slot));

        private string ResolveCustomConfigRaw(string key)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return "";
            EnsureCustomConfigDraft();
            if (IsAutoStaged(SlotOfKey(key))) return "";
            return ConfigBoxes.Resolve(key,
                visible => AdoptableConfigText(visible),
                visible => SavedConfigRawForTitle(cfg, visible));
        }

        private static bool AdoptableConfigText(string visible)
            => AppCustomConfigStore.CanStore(visible)
            || ConfigConverter.TryAcceptFor(visible, ConfigTarget.Xray, out _);

        private static string SavedConfigRawForTitle(AppConfig cfg, string visible)
        {
            if (cfg == null || visible.Length == 0) return "";
            foreach (var entry in AppCustomConfigStore.LoadIndex(cfg))
            {
                if (entry == null) continue;
                if (string.Equals((entry.Label ?? "").Trim(), visible, StringComparison.Ordinal))
                    return AppCustomConfigStore.LoadRawByKey(cfg, entry.Key);
            }
            return "";
        }

        private async Task<bool> AcceptTypedConfigAsync(string key)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return true;
            EnsureCustomConfigDraft();
            int slot = SlotOfKey(key);
            string visible = ConfigBoxes.Text(key);
            if (visible.Length == 0)
            {
                if (IsAutoStaged(slot)) SetSlotAuto(slot, false);
                return true;
            }
            if (string.Equals(visible, AppStrings.CustomProxyAuto, StringComparison.Ordinal))
            {
                if (!IsAutoStaged(slot)) SetSlotAuto(slot, true);
                return true;
            }
            if (IsAutoStaged(slot)) SetSlotAuto(slot, false);
            string stored = (ReadConfigBoxRaw(key) ?? "").Trim();
            if (stored.Length > 0
                && (string.Equals(visible, stored, StringComparison.Ordinal)
                 || string.Equals(visible, ConfigBoxTitle(stored), StringComparison.Ordinal)))
                return true;
            if (SavedConfigRawForTitle(cfg, visible).Length > 0) return true;
            var verdict = await ConfigIntake.AcceptAsync(visible, cfg, ConfigTarget.Xray, AppStrings.PaneCustomConfig);
            if (!verdict.Accepted)
            {
                CrimsonX.Services.SimpleLogger.Log($"[Submit] {AppStrings.PaneCustomConfig}: {verdict.Reason}");
                MainWindow.Instance?.ShowToast(verdict.Toast, ToastKind.Error);
                return false;
            }
            if (verdict.Toast.Length > 0) MainWindow.Instance?.ShowToast(verdict.Toast, ToastKind.Error);
            SetConfigRaw(cfg, slot, verdict.Raw.Length > 0 ? verdict.Raw : visible);
            ShowCustomConfigSlot(slot, GetConfigRaw(cfg, slot));
            MarkCustomConfigsTextDirty();
            return true;
        }

        private static int SlotOfKey(string key)
            => string.Equals(key, SlotBoxKey(2), StringComparison.Ordinal)
            || string.Equals(key, QuickSlotBoxKey(2), StringComparison.Ordinal) ? 2 : 1;

        internal void ResolveCustomConfigSlots() => ResolveCustomConfigSlots(SlotBoxKey(1), SlotBoxKey(2));

        internal void ResolveCustomConfigSlots(string key1, string key2, bool rejected1 = false, bool rejected2 = false)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            EnsureCustomConfigDraft();
            for (int slot = 1; slot <= 2; slot++)
            {
                if (slot == 1 ? rejected1 : rejected2) continue;
                string key = slot == 2 ? key2 : key1;
                string resolved = ResolveCustomConfigRaw(key);
                bool cleared = ConfigBoxes.IsEmpty(key);
                if (resolved.Length > 0 || cleared || GetConfigRaw(cfg, slot).Length == 0)
                    SetConfigRaw(cfg, slot, resolved);
            }
        }

        internal void ClearSlotsForDeletedConfig(string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null || string.IsNullOrWhiteSpace(raw)) return;
            bool changed = false;
            for (int slot = 1; slot <= 2; slot++)
            {
                string stored = GetConfigRaw(cfg, slot);
                string committed = slot == 2 ? cfg.CustomConfig2 ?? "" : cfg.CustomConfig1 ?? "";
                bool draftMatches = _customConfigDraftActive && stored.Length > 0 && AppCustomConfigStore.SameConfig(stored, raw);
                bool committedMatches = committed.Length > 0 && AppCustomConfigStore.SameConfig(committed, raw);
                if (!draftMatches && !committedMatches) continue;
                if (draftMatches)
                {
                    if (slot == 2) _draftConfig2 = "";
                    else _draftConfig1 = "";
                }
                if (committedMatches)
                    SetConfigRawCommitted(cfg, slot, "");
                ShowCustomConfigSlot(slot, GetConfigRaw(cfg, slot));
                if (GetConfigRaw(cfg, slot).Length == 0)
                    ClearPerConfigAdapterForSlot(slot);
                changed = true;
            }
            if (!changed) return;
            for (int slot = 1; slot <= 2; slot++)
            {
                if (!IsAutoStaged(slot) || OtherSlotHasRaw(cfg, slot)) continue;
                if (_customConfigDraftActive) ClearStagedAuto(slot);
                else if (slot == 2) cfg.CustomConfig2Auto = false;
                else cfg.CustomConfig1Auto = false;
                ShowCustomConfigSlot(slot, GetConfigRaw(cfg, slot));
            }
            RefreshConfigCombos();
            MainWindow.Instance?.RequestConfigSave();
            SimpleLogger.Log("[CustomConfigs] A saved config was deleted, so its custom config slot was cleared.");
        }

        internal void SaveCustomConfigSlot(int slot)
        {
            string raw = ResolveCustomConfigRaw(slot);
            if (raw.Length == 0)
            {
                MainWindow.Instance?.ShowToast(AppStrings.CustomProxyEmpty, ToastKind.Error);
                return;
            }
            StoreSavedConfigRaw(raw);
        }

        private void btnCustomConfigsSave1_Click(object? sender, RoutedEventArgs e) => SaveCustomConfigSlot(1);

        private void btnCustomConfigsSave2_Click(object? sender, RoutedEventArgs e) => SaveCustomConfigSlot(2);

        private void btnCustomConfigImport1_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.custom-config.import1", () => ImportConfigIntoSlotAsync(1));

        private void btnCustomConfigImport2_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.custom-config.import2", () => ImportConfigIntoSlotAsync(2));

        private async Task ImportConfigIntoSlotAsync(int slot)
        {
            string text = await PickConfigFileTextAsync();
            if (text.Length > 0) await ApplyCustomConfigRawAsync(slot, text);
        }

        internal void SavedConfigBrowse_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.saved-config.browse", () => SavedConfigBrowseAsync());

        internal async Task SavedConfigBrowseAsync()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            string text = await PickConfigFileTextAsync();
            if (text.Length == 0) return;
            switch (AppCustomConfigStore.Store(cfg, text, out string label, out string reason))
            {
                case CustomConfigSaveResult.Saved:
                case CustomConfigSaveResult.Updated:
                    MainWindow.Instance?.ShowToast($"{AppStrings.ToastCustomProxySaved}: {label}", ToastKind.Success);
                    RefreshSavedConfigs();
                    RefreshConfigCombos();
                    break;
                case CustomConfigSaveResult.PoolFull:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyPoolFull, ToastKind.Error);
                    break;
                default:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastConfigUnreadable + ConfigValidator.RefusalSuffix(reason), ToastKind.Error);
                    break;
            }
        }

        internal async Task<string> PickConfigFileTextAsync()
        {
            try
            {
                var top = TopLevel.GetTopLevel(this) ?? MainWindow.Instance;
                if (top == null) return "";
                var files = await top.StorageProvider.OpenFilePickerAsync(new global::Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = AppStrings.ImportConfigTooltip,
                    AllowMultiple = false,
                    FileTypeFilter = new[]
                    {
                        new global::Avalonia.Platform.Storage.FilePickerFileType("Config Files") { Patterns = new[] { "*.ovpn", "*.conf", "*.json", "*.mobileconfig", "*.plist", "*.txt" } },
                        new global::Avalonia.Platform.Storage.FilePickerFileType("All Files") { Patterns = new[] { "*.*" } }
                    }
                });
                if (files == null || files.Count == 0) return "";
                string path = files[0].Path.LocalPath;
                if (!System.IO.File.Exists(path)) return "";
                return System.IO.File.ReadAllText(path).Trim();
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                MainWindow.Instance?.ShowToast(AppStrings.ToastFailedImport, ToastKind.Error);
                return "";
            }
        }

        // ── the Quick Settings panel's two boxes: the same slots, seen twice ────────────────────────

        private bool _quickSettingsBoxesAttached;

        internal void AttachQuickSettingsConfigBoxes(ComboBox? box1, ComboBox? box2)
        {
            if (box1 == null && box2 == null) return;
            foreach ((int slot, ComboBox? box) in new[] { (1, box1), (2, box2) })
            {
                if (box == null) continue;
                string key = QuickSlotBoxKey(slot);
                ConfigBoxes.Attach(key, box);
                if (_quickSettingsBoxesAttached) continue;
                ConfigBoxes.AttachPaste(key, text => QuickSettingsPasteAsync(slot, text));
                box.SelectionChanged += CustomConfigSaved_SelectionChanged;
                box.PropertyChanged += ConfigBoxTextChanged;
            }
            _quickSettingsBoxesAttached = true;
            ShowQuickSettingsConfigs();
        }

        private async Task QuickSettingsPasteAsync(int slot, string text)
        {
            await ApplyCustomConfigRawAsync(slot, text);
            ConfigBoxes.Show(QuickSlotBoxKey(slot), ReadConfigBoxRaw(QuickSlotBoxKey(slot)));
        }

        internal void ShowQuickSettingsConfigs()
        {
            RefreshQuickSettingsConfigList();
            for (int slot = 1; slot <= 2; slot++)
            {
                string key = QuickSlotBoxKey(slot);
                if (ConfigBoxes.Box(key) == null) continue;
                if (IsAutoStaged(slot)) ConfigBoxes.ShowLabel(key, AppStrings.CustomProxyAuto);
                else ConfigBoxes.Show(key, ReadConfigBoxRaw(key));
            }
            SyncCustomConfigSlotSwitches();
            SyncCustomConfigMasterSwitch();
        }

        private void RefreshQuickSettingsConfigList()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            _configComboEntries = AppCustomConfigStore.LoadIndex(cfg);
            bool wasSuppressed = _suppressConfigComboSync;
            _suppressConfigComboSync = true;
            try
            {
                for (int slot = 1; slot <= 2; slot++)
                {
                    if (ConfigBoxes.Box(QuickSlotBoxKey(slot)) is not ComboBox cb) continue;
                    string text = cb.Text ?? "";
                    bool includeAuto = !IsAutoStaged(slot == 2 ? 1 : 2);
                    List<string> options = AppCustomConfigStore.CustomConfigDisplayOptions(_configComboEntries, includeAuto);
                    if (SameConfigOptions(cb.ItemsSource as IList<string>, options)) continue;
                    cb.ItemsSource = options;
                    cb.SelectedIndex = -1;
                    cb.Text = text;
                }
            }
            finally
            {
                _suppressConfigComboSync = wasSuppressed;
            }
        }

        private static bool SameConfigOptions(IList<string>? current, List<string> next)
        {
            if (current == null || current.Count != next.Count) return false;
            for (int i = 0; i < next.Count; i++)
            {
                if (!string.Equals(current[i], next[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }
    }
}

