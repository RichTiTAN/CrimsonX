/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CrimsonX.Dialogs;
using CrimsonX.Localization;
using CrimsonX.Services;

namespace CrimsonX.Pages
{
    public class SavedConfigItem : INotifyPropertyChanged
    {
        private static readonly IBrush GoodBrush = new SolidColorBrush(Color.FromRgb(0x68, 0xD3, 0x91));
        private static readonly IBrush WeakBrush = new SolidColorBrush(Color.FromRgb(0xF6, 0xAD, 0x55));
        private static readonly IBrush BadBrush = new SolidColorBrush(Color.FromRgb(0xFC, 0x81, 0x81));
        private static readonly IBrush MutedBrush = new SolidColorBrush(Color.FromRgb(0x8B, 0x94, 0x9E));

        public string Key { get; set; } = "";
        public string Raw { get; set; } = "";
        public string Detail { get; set; } = "";
        public bool LabelEdited { get; set; }

        private string _label = "";
        public string Label
        {
            get => _label;
            set { _label = value; Raise(nameof(Label)); }
        }

        private string _editLabel = "";
        public string EditLabel
        {
            get => _editLabel;
            set { _editLabel = value; Raise(nameof(EditLabel)); }
        }

        private bool _isRenaming;
        public bool IsRenaming
        {
            get => _isRenaming;
            set
            {
                if (_isRenaming == value) return;
                _isRenaming = value;
                Raise(nameof(IsRenaming));
                Raise(nameof(ShowLabel));
            }
        }

        public bool ShowLabel => !_isRenaming;
        public bool CanEditProfile { get; set; }
        public string EditTip { get; set; } = "";
        public string CopyTip { get; set; } = "";
        public string DeleteTip { get; set; } = "";
        public string SaveTip { get; set; } = "";
        public string PingTip { get; set; } = "";

        private bool _canPing = true;
        public bool CanPing
        {
            get => _canPing;
            set
            {
                if (_canPing == value) return;
                _canPing = value;
                Raise(nameof(CanPing));
            }
        }

        private string _pingText = "";
        public string PingText
        {
            get => _pingText;
            set { _pingText = value; Raise(nameof(PingText)); }
        }

        private IBrush _pingBrush = MutedBrush;
        public IBrush PingBrush
        {
            get => _pingBrush;
            set { _pingBrush = value; Raise(nameof(PingBrush)); }
        }

        public void SetPing(long ping, bool isTcp = false, bool compact = false)
        {
            string number = compact
                ? $"{ping} ms"
                : isTcp
                    ? CrimsonX.Localization.AppStrings.TcpPingPrefix + ping + "ms"
                    : $"{ping} ms";
            PingText = ping > 0 ? number : "-";
            PingBrush = ping <= 0 ? MutedBrush : ping <= 120 ? GoodBrush : ping <= 250 ? WeakBrush : BadBrush;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class SavedConfigRow
    {
        public SavedConfigItem? Left { get; set; }
        public SavedConfigItem? Right { get; set; }
        public bool HasLeft => Left != null;
        public bool HasRight => Right != null;
    }

    public partial class ConnectionSection
    {
        private readonly List<SavedConfigItem> _savedConfigs = new();
        private int _savedConfigsGeneration;
        private bool _savedConfigsExpanded;
        private bool _isSavedConfigPinging;
        private Control? _pressedSavedRow;

        private static readonly string[] ConfigComboNames = new[] { "cbCustomConfig1", "cbCustomConfig2", "cbXrayExitNode" };

        private List<AppCustomConfigEntry> _configComboEntries = new();
        private bool _suppressConfigComboSync;

        internal void RefreshConfigCombos(List<AppCustomConfigEntry>? preloaded = null)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            _configComboEntries = preloaded ?? AppCustomConfigStore.LoadIndex(cfg);
            bool wasSuppressed = _suppressConfigComboSync;
            _suppressConfigComboSync = true;
            try
            {
                foreach (var name in ConfigComboNames)
                {
                    var cb = this.FindControl<ComboBox>(name);
                    if (cb == null) continue;
                    string text = cb.Text ?? "";
                    List<string> options = name switch
                    {
                        "cbCustomConfig1" => AppCustomConfigStore.CustomConfigDisplayOptions(_configComboEntries, includeAuto: !IsAutoStaged(2)),
                        "cbCustomConfig2" => AppCustomConfigStore.CustomConfigDisplayOptions(_configComboEntries, includeAuto: !IsAutoStaged(1)),
                        _ => AppCustomConfigStore.DisplayOptions(_configComboEntries)
                    };
                    cb.ItemsSource = options;
                    cb.SelectedIndex = -1;
                    cb.Text = text;
                }
            }
            finally
            {
                _suppressConfigComboSync = wasSuppressed;
            }
            AttachCustomConfigInput();
            ApplyCustomConfigTitles();
            ShowQuickSettingsConfigs();
        }

        private void CustomConfigSaved_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings || _suppressConfigComboSync) return;
            if (sender is not ComboBox cb || cb.SelectedIndex < 0) return;
            int index = cb.SelectedIndex;
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            EnsureCustomConfigDraft();
            int slot = cb.Name != null && cb.Name.EndsWith("2", StringComparison.Ordinal) ? 2 : 1;
            var options = cb.ItemsSource as System.Collections.Generic.IReadOnlyList<string>
                          ?? System.Array.Empty<string>();
            var pick = AppCustomConfigStore.ResolveCustomConfigOption(options, index);
            if (pick.Auto)
            {
                _suppressConfigComboSync = true;
                try
                {
                    cb.SelectedIndex = -1;
                    SetSlotAuto(slot, true);
                }
                finally
                {
                    _suppressConfigComboSync = false;
                }
                MarkCustomConfigsTextDirty();
                ScheduleConfigCombosRefresh();
                if (!OtherSlotHasRaw(cfg, slot))
                    MainWindow.Instance?.ShowToast(AppStrings.CustomAutoNeedsConfig, ToastKind.Error);
                return;
            }
            bool usable = true;
            string raw = "";
            string reason = "";
            int entryIndex = pick.EntryIndex;
            if (entryIndex >= 0 && entryIndex < _configComboEntries.Count)
            {
                var entry = _configComboEntries[entryIndex];
                string entryRaw = AppCustomConfigStore.LoadRawByKey(cfg, entry.Key);
                usable = ConfigConverter.TryAcceptFor(entryRaw, ConfigTarget.Xray, out reason);
                if (usable) raw = entryRaw.Trim();
            }
            _suppressConfigComboSync = true;
            try
            {
                cb.SelectedIndex = -1;
                if (usable)
                {
                    if (IsAutoStaged(slot)) ClearStagedAuto(slot);
                    SetConfigRaw(cfg, slot, raw);
                    ShowCustomConfigSlot(slot, raw);
                }
            }
            finally
            {
                _suppressConfigComboSync = false;
            }
            if (!usable)
            {
                MarkCustomConfigsTextDirty();
                MainWindow.Instance?.ShowToast(AppStrings.ToastConfigNotForXray + reason, ToastKind.Error);
                return;
            }
            ScheduleConfigCombosRefresh();
            MarkCustomConfigsTextDirty();
            if (raw.Length > 0) _ = ValidateSlotAfterPickAsync(slot, raw);
        }

        private async Task ValidateSlotAfterPickAsync(int slot, string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null || raw.Length == 0) return;

            if (ConfigConverter.TryTunnel(raw, out _, out _)) return;
            string xrayError = await XrayConfigValidator.CheckAsync(cfg, raw);
            if (xrayError.Length == 0) return;
            string shortError = ConfigValidator.ShortReason(xrayError);
            MainWindow.Instance?.ShowToast(AppStrings.ToastXrayRejected + shortError, ToastKind.Error);
            SetConfigRaw(cfg, slot, "");
            ShowCustomConfigSlot(slot, "");
            MarkCustomConfigsTextDirty();
        }

        internal void ApplySavedConfigsLanguage()
        {
            AppStrings.Apply(this.FindControl<TextBlock>("lblSavedConfigsTitle"), AppStrings.SavedConfigsTitle);
            AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblSavedConfigsTitle"), AppStrings.TtSavedConfigs);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSavedConfigAdd"), AppStrings.TtSavedConfigsAdd);
            AppStrings.Apply(this.FindControl<TextBlock>("lblSavedEmpty"), AppStrings.SavedConfigsEmpty);
            var browse = this.FindControl<Button>("btnSavedConfigBrowse");
            if (browse != null) AppStrings.ApplyToolTip(browse, AppStrings.ImportConfigTooltip);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSavedConfigBuild"), AppStrings.BuilderNewTooltip);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSavedConfigEdit"), AppStrings.BuilderEditTooltip);
            foreach (var name in new[] { "btnCustomConfigImport1", "btnCustomConfigImport2" })
            {
                var add = this.FindControl<Button>(name);
                if (add != null) AppStrings.ApplyToolTip(add, AppStrings.ImportConfigTooltip);
            }
            var box = this.FindControl<TextBox>("txtSavedConfigImport");
            if (box != null) box.PlaceholderText = AppStrings.SavedConfigsImportPlaceholder;
            if (SavedConfigsExpanded()) RefreshSavedConfigs();
        }

        private bool SavedConfigsExpanded() => IsSectionExpanded && _savedConfigsExpanded;

        internal void ReleaseSavedConfigs()
        {
            _savedConfigsGeneration++;
            _savedConfigs.Clear();
            ApplySavedConfigRows(new List<SavedConfigRow>());
        }

        internal void RefreshSavedConfigs()
        {
            int generation = ++_savedConfigsGeneration;
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null)
            {
                _savedConfigs.Clear();
                ApplySavedConfigRows(new List<SavedConfigRow>());
                return;
            }
            CrimsonX.Services.BackgroundTask.Run("settings.saved-configs", async () =>
            {
                var entries = await Task.Run(() => AppCustomConfigStore.LoadIndex(cfg)).ConfigureAwait(false);
                var prepared = new List<(string Key, string Label, bool LabelEdited, string Detail)>(entries.Count);
                foreach (var entry in entries)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Key)) continue;
                    string label = string.IsNullOrWhiteSpace(entry.Label) ? entry.Preview ?? "" : entry.Label;
                    prepared.Add((entry.Key, label, entry.LabelEdited, entry.Preview ?? ""));
                }
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _savedConfigsGeneration) return;
                    var items = new List<SavedConfigItem>(prepared.Count);
                    foreach (var entry in prepared)
                    {
                        items.Add(new SavedConfigItem
                        {
                            Key = entry.Key,
                            Label = entry.Label,
                            LabelEdited = entry.LabelEdited,
                            Detail = entry.Detail,
                            CanEditProfile = true,
                            EditTip = AppStrings.TtSavedConfigEdit,
                            CopyTip = AppStrings.TtSavedConfigsCopy,
                            DeleteTip = AppStrings.TtSavedConfigsDelete,
                            PingTip = AppStrings.PingBtn
                        });
                    }
                    _savedConfigs.Clear();
                    _savedConfigs.AddRange(items);
                    var rows = new List<SavedConfigRow>((_savedConfigs.Count + 1) / 2);
                    for (int i = 0; i < _savedConfigs.Count; i += 2)
                    {
                        rows.Add(new SavedConfigRow
                        {
                            Left = _savedConfigs[i],
                            Right = i + 1 < _savedConfigs.Count ? _savedConfigs[i + 1] : null
                        });
                    }
                    ApplySavedConfigRows(rows);
                    RefreshConfigCombos(entries);
                });
            });
        }

        private string SavedConfigRawOf(SavedConfigItem item)
        {
            if (item == null) return "";
            if (!string.IsNullOrEmpty(item.Raw)) return item.Raw;
            var cfg = MainWindow.Instance?.Config;
            return cfg == null ? "" : AppCustomConfigStore.LoadRawByKey(cfg, item.Key);
        }

        private void ApplySavedConfigRows(List<SavedConfigRow> rows)
        {
            var list = this.FindControl<ListBox>("lstSavedConfigs");
            if (list != null)
            {
                list.ItemsSource = rows;
                list.IsVisible = rows.Count > 0;
            }
            var empty = this.FindControl<StackPanel>("pnlSavedEmpty");
            if (empty != null) empty.IsVisible = _savedConfigs.Count == 0;
        }

        private void SetSavedConfigsExpanded(bool expanded)
        {
            var pan = this.FindControl<Border>("panSavedConfigs");
            if (pan == null) return;
            _savedConfigsExpanded = expanded;
            if (expanded) RefreshSavedConfigs();
            else ReleaseSavedConfigs();
            var ico = this.FindControl<PathIcon>("icoSavedConfigsExpander");
            var panToggle = this.FindControl<Border>("panSavedConfigsToggle");
            var btnToggle = this.FindControl<Button>("btnSavedConfigsToggle");
            pan.MaxHeight = expanded ? 270 : 0;
            pan.Opacity = expanded ? 1 : 0;
            if (ico != null) ico.RenderTransform = new RotateTransform(expanded ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = expanded ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = expanded ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        }

        private void btnSavedConfigsToggle_Click(object? sender, RoutedEventArgs e)
        {
            var pan = this.FindControl<Border>("panSavedConfigs");
            if (pan != null) SetSavedConfigsExpanded(pan.MaxHeight == 0);
        }

        private void StoreSavedConfigRaw(string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null || string.IsNullOrWhiteSpace(raw)) return;
            switch (AppCustomConfigStore.Store(cfg, raw.Trim(), out var label, out var reason))
            {
                case CustomConfigSaveResult.Saved:
                case CustomConfigSaveResult.Updated:
                    MainWindow.Instance?.ShowToast($"{AppStrings.ToastCustomProxySaved}: {label}", ToastKind.Success);
                    RefreshSavedConfigs();
                    RefreshConfigCombos();
                    break;
                case CustomConfigSaveResult.PoolFull:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyPoolFull, ToastKind.Error);
                    RefreshSavedConfigs();
                    break;
                default:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastConfigUnreadable + ConfigValidator.RefusalSuffix(reason), ToastKind.Error);
                    break;
            }
        }

        private void SavedConfigAdd_Click(object? sender, RoutedEventArgs e)
        {
            var box = this.FindControl<TextBox>("txtSavedConfigImport");
            try
            {
                var cfg = MainWindow.Instance?.Config;
                if (cfg == null) return;
                string raw = box?.Text?.Trim() ?? "";
                if (raw.Length == 0)
                {
                    MainWindow.Instance?.ShowToast(AppStrings.CustomProxyEmpty, ToastKind.Error);
                    box?.Focus();
                    return;
                }
                switch (AppCustomConfigStore.Store(cfg, raw, out var label, out var reason))
                {
                    case CustomConfigSaveResult.Saved:
                    case CustomConfigSaveResult.Updated:
                        MainWindow.Instance?.ShowToast($"{AppStrings.ToastCustomProxySaved}: {label}", ToastKind.Success);
                        if (box != null) box.Text = "";
                        RefreshSavedConfigs();
                        break;
                    case CustomConfigSaveResult.PoolFull:
                        MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyPoolFull, ToastKind.Error);
                        break;
                    default:
                        MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyInvalid + ConfigValidator.RefusalSuffix(reason), ToastKind.Error);
                        break;
                }
                box?.Focus();
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private async void SavedConfigPing_Click(object? sender, RoutedEventArgs e)
        {
            if (_isSavedConfigPinging) return;
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            string raw = SavedConfigRawOf(item);
            if (raw.Length == 0)
            {
                MainWindow.Instance?.ShowToast(AppStrings.InvalidConfig, ToastKind.Error);
                return;
            }
            var btn = sender as Button;
            _isSavedConfigPinging = true;
            if (btn != null) btn.IsEnabled = false;
            try
            {
                using var cts = new CancellationTokenSource(15000);
                var adapter = XrayConfigWriter.ProbeAdapter(cfg);
                var res = await CustomConfigPinger.ProbeAsync(raw, cfg, adapter.Name, adapter.Ip, cts.Token, useConfiguredAdapter: false);
                bool measured = res != null && res.Measured;
                long ping = measured ? res.Ping : -1;
                bool timedOut = !measured && res != null && res.TimedOut;
                item.SetPing(ping, res != null && res.IsTcpPing);
                string msg = measured ? res.Text(item.Label)
                           : timedOut ? AppStrings.CustomProxyNoResponse
                           : AppStrings.InvalidConfig + ReasonOf(res);
                MainWindow.Instance?.ShowToast(msg, measured ? ToastKind.Success : ToastKind.Error);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                MainWindow.Instance?.ShowToast(AppStrings.InvalidConfig, ToastKind.Error);
            }
            finally
            {
                if (btn != null) btn.IsEnabled = true;
                _isSavedConfigPinging = false;
            }
        }

        private async void SavedConfigEdit_Click(object? sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as Control)?.DataContext is not SavedConfigItem item || !item.CanEditProfile) return;
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            string oldRaw = SavedConfigRawOf(item);
            if (oldRaw.Length == 0) return;
            string? edited = await ShowConfigEditorAsync(oldRaw, ConfigBuilderScope.SavedPool,
                item.LabelEdited ? item.Label : null);
            if (string.IsNullOrWhiteSpace(edited)) return;
            string updated = edited!.Trim();
            if (!AppCustomConfigStore.Replace(cfg, oldRaw, updated, out string reason))
            {
                MainWindow.Instance?.ShowToast(AppStrings.SavedConfigEditFailed + ": " + reason, ToastKind.Error);
                return;
            }
            for (int slot = 1; slot <= 2; slot++)
            {
                string current = slot == 2 ? cfg.CustomConfig2 ?? "" : cfg.CustomConfig1 ?? "";
                if (!AppCustomConfigStore.SameConfig(current, oldRaw)) continue;
                SetConfigRaw(cfg, slot, updated);
                ShowCustomConfigSlot(slot, updated);
            }
            RefreshSavedConfigs();
            RefreshConfigCombos();
            MainWindow.Instance?.RequestConfigSave();
        }

        private void SavedConfigBuild_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.saved-config.build", () => SavedConfigBuildAsync());

        private async Task SavedConfigBuildAsync()
        {
            if (MainWindow.Instance?.Config == null) return;
            string raw = await ConfigBuilderDialog.ShowAsync("", ConfigBuilderScope.SavedPool);
            if (string.IsNullOrWhiteSpace(raw)) return;
            StoreBuiltConfig(raw);
        }

        private void SavedConfigEditText_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnceOnUi("settings.saved-config.edit-text", () => SavedConfigEditTextAsync());

        private async Task SavedConfigEditTextAsync()
        {
            var box = this.FindControl<TextBox>("txtSavedConfigImport");
            string existing = (box?.Text ?? "").Trim();
            if (existing.Length == 0)
            {
                MainWindow.Instance?.ShowToast(AppStrings.CustomProxyEmpty, ToastKind.Error);
                return;
            }
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            string? raw = await ShowConfigEditorAsync(existing, ConfigBuilderScope.SavedPool,
                AppCustomConfigStore.EditableLabelFor(cfg, existing));
            if (string.IsNullOrWhiteSpace(raw)) return;
            if (box != null) box.Text = raw;
        }

        private static Task<string?> ShowConfigEditorAsync(string existing, ConfigBuilderScope scope, string? preferredLabel = null)
            => ConfigBuilder.TryRead(existing, scope, out _, out _, out _)
                ? ConfigBuilderDialog.ShowAsync(existing, scope, preferredLabel)
                : RawConfigDialog.ShowAsync(existing, scope);

        private void StoreBuiltConfig(string raw)
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            switch (AppCustomConfigStore.Store(cfg, raw, out string label, out string reason))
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

        private void SavedConfigCopy_Click(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            CrimsonX.Services.BackgroundTask.RunOnUi("settings.saved-config.copy", () => CopySavedConfigAsync(item));
        }

        private void SavedConfigDelete_Click(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            try
            {
                var cfg = MainWindow.Instance?.Config;
                if (cfg == null) return;
                string raw = SavedConfigRawOf(item);
                if (raw.Length == 0)
                {
                    MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyNotSaved, ToastKind.Error);
                    return;
                }
                if (AppCustomConfigStore.Delete(cfg, raw) > 0)
                {
                    ClearSlotsForDeletedConfig(raw);
                    MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyDeleted, ToastKind.Success);
                    RefreshSavedConfigs();
                }
                else
                {
                    MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyNotSaved, ToastKind.Error);
                }
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private void SavedConfigRow_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not Control row || row.DataContext is not SavedConfigItem) return;
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            for (var visual = e.Source as Visual; visual != null && !ReferenceEquals(visual, row); visual = visual.GetVisualParent())
            {
                if (visual is Button || visual is TextBox) return;
                if (visual is TextBlock tb && tb.Classes.Contains("savedLabel")) return;
            }
            _pressedSavedRow = row;
            e.Pointer.Capture(row);
            row.Classes.Add("pressed");
        }

        private void SavedConfigRow_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (sender is not Control row) return;
            row.Classes.Remove("pressed");
            bool startedHere = ReferenceEquals(_pressedSavedRow, row);
            _pressedSavedRow = null;
            if (!startedHere || e.InitialPressMouseButton != MouseButton.Left) return;
            if (row.DataContext is not SavedConfigItem item) return;
            _ = CopySavedConfigAsync(item);
        }

        private void SavedConfigRow_PointerCaptureLost(object? sender, RoutedEventArgs e)
        {
            if (sender is Control row) row.Classes.Remove("pressed");
            _pressedSavedRow = null;
        }

        private void SavedConfigLabel_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not Control row || row.DataContext is not SavedConfigItem item) return;
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            item.EditLabel = item.Label;
            item.IsRenaming = true;
            e.Handled = true;
            var root = row as Visual;
            while (root != null && root is not Border) root = root.GetVisualParent();
            var box = root?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
            if (box == null) return;
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Background);
        }

        private void SavedConfigLabelEdit_KeyDown(object? sender, KeyEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            if (e.Key == Key.Enter)
            {
                CommitSavedConfigRename(item);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                item.IsRenaming = false;
                e.Handled = true;
            }
        }

        private void SavedConfigLabelEdit_LostFocus(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is SavedConfigItem item)
                CommitSavedConfigRename(item);
        }

        private void CommitSavedConfigRename(SavedConfigItem item)
        {
            if (!item.IsRenaming) return;
            item.IsRenaming = false;
            string name = (item.EditLabel ?? "").Trim();
            if (name.Length == 0 || name == item.Label) return;
            try
            {
                var cfg = MainWindow.Instance?.Config;
                if (cfg == null) return;
                string oldRaw = SavedConfigRawOf(item);
                if (oldRaw.Length == 0) return;
                if (!AppCustomConfigStore.Rename(cfg, oldRaw, name, out string updatedRaw, out string reason))
                {
                    MainWindow.Instance?.ShowToast(AppStrings.SavedConfigEditFailed + ": " + reason, ToastKind.Error);
                    return;
                }
                if (!string.Equals(updatedRaw, oldRaw, StringComparison.Ordinal))
                {
                    for (int slot = 1; slot <= 2; slot++)
                    {
                        string current = slot == 2 ? cfg.CustomConfig2 ?? "" : cfg.CustomConfig1 ?? "";
                        if (!AppCustomConfigStore.SameConfig(current, oldRaw)) continue;
                        SetConfigRaw(cfg, slot, updatedRaw);
                        ShowCustomConfigSlot(slot, updatedRaw);
                    }
                    MainWindow.Instance?.RequestConfigSave();
                }
                RefreshSavedConfigs();
                RefreshConfigCombos();
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
            }
        }

        private async Task CopySavedConfigAsync(SavedConfigItem item)
        {
            string raw = SavedConfigRawOf(item);
            if (raw.Length == 0) return;
            string text = ConfigShareText.Build(raw);
            if (string.IsNullOrWhiteSpace(text)) return;
            try
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clipboard != null) await clipboard.SetTextAsync(text);
            }
            catch (Exception ex)
            {
                SimpleLogger.Log($"[Settings] Copy failed: {ex.Message}");
                return;
            }
            MainWindow.Instance?.ShowToast(AppStrings.ToastCopiedToClipboard, ToastKind.Success);
        }
    }
}

