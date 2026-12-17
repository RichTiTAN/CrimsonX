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
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CrimsonX.Localization;
using CrimsonX.Services;

namespace CrimsonX.Pages
{
    public class SubscriptionChipItem : INotifyPropertyChanged
    {
        public string Id { get; set; } = "";
        public SubscriptionKind Kind { get; set; }
        public string DisplayName { get; set; } = "";

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                Raise(nameof(IsSelected));
                Raise(nameof(ActionWidth));
                Raise(nameof(ActionsOpacity));
            }
        }

        public double ActionWidth => _isSelected ? 16 : 0;
        public double ActionsOpacity => _isSelected ? 1 : 0;
        public bool CanRefresh { get; set; }
        public string SelectTip { get; set; } = "";
        public string EditTip { get; set; } = "";
        public string RefreshTip { get; set; } = "";
        public string DeleteTip { get; set; } = "";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class SubscriptionConfigRow
    {
        public SavedConfigItem? Left { get; set; }
        public SavedConfigItem? Right { get; set; }
        public bool HasLeft => Left != null;
        public bool HasRight => Right != null;
    }

    public partial class ConnectionSection
    {
        private const int SubscriptionPingBatchSize = 15;

        private readonly List<AppSubscriptionEntry> _subscriptions = new();
        private List<SubscriptionChipItem> _subscriptionChips = new();
        private List<SavedConfigItem> _subscriptionConfigs = new();
        private List<SubscriptionConfigRow> _subscriptionConfigRows = new();
        private readonly Dictionary<string, Dictionary<string, SavedConfigItem>> _subscriptionConfigCache = new(StringComparer.Ordinal);
        private bool _subscriptionsLoaded;
        private bool _subscriptionsExpanded;
        private string _selectedSubscriptionId = "";
        private string _subscriptionLocalDraftId = "";
        private bool _subscriptionLocalInputAttached;
        private bool _subscriptionBusy;
        private bool _subscriptionPingAllRunning;
        private bool _subscriptionPingAllUdp;
        private readonly Dictionary<string, CancellationTokenSource> _subscriptionConfigPings = new(StringComparer.Ordinal);
        private bool _suppressSubscriptionPoolToggle;
        private CancellationTokenSource? _subscriptionOpCts;

        private DispatcherTimer? _subscriptionScrollTimer;
        private double _subscriptionScrollTarget;
        private int _subscriptionScrollDirection = 1;
        private CrimsonX.Helpers.HorizontalDragReorderHelper? _subscriptionDragHelper;
        private bool _subscriptionDragMoved;

        internal void ApplySubscriptionsLanguage()
        {
            AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionsTitle"), AppStrings.SubscriptionsTitle);
            AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblSubscriptionsTitle"), AppStrings.TtSubscriptions);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionAdd"), AppStrings.TtSubscriptionAdd);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionScroll"), AppStrings.TtSubscriptionScrollRight);
            var localBox = this.FindControl<TextBox>("txtSubscriptionLocalConfigs");
            if (localBox != null) localBox.PlaceholderText = AppStrings.SavedConfigsImportPlaceholder;
            AttachSubscriptionLocalInput();
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionLocalImport"), AppStrings.ImportConfigTooltip);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionLocalBuild"), AppStrings.BuilderNewTooltip);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionLocalEdit"), AppStrings.BuilderEditTooltip);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionLocalAdd"), AppStrings.TtSubscriptionLocalAdd);
            AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionPingAll"), AppStrings.SubscriptionPingAll);
            AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionUdpPingAll"), AppStrings.SubscriptionUdpPingAll);
            AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionRefresh"), AppStrings.SubscriptionRefreshAll);
            AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionPool"), AppStrings.SubscriptionAddToPool);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionPingAll"), AppStrings.TtSubscriptionPingAll);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionUdpPingAll"), AppStrings.TtSubscriptionUdpPingAll);
            AppStrings.ApplyToolTip(this.FindControl<Button>("btnSubscriptionRefresh"), AppStrings.TtSubscriptionRefresh);
            AppStrings.ApplyToolTip(this.FindControl<ToggleButton>("togSubscriptionPool"), AppStrings.TtSubscriptionAddToPool);
            if (SubscriptionsExpanded()) RefreshSubscriptions();
            UpdateSubscriptionPingButtons();
        }

        private void AttachSubscriptionLocalInput()
        {
            if (_subscriptionLocalInputAttached) return;
            var box = this.FindControl<TextBox>("txtSubscriptionLocalConfigs");
            if (box == null) return;
            PasteRouter.Attach(box, text =>
            {
                box.Text = (text ?? "").Trim();
                box.Focus();
                return Task.CompletedTask;
            });
            _subscriptionLocalInputAttached = true;
        }

        private bool SubscriptionsExpanded() => IsSectionExpanded && _subscriptionsExpanded;

        internal void RefreshSubscriptions()
        {
            RefreshSubscriptionChips();
            RefreshSubscriptionConfigs();
        }

        internal void RefreshSubscriptionChips()
        {
            if (!_subscriptionsLoaded)
            {
                _subscriptions.Clear();
                _subscriptions.AddRange(AppSubscriptionStore.LoadIndex());
                _subscriptionsLoaded = true;
            }

            var visible = _subscriptions;
            if (visible.Count == 0)
            {
                _selectedSubscriptionId = "";
            }
            else if (visible.All(e => !AppSubscriptionStore.SameId(e.Id, _selectedSubscriptionId)))
            {
                _selectedSubscriptionId = visible[0].Id;
            }

            var chips = new List<SubscriptionChipItem>(visible.Count);
            for (int i = 0; i < visible.Count; i++)
            {
                var entry = visible[i];
                chips.Add(new SubscriptionChipItem
                {
                    Id = entry.Id,
                    Kind = entry.Kind,
                    DisplayName = DisplayNameFor(entry, i),
                    IsSelected = AppSubscriptionStore.SameId(entry.Id, _selectedSubscriptionId),
                    CanRefresh = entry.Kind == SubscriptionKind.Online,
                    SelectTip = entry.Kind == SubscriptionKind.Online
                        ? entry.Url
                        : AppStrings.SubscriptionLocalFilter,
                    EditTip = AppStrings.TtSubscriptionEdit,
                    RefreshTip = AppStrings.TtSubscriptionRefresh,
                    DeleteTip = AppStrings.TtSubscriptionDelete
                });
            }
            var chipsView = this.FindControl<ItemsControl>("lstSubscriptions");
            _subscriptionChips = chips;
            if (chipsView != null) chipsView.ItemsSource = chips;
            Dispatcher.UIThread.Post(SyncSubscriptionChipClasses, DispatcherPriority.Background);

            var add = this.FindControl<Button>("btnSubscriptionAdd");
            if (add != null)
            {
                add.IsEnabled = _subscriptions.Count < AppSubscriptionStore.MaxSubscriptions;
                var addChip = this.FindControl<Border>("panSubscriptionAddChip");
                if (addChip != null) addChip.Classes.Set("disabled", !add.IsEnabled);
            }

            SetSubscriptionPoolToggle(SelectedSubscription()?.AddToPool == true);
            Dispatcher.UIThread.Post(UpdateSubscriptionScrollButton, DispatcherPriority.Background);
        }

        internal void AttachSubscriptionDrag()
        {
            if (_subscriptionDragHelper != null) return;
            var list = this.FindControl<ItemsControl>("lstSubscriptions");
            var scroller = this.FindControl<ScrollViewer>("subsScroller");
            if (list == null || scroller == null) return;
            _subscriptionDragHelper = new CrimsonX.Helpers.HorizontalDragReorderHelper(
                list, scroller, "SubscriptionDragHandle", OnSubscriptionReordered,
                () => _subscriptionDragMoved = true,
                () => Dispatcher.UIThread.Post(() => _subscriptionDragMoved = false, DispatcherPriority.Background));
        }

        private void OnSubscriptionReordered(int oldIndex, int newIndex)
        {
            if (_subscriptionBusy) return;
            if (oldIndex < 0 || oldIndex >= _subscriptionChips.Count) return;
            if (newIndex < 0 || newIndex >= _subscriptionChips.Count) return;
            if (oldIndex == newIndex) return;
            string movedId = _subscriptionChips[oldIndex].Id;
            if (string.IsNullOrEmpty(movedId)) return;
            var scroller = this.FindControl<ScrollViewer>("subsScroller");
            double offset = scroller?.Offset.X ?? 0;
            if (!AppSubscriptionStore.Move(movedId, newIndex)) return;
            SimpleLogger.Log($"[Subscriptions] Moved subscription {movedId} from {oldIndex} to {newIndex}.");
            ReloadSubscriptions();
            Dispatcher.UIThread.Post(() =>
            {
                var view = this.FindControl<ScrollViewer>("subsScroller");
                if (view != null)
                {
                    double max = Math.Max(0, view.Extent.Width - view.Viewport.Width);
                    view.Offset = new Vector(Math.Max(0, Math.Min(max, offset)), view.Offset.Y);
                }
                UpdateSubscriptionScrollButton();
            }, DispatcherPriority.Background);
        }

        private void SyncSubscriptionChipClasses()
        {
            var list = this.FindControl<ItemsControl>("lstSubscriptions");
            if (list == null) return;
            foreach (var border in list.GetVisualDescendants().OfType<Border>()
                         .Where(border => border.Classes.Contains("subChip")))
            {
                if (border.DataContext is not SubscriptionChipItem chip) continue;
                if (chip.IsSelected)
                {
                    if (!border.Classes.Contains("active")) border.Classes.Add("active");
                }
                else
                {
                    border.Classes.Remove("active");
                }
            }
        }

        internal void ReloadSubscriptionsFromStore()
        {
            _subscriptionsLoaded = false;
            if (SubscriptionsExpanded()) RefreshSubscriptions();
            else ReleaseSubscriptions();
            UpdateSubscriptionPingButtons();
        }

        internal void NotifySubscriptionsChanged()
        {
            if (_subscriptionBusy) return;
            _subscriptionsLoaded = false;
            if (SubscriptionsExpanded()) RefreshSubscriptions();
            else ReleaseSubscriptions();
            UpdateSubscriptionPingButtons();
        }

        private void ReloadSubscriptions()
        {
            _subscriptionsLoaded = false;
            if (SubscriptionsExpanded()) RefreshSubscriptions();
            else ReleaseSubscriptions();
            UpdateSubscriptionPingButtons();
        }

        internal void ReleaseSubscriptions()
        {
            CancelSubscriptionWork();
            ReleaseSubscriptionConfigs();
            _subscriptions.Clear();
            _subscriptionChips.Clear();
            _subscriptionsLoaded = false;
            _selectedSubscriptionId = "";
            var chips = this.FindControl<ItemsControl>("lstSubscriptions");
            if (chips != null) chips.ItemsSource = null;
            AppSubscriptionStore.ReleaseCache();
        }

        private void ReleaseSubscriptionConfigs()
        {
            _subscriptionConfigs.Clear();
            _subscriptionConfigRows.Clear();
            _subscriptionConfigCache.Clear();
            var list = this.FindControl<ListBox>("lstSubscriptionConfigs");
            if (list != null)
            {
                list.ItemsSource = null;
                list.IsVisible = false;
            }
            var empty = this.FindControl<StackPanel>("pnlSubscriptionEmpty");
            if (empty != null) empty.IsVisible = false;
        }

        private void SetSubscriptionPoolToggle(bool value)
        {
            var toggle = this.FindControl<ToggleButton>("togSubscriptionPool");
            if (toggle == null || toggle.IsChecked == value) return;
            _suppressSubscriptionPoolToggle = true;
            try { toggle.IsChecked = value; }
            finally { _suppressSubscriptionPoolToggle = false; }
        }

        private static string DisplayNameFor(AppSubscriptionEntry entry, int index)
        {
            string name = (entry.Name ?? "").Trim();
            return name.Length > 0 ? name : AppStrings.SubscriptionFallbackName(index + 1);
        }

        private static string ConfigLabelFor(string raw)
            => ConfigConverter.LabelFor((raw ?? "").Trim());

        private AppSubscriptionEntry? SelectedSubscription()
            => _subscriptions.FirstOrDefault(e => AppSubscriptionStore.SameId(e.Id, _selectedSubscriptionId));

        private void RefreshSubscriptionConfigs()
        {
            if (!SubscriptionsExpanded())
            {
                ReleaseSubscriptionConfigs();
                return;
            }
            AttachSubscriptionLocalInput();
            var entry = SelectedSubscription();
            var items = new List<SavedConfigItem>();
            Dictionary<string, SavedConfigItem>? cache = null;
            var currentKeys = new HashSet<string>(StringComparer.Ordinal);
            if (entry != null)
            {
                foreach (string cachedId in _subscriptionConfigCache.Keys
                             .Where(id => !AppSubscriptionStore.SameId(id, entry.Id)).ToList())
                {
                    _subscriptionConfigCache.Remove(cachedId);
                }
                if (!_subscriptionConfigCache.TryGetValue(entry.Id, out cache))
                {
                    cache = new Dictionary<string, SavedConfigItem>(StringComparer.Ordinal);
                    _subscriptionConfigCache[entry.Id] = cache;
                }
                foreach (string raw in AppSubscriptionStore.LoadConfigs(entry.Id))
                {
                    string text = (raw ?? "").Trim();
                    if (text.Length == 0) continue;
                    string key = SubscriptionConfigCacheKey(text);
                    if (!currentKeys.Add(key)) continue;
                    if (!cache.TryGetValue(key, out var item))
                    {
                        item = new SavedConfigItem();
                        cache[key] = item;
                    }
                    item.Raw = text;
                    item.Label = ConfigLabelFor(text);
                    item.Detail = text.Length > 300 ? text.Substring(0, 300) + "..." : text;
                    item.PingTip = AppStrings.TtSavedConfigsPing;
                    item.CopyTip = AppStrings.TtSavedConfigsCopy;
                    item.SaveTip = AppStrings.TtSubscriptionSaveConfig;
                    item.DeleteTip = AppStrings.TtSubscriptionConfigDelete;
                    item.CanEditProfile = true;
                    item.EditTip = AppStrings.TtSavedConfigEdit;
                    item.CanPing = !_subscriptionPingAllRunning
                        && !_subscriptionConfigPings.ContainsKey(SubscriptionPingKey(entry.Id, text));
                    items.Add(item);
                }
                foreach (string stale in cache.Keys.Where(k => !currentKeys.Contains(k)).ToList())
                    cache.Remove(stale);
            }
            _subscriptionConfigs = items;

            var rows = new List<SubscriptionConfigRow>((items.Count + 1) / 2);
            for (int i = 0; i < items.Count; i += 2)
            {
                rows.Add(new SubscriptionConfigRow
                {
                    Left = items[i],
                    Right = i + 1 < items.Count ? items[i + 1] : null
                });
            }
            _subscriptionConfigRows = rows;
            var list = this.FindControl<ListBox>("lstSubscriptionConfigs");
            if (list != null)
            {
                list.ItemsSource = rows;
                list.IsVisible = rows.Count > 0;
            }

            var empty = this.FindControl<StackPanel>("pnlSubscriptionEmpty");
            if (empty != null) empty.IsVisible = items.Count == 0;
            var emptyText = this.FindControl<TextBlock>("lblSubscriptionEmpty");
            if (emptyText != null)
            {
                AppStrings.Apply(emptyText, entry == null
                    ? AppStrings.SubscriptionsEmpty
                    : AppStrings.SubscriptionConfigsEmpty);
            }

            var refresh = this.FindControl<Button>("btnSubscriptionRefresh");
            if (refresh != null) refresh.IsEnabled = entry?.Kind == SubscriptionKind.Online;

            var actions = this.FindControl<Border>("pnlSubscriptionActions");
            if (actions != null) actions.IsVisible = entry != null;

            var localAdd = this.FindControl<Border>("pnlSubscriptionLocalAdd");
            if (localAdd != null)
            {
                bool local = entry?.Kind == SubscriptionKind.Local;
                localAdd.IsHitTestVisible = local;
                localAdd.IsEnabled = local;
                localAdd.MaxHeight = local ? 38 : 0;
                localAdd.Opacity = local ? 1 : 0;
            }
            string draftId = entry?.Kind == SubscriptionKind.Local ? entry.Id : "";
            if (!string.Equals(draftId, _subscriptionLocalDraftId, StringComparison.Ordinal))
            {
                _subscriptionLocalDraftId = draftId;
                var draft = this.FindControl<TextBox>("txtSubscriptionLocalConfigs");
                if (draft != null) draft.Text = "";
            }
        }

        private static string SubscriptionConfigCacheKey(string raw)
        {
            string text = (raw ?? "").Trim();
            string identity = XrayLinkParser.ConfigIdentity(text);
            return identity.Length > 0 ? identity : text;
        }

        private static string SubscriptionPingKey(string subscriptionId, string raw)
            => (subscriptionId ?? "") + "\u001f" + SubscriptionConfigCacheKey(raw);

        private void SetSubscriptionsExpanded(bool expanded)
        {
            var pan = this.FindControl<Border>("panSubscriptions");
            if (pan == null) return;
            _subscriptionsExpanded = expanded;
            if (expanded)
            {
                if (!_subscriptionsLoaded) RefreshSubscriptionChips();
                RefreshSubscriptionConfigs();
            }
            else
            {
                CancelSubscriptionWork();
                ReleaseSubscriptionConfigs();
            }
            var ico = this.FindControl<PathIcon>("icoSubscriptionsExpander");
            var panToggle = this.FindControl<Border>("panSubscriptionsToggle");
            var btnToggle = this.FindControl<Button>("btnSubscriptionsToggle");
            pan.MaxHeight = expanded ? 450 : 0;
            pan.Opacity = expanded ? 1 : 0;
            if (expanded) Dispatcher.UIThread.Post(SyncSubscriptionChipClasses, DispatcherPriority.Background);
            if (ico != null) ico.RenderTransform = new RotateTransform(expanded ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = expanded ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = expanded ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        }

        private void btnSubscriptionsToggle_Click(object? sender, RoutedEventArgs e)
        {
            var pan = this.FindControl<Border>("panSubscriptions");
            if (pan != null) SetSubscriptionsExpanded(pan.MaxHeight == 0);
        }

        internal void CancelSubscriptionWork() => CancelSubscriptionTests();

        private void CancelSubscriptionTests()
        {
            var op = _subscriptionOpCts;
            if (op != null)
            {
                try { op.Cancel(); } catch { }
            }
            foreach (var cts in _subscriptionConfigPings.Values.ToList())
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private async Task AbandonSubscriptionTestsAsync()
        {
            CancelSubscriptionTests();
            for (int i = 0; i < 100 && (_subscriptionBusy || _subscriptionConfigPings.Count > 0); i++)
                await Task.Delay(50);
        }

        private void SetSubscriptionBusy(bool busy)
        {
            _subscriptionBusy = busy;
        }

        private void UpdateSubscriptionPingButtons()
        {
            var tcp = this.FindControl<Button>("btnSubscriptionPingAll");
            var udp = this.FindControl<Button>("btnSubscriptionUdpPingAll");
            bool tcpActive = _subscriptionPingAllRunning && !_subscriptionPingAllUdp;
            bool udpActive = _subscriptionPingAllRunning && _subscriptionPingAllUdp;
            if (tcp != null)
            {
                tcp.IsEnabled = !_subscriptionPingAllRunning || tcpActive;
                AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionPingAll"), tcpActive ? AppStrings.Cancel : AppStrings.SubscriptionPingAll);
                AppStrings.ApplyToolTip(tcp, tcpActive ? AppStrings.TtSubscriptionPingCancel : AppStrings.TtSubscriptionPingAll);
            }
            if (udp != null)
            {
                udp.IsEnabled = !_subscriptionPingAllRunning || udpActive;
                AppStrings.Apply(this.FindControl<TextBlock>("lblSubscriptionUdpPingAll"), udpActive ? AppStrings.Cancel : AppStrings.SubscriptionUdpPingAll);
                AppStrings.ApplyToolTip(udp, udpActive ? AppStrings.TtSubscriptionPingCancel : AppStrings.TtSubscriptionUdpPingAll);
            }
        }

        private void RefreshSubscriptionConfigPingAvailability()
        {
            var entry = SelectedSubscription();
            foreach (var item in _subscriptionConfigs)
            {
                bool active = entry != null
                    && _subscriptionConfigPings.ContainsKey(SubscriptionPingKey(entry.Id, item.Raw));
                item.CanPing = !_subscriptionPingAllRunning && !active;
            }
        }

        private void EndSubscriptionOperation(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_subscriptionOpCts, cts)) _subscriptionOpCts = null;
            SetSubscriptionBusy(false);
        }

        private async void togSubscriptionPool_IsCheckedChanged(object? sender, RoutedEventArgs e)
        {
            if (_isInitializingSettings || _suppressSubscriptionPoolToggle) return;
            var toggle = sender as ToggleButton ?? this.FindControl<ToggleButton>("togSubscriptionPool");
            if (toggle == null) return;
            bool wanted = toggle.IsChecked == true;
            var entry = SelectedSubscription();
            if (entry == null)
            {
                SetSubscriptionPoolToggle(false);
                return;
            }
            if (_subscriptionBusy)
            {
                SetSubscriptionPoolToggle(entry.AddToPool);
                return;
            }

            var cfg = MainWindow.Instance?.Config;
            if (wanted && cfg != null && !cfg.HideSubscriptionPoolWarning)
            {
                var choice = await CrimsonX.Dialogs.SubscriptionPoolWarningDialog.ShowAsync(MainWindow.Instance, entry.Kind);
                if (choice == null || !choice.Enabled)
                {
                    SetSubscriptionPoolToggle(false);
                    return;
                }
                if (choice.DontShowAgain)
                {
                    cfg.HideSubscriptionPoolWarning = true;
                    MainWindow.Instance?.RequestConfigSave();
                }
            }

            if (!AppSubscriptionStore.SetAddToPool(entry.Id, wanted))
            {
                SetSubscriptionPoolToggle(entry.AddToPool);
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionPoolFailed, ToastKind.Error);
                return;
            }
            entry.AddToPool = wanted;
            SimpleLogger.Log(
                $"[Subscriptions] ADD TO THE POOL {(wanted ? "enabled" : "disabled")} for '{DisplayNameFor(entry, _subscriptions.IndexOf(entry))}' ({entry.Kind}).");
            MainWindow.Instance?.ShowToast(
                wanted ? AppStrings.ToastSubscriptionPoolEnabled : AppStrings.ToastSubscriptionPoolDisabled,
                ToastKind.Success);
        }

        private void SubscriptionAdd_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnUi("settings.subscription.add", AddSubscriptionAsync);

        private async Task AddSubscriptionAsync()
        {
            if (_subscriptionBusy) return;
            if (_subscriptions.Count >= AppSubscriptionStore.MaxSubscriptions)
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionFull, ToastKind.Error);
                return;
            }
            var result = await CrimsonX.Dialogs.SubscriptionEditorDialog.ShowAsync(null);
            if (result == null) return;
            switch (AppSubscriptionStore.Add(result.Kind, result.Name, result.Url, result.Configs, out string id))
            {
                case SubscriptionAddResult.Added:
                    _selectedSubscriptionId = id;
                    ReloadSubscriptions();
                    MainWindow.Instance?.ShowToast(
                        result.Kind == SubscriptionKind.Local && result.Configs.Count == 0
                            ? AppStrings.ToastSubscriptionAddedLocal
                            : string.Format(AppStrings.ToastSubscriptionAddedCount, result.Configs.Count),
                        ToastKind.Success);
                    SimpleLogger.Log(
                        $"[Subscriptions] Added {result.Kind} subscription '{result.Name}' with {result.Configs.Count} config(s).");
                    if (result.Kind == SubscriptionKind.Local)
                    {
                        Dispatcher.UIThread.Post(
                            () => this.FindControl<TextBox>("txtSubscriptionLocalConfigs")?.Focus(),
                            DispatcherPriority.Background);
                    }
                    break;
                case SubscriptionAddResult.DuplicateName:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionDuplicateName, ToastKind.Error);
                    break;
                case SubscriptionAddResult.DuplicateUrl:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionDuplicateUrl, ToastKind.Error);
                    break;
                case SubscriptionAddResult.Full:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionFull, ToastKind.Error);
                    break;
                default:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionNoConfigs, ToastKind.Error);
                    break;
            }
        }

        private void SubscriptionLocalImport_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.local-import", ImportLocalSubscriptionConfigAsync);

        private async Task ImportLocalSubscriptionConfigAsync()
        {
            string text = await PickConfigFileTextAsync();
            if (text.Length == 0) return;
            TryAddLocalConfigs(text, clearBox: false);
        }

        private void SubscriptionLocalBuild_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.local-build", BuildLocalSubscriptionConfigAsync);

        private async Task BuildLocalSubscriptionConfigAsync()
        {
            string raw = await CrimsonX.Dialogs.ConfigBuilderDialog.ShowAsync("", ConfigBuilderScope.SavedPool);
            if (string.IsNullOrWhiteSpace(raw)) return;
            TryAddLocalConfigs(raw, clearBox: false);
        }

        private void SubscriptionLocalEdit_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.local-edit", EditLocalSubscriptionConfigAsync);

        private async Task EditLocalSubscriptionConfigAsync()
        {
            var box = this.FindControl<TextBox>("txtSubscriptionLocalConfigs");
            string existing = (box?.Text ?? "").Trim();
            if (existing.Length == 0)
            {
                MainWindow.Instance?.ShowToast(AppStrings.CustomProxyEmpty, ToastKind.Error);
                box?.Focus();
                return;
            }
            string? edited = await ShowConfigEditorAsync(existing, ConfigBuilderScope.SavedPool);
            if (string.IsNullOrWhiteSpace(edited)) return;
            if (box != null)
            {
                box.Text = edited.Trim();
                box.Focus();
            }
        }

        private void SubscriptionLocalAdd_Click(object? sender, RoutedEventArgs e)
        {
            var box = this.FindControl<TextBox>("txtSubscriptionLocalConfigs");
            TryAddLocalConfigs(box?.Text ?? "", clearBox: true);
        }

        private void TryAddLocalConfigs(string source, bool clearBox)
        {
            if (_subscriptionBusy) return;
            var entry = SelectedSubscription();
            if (entry == null || entry.Kind != SubscriptionKind.Local) return;
            var parsed = SubscriptionLocalParser.Parse(source);
            if (parsed.InvalidCount > 0)
            {
                MainWindow.Instance?.ShowToast(
                    string.Format(AppStrings.SubscriptionEditorErrorLocalInvalid, parsed.InvalidCount),
                    ToastKind.Error);
                return;
            }
            if (parsed.Configs.Count == 0)
            {
                MainWindow.Instance?.ShowToast(AppStrings.SubscriptionEditorErrorLocalEmpty, ToastKind.Error);
                return;
            }

            var current = AppSubscriptionStore.LoadConfigs(entry.Id);
            var known = new HashSet<string>(
                current.Select(SubscriptionConfigCacheKey), StringComparer.Ordinal);
            var additions = parsed.Configs
                .Where(config => known.Add(SubscriptionConfigCacheKey(config)))
                .ToList();
            if (additions.Count == 0)
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigsDuplicate, ToastKind.Error);
                return;
            }
            var combined = new List<string>(current);
            combined.AddRange(additions);
            var outcome = AppSubscriptionStore.Update(entry.Id, entry.Name, entry.Url, combined, out _);
            if (outcome != SubscriptionUpdateResult.Updated && outcome != SubscriptionUpdateResult.Unchanged)
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigDeleteFailed, ToastKind.Error);
                return;
            }
            if (clearBox)
            {
                var box = this.FindControl<TextBox>("txtSubscriptionLocalConfigs");
                if (box != null) box.Text = "";
            }
            ReloadSubscriptions();
            MainWindow.Instance?.ShowToast(
                string.Format(AppStrings.ToastSubscriptionConfigsAdded, additions.Count), ToastKind.Success);
            SimpleLogger.Log(
                $"[Subscriptions] Added {additions.Count} config(s) to local subscription '{entry.Name}'.");
        }

        private void SubscriptionConfigDelete_Click(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.config-delete",
                () => DeleteSubscriptionConfigAsync(item));
        }

        private async Task DeleteSubscriptionConfigAsync(SavedConfigItem item)
        {
            await AbandonSubscriptionTestsAsync();
            var entry = SelectedSubscription();
            if (entry == null) return;
            string removeKey = SubscriptionConfigCacheKey(item.Raw);
            var current = AppSubscriptionStore.LoadConfigs(entry.Id);
            var remaining = current
                .Where(config => !string.Equals(SubscriptionConfigCacheKey(config), removeKey, StringComparison.Ordinal))
                .ToList();
            if (remaining.Count == current.Count) return;
            if (_subscriptionConfigCache.TryGetValue(entry.Id, out var cache))
                cache.Remove(removeKey);
            var outcome = AppSubscriptionStore.Update(entry.Id, entry.Name, entry.Url, remaining, out _);
            if (outcome != SubscriptionUpdateResult.Updated && outcome != SubscriptionUpdateResult.Unchanged)
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigDeleteFailed, ToastKind.Error);
                return;
            }
            ReloadSubscriptions();
            MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigDeleted, ToastKind.Success);
            SimpleLogger.Log(
                $"[Subscriptions] Removed one config from '{entry.Name}'; {remaining.Count} remaining.");
        }

        private void SubscriptionEdit_Click(object? sender, RoutedEventArgs e)
        {
            if (_subscriptionBusy) return;
            if ((sender as Control)?.DataContext is not SubscriptionChipItem chip) return;
            CrimsonX.Services.BackgroundTask.RunOnUi("settings.subscription.edit", () => EditSubscriptionAsync(chip.Id));
        }

        private async Task EditSubscriptionAsync(string id)
        {
            if (_subscriptionBusy) return;
            var entry = _subscriptions.FirstOrDefault(e => AppSubscriptionStore.SameId(e.Id, id))
                        ?? AppSubscriptionStore.FindMeta(id);
            if (entry == null) return;
            var existingConfigs = AppSubscriptionStore.LoadConfigs(entry.Id);
            var result = await CrimsonX.Dialogs.SubscriptionEditorDialog.ShowAsync(entry, existingConfigs);
            if (result == null) return;
            switch (AppSubscriptionStore.Update(id, result.Name, result.Url, result.Configs, out bool changed))
            {
                case SubscriptionUpdateResult.Updated:
                    ReloadSubscriptions();
                    MainWindow.Instance?.ShowToast(
                        string.Format(AppStrings.ToastSubscriptionUpdatedCount, result.Configs.Count), ToastKind.Success);
                    SimpleLogger.Log(
                        $"[Subscriptions] Updated subscription '{result.Name}' as {result.Kind} with {result.Configs.Count} config(s).");
                    break;
                case SubscriptionUpdateResult.Unchanged:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionUnchanged, ToastKind.Success);
                    break;
                case SubscriptionUpdateResult.DuplicateName:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionDuplicateName, ToastKind.Error);
                    break;
                case SubscriptionUpdateResult.DuplicateUrl:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionDuplicateUrl, ToastKind.Error);
                    break;
                case SubscriptionUpdateResult.NotFound:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionNotFound, ToastKind.Error);
                    break;
                default:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionNoConfigs, ToastKind.Error);
                    break;
            }
        }

        private void SubscriptionSelect_Click(object? sender, RoutedEventArgs e)
        {
            if (_subscriptionDragMoved)
            {
                _subscriptionDragMoved = false;
                return;
            }
            if (_subscriptionBusy && !_subscriptionPingAllRunning) return;
            if ((sender as Control)?.DataContext is not SubscriptionChipItem chip) return;
            if (AppSubscriptionStore.SameId(chip.Id, _selectedSubscriptionId)) return;
            _selectedSubscriptionId = chip.Id;
            foreach (var item in _subscriptionChips)
                item.IsSelected = AppSubscriptionStore.SameId(item.Id, _selectedSubscriptionId);
            SyncSubscriptionChipClasses();
            SetSubscriptionPoolToggle(SelectedSubscription()?.AddToPool == true);
            RefreshSubscriptionConfigs();
        }

        private void SubscriptionRefreshAll_Click(object? sender, RoutedEventArgs e)
            => CrimsonX.Services.BackgroundTask.RunOnUi("settings.subscription.refresh", RefreshSubscriptionWithAbandonAsync);

        private async Task RefreshSubscriptionWithAbandonAsync()
        {
            await AbandonSubscriptionTestsAsync();
            await RefreshSelectedSubscriptionAsync();
        }

        private async Task RefreshSelectedSubscriptionAsync()
        {
            if (_subscriptionBusy) return;
            var entry = SelectedSubscription();
            if (entry == null) return;
            if (entry.Kind != SubscriptionKind.Online) return;
            if (MainWindow.Instance?.Config == null) return;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _subscriptionOpCts = cts;
            SetSubscriptionBusy(true);
            try
            {
                SimpleLogger.Log($"[Subscriptions] Refreshing online subscription '{entry.Name}' from its link.");
                var result = await SubscriptionFeed.FetchAsync(entry.Url, cts.Token);
                if (!result.Ok)
                {
                    MainWindow.Instance?.ShowToast(WithReason(AppStrings.ToastSubscriptionFetchFailed, result.Error), ToastKind.Error);
                    return;
                }
                string name = string.IsNullOrWhiteSpace(entry.Name) ? result.Name : entry.Name;
                if (string.IsNullOrWhiteSpace(name)) name = entry.Url;
                var outcome = AppSubscriptionStore.Update(entry.Id, name, entry.Url, result.Configs, out bool changed);
                if (outcome != SubscriptionUpdateResult.Updated && outcome != SubscriptionUpdateResult.Unchanged)
                {
                    MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionNoConfigs, ToastKind.Error);
                    return;
                }
                ReloadSubscriptions();
                SimpleLogger.Log(
                    $"[Subscriptions] Refreshed '{name}': {result.Configs.Count} config(s), {(changed ? "stored list replaced" : "unchanged")}.");
                MainWindow.Instance?.ShowToast(
                    changed
                        ? string.Format(AppStrings.ToastSubscriptionUpdatedCount, result.Configs.Count)
                        : AppStrings.ToastSubscriptionUnchanged,
                    ToastKind.Success);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionFetchFailed, ToastKind.Error);
            }
            finally
            {
                EndSubscriptionOperation(cts);
            }
        }

        private void SubscriptionDelete_Click(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SubscriptionChipItem chip) return;
            CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.delete",
                () => DeleteSubscriptionAsync(chip));
        }

        private async Task DeleteSubscriptionAsync(SubscriptionChipItem chip)
        {
            int configCount = AppSubscriptionStore.FindMeta(chip.Id)?.ConfigCount ?? 0;
            if (configCount > 0 && !await ConfirmSubscriptionRemovalAsync(chip.DisplayName, configCount))
            {
                SimpleLogger.Log($"[Subscriptions] Removal of '{chip.DisplayName}' cancelled.");
                return;
            }
            await AbandonSubscriptionTestsAsync();
            if (!AppSubscriptionStore.Remove(chip.Id))
            {
                SimpleLogger.Log("[Subscriptions] The subscription was not in the store");
                return;
            }
            _subscriptionConfigCache.Remove(chip.Id);
            if (AppSubscriptionStore.SameId(chip.Id, _selectedSubscriptionId)) _selectedSubscriptionId = "";
            SimpleLogger.Log($"[Subscriptions] Removed {chip.Kind} subscription '{chip.DisplayName}'.");
            ReloadSubscriptions();
            MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionRemoved, ToastKind.Success);
        }

        private async Task<bool> ConfirmSubscriptionRemovalAsync(string displayName, int configCount)
        {
            var owner = MainWindow.Instance;
            if (owner == null) return false;
            try
            {
                var dialog = new CrimsonX.Dialogs.ConfirmDialog(
                    AppStrings.SubscriptionDeleteConfirmTitle,
                    string.Format(AppStrings.SubscriptionDeleteConfirmMessage, displayName, configCount),
                    AppStrings.Yes,
                    AppStrings.No);
                return await dialog.ShowDialog<string>(owner) == "Yes";
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                return false;
            }
        }

        private static string WithReason(string prefix, string reason)
            => string.IsNullOrWhiteSpace(reason) ? prefix : prefix + ": " + reason;

        private void SubscriptionPingAll_Click(object? sender, RoutedEventArgs e)
            => BeginOrCancelSubscriptionPing(false);

        private void SubscriptionUdpPingAll_Click(object? sender, RoutedEventArgs e)
            => BeginOrCancelSubscriptionPing(true);

        private void BeginOrCancelSubscriptionPing(bool udp)
        {
            if (_subscriptionPingAllRunning)
            {
                CancelSubscriptionTests();
                return;
            }
            CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.ping", () => PingAllSubscriptionsAsync(udp));
        }

        private static bool CanBatchPingSubscriptionConfig(SavedConfigItem item)
            => item != null && !ConfigConverter.TryTunnel(item.Raw, out _, out _);

        private async Task PingAllSubscriptionsAsync(bool udp)
        {
            if (_subscriptionBusy) return;
            var cfg = MainWindow.Instance?.Config;
            var entry = SelectedSubscription();
            if (cfg == null || entry == null) return;
            var allItems = new List<SavedConfigItem>(_subscriptionConfigs);
            if (allItems.Count == 0) return;
            string subName = DisplayNameFor(entry, _subscriptions.IndexOf(entry));
            string mode = udp ? "UDP" : "TCP";
            var items = allItems.Where(CanBatchPingSubscriptionConfig).ToList();
            int skippedTunnels = allItems.Count - items.Count;
            if (skippedTunnels > 0)
                SimpleLogger.Log($"[Subscriptions] {mode} PING ALL skipping {skippedTunnels} tunnel config(s) from '{subName}'.");
            if (items.Count == 0)
            {
                MainWindow.Instance?.ShowToast(
                    string.Format(AppStrings.ToastSubscriptionPingTunnelsSkipped, skippedTunnels),
                    ToastKind.Info);
                return;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            _subscriptionOpCts = cts;
            _subscriptionPingAllRunning = true;
            _subscriptionPingAllUdp = udp;
            SetSubscriptionBusy(true);
            UpdateSubscriptionPingButtons();
            RefreshSubscriptionConfigPingAvailability();
            int answered = 0;
            SimpleLogger.Log(
                $"[Subscriptions] {mode} PING ALL started for '{subName}' ({entry.Kind}): {items.Count} config(s), {skippedTunnels} tunnel config(s) skipped, {SubscriptionPingBatchSize} per xray instance, warm-up + 1 sample.");
            try
            {
                string adapterIp = XrayConfigWriter.ProbeAdapter(cfg).Ip;
                int batchNumber = 0;
                int totalBatches = (items.Count + SubscriptionPingBatchSize - 1) / SubscriptionPingBatchSize;
                for (int start = 0; start < items.Count; start += SubscriptionPingBatchSize)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    int offset = start;
                    int count = Math.Min(SubscriptionPingBatchSize, items.Count - start);
                    var links = new List<string>(count);
                    for (int i = 0; i < count; i++) links.Add(items[start + i].Raw);
                    batchNumber++;
                    SimpleLogger.Log(
                        $"[Subscriptions] '{subName}' batch {batchNumber}/{totalBatches}: testing {count} config(s) through one xray instance.");
                    Action<int, ConfigTestResult> onResult = (index, result)
                        => ApplySubscriptionPingResult(items, offset, index, result, udp);
                    ConfigTestResult[] results = udp
                        ? await ConfigTester.TestUdpBatchAsync(links, cfg, cts.Token, adapterIp, measureHttpPing: false, stun: true, warmUpFirst: true, onResult: onResult, probeAttempts: 1, useConfiguredAdapter: false)
                        : await ConfigTester.TestTcpBatchAsync(links, cfg, cts.Token, adapterIp, onResult: onResult, probeAttempts: 1, useConfiguredAdapter: false);
                    for (int i = 0; i < count && i < results.Length; i++)
                    {
                        var result = results[i];
                        if (result != null && result.Success && result.Ping > 0 && (!udp || result.UdpOk)) answered++;
                    }
                }
                SimpleLogger.Log(
                    $"[Subscriptions] {mode} PING ALL finished for '{subName}': {answered}/{items.Count} config(s) answered, {skippedTunnels} tunnel config(s) skipped.");
                string done = string.Format(AppStrings.ToastSubscriptionPingDone, answered, items.Count);
                if (skippedTunnels > 0)
                    done += "  " + string.Format(AppStrings.ToastSubscriptionPingTunnelsSkipped, skippedTunnels);
                MainWindow.Instance?.ShowToast(done, answered > 0 ? ToastKind.Success : ToastKind.Error);
            }
            catch (OperationCanceledException)
            {
                SimpleLogger.Log($"[Subscriptions] {mode} PING ALL cancelled for '{subName}'.");
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionPingFailed, ToastKind.Error);
            }
            finally
            {
                _subscriptionPingAllRunning = false;
                _subscriptionPingAllUdp = false;
                RefreshSubscriptionConfigPingAvailability();
                UpdateSubscriptionPingButtons();
                EndSubscriptionOperation(cts);
            }
        }

        private static void ApplySubscriptionPingResult(
            List<SavedConfigItem> items, int offset, int index, ConfigTestResult? result, bool udp)
        {
            int rowIndex = offset + index;
            if (rowIndex < 0 || rowIndex >= items.Count) return;
            var row = items[rowIndex];
            bool alive = result != null && result.Success && result.Ping > 0 && (!udp || result.UdpOk);
            long ping = alive ? result.Ping : -1;
            Dispatcher.UIThread.Post(() => row.SetPing(ping, compact: true));
        }

        private void SubscriptionConfigPing_Click(object? sender, RoutedEventArgs e)
        {
            if (_subscriptionBusy || _subscriptionPingAllRunning) return;
            if ((sender as Control)?.DataContext is not SavedConfigItem item || !item.CanPing) return;
            CrimsonX.Services.BackgroundTask.RunOnUi("settings.subscription.ping-one", () => PingSubscriptionConfigAsync(item));
        }

        private async Task PingSubscriptionConfigAsync(SavedConfigItem item)
        {
            var cfg = MainWindow.Instance?.Config;
            var entry = SelectedSubscription();
            if (cfg == null || entry == null) return;
            string key = SubscriptionPingKey(entry.Id, item.Raw);
            if (_subscriptionConfigPings.ContainsKey(key)) return;
            using var cts = new CancellationTokenSource(15000);
            _subscriptionConfigPings[key] = cts;
            RefreshSubscriptionConfigPingAvailability();
            string subName = DisplayNameFor(entry, _subscriptions.IndexOf(entry));
            SimpleLogger.Log($"[Subscriptions] Pinging '{item.Label}' from '{subName}'.");
            try
            {
                var adapter = XrayConfigWriter.ProbeAdapter(cfg);
                var res = await CustomConfigPinger.ProbeAsync(item.Raw, cfg, adapter.Name, adapter.Ip, cts.Token, useConfiguredAdapter: false);
                bool measured = res != null && res.Measured;
                long ping = measured ? res.Ping : -1;
                bool timedOut = !measured && res != null && res.TimedOut;
                item.SetPing(ping, res != null && res.IsTcpPing);
                SimpleLogger.Log(measured
                    ? $"[Subscriptions] '{item.Label}' from '{subName}' answered in {ping} ms."
                    : $"[Subscriptions] '{item.Label}' from '{subName}' did not answer.");
                string msg = measured ? res.Text(item.Label)
                           : timedOut ? AppStrings.CustomProxyNoResponse
                           : AppStrings.InvalidConfig + ReasonOf(res);
                MainWindow.Instance?.ShowToast(msg, measured ? ToastKind.Success : ToastKind.Error);
            }
            catch (OperationCanceledException)
            {
                SimpleLogger.Log($"[Subscriptions] Pinging '{item.Label}' from '{subName}' was canceled.");
            }
            catch (Exception ex)
            {
                SimpleLogger.Log(ex);
                MainWindow.Instance?.ShowToast(AppStrings.InvalidConfig, ToastKind.Error);
            }
            finally
            {
                _subscriptionConfigPings.Remove(key);
                RefreshSubscriptionConfigPingAvailability();
            }
        }

        private void SubscriptionConfigLabelEdit_KeyDown(object? sender, KeyEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            if (e.Key == Key.Enter)
            {
                CommitSubscriptionConfigRename(item);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                item.IsRenaming = false;
                e.Handled = true;
            }
        }

        private void SubscriptionConfigLabelEdit_LostFocus(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is SavedConfigItem item)
                CommitSubscriptionConfigRename(item);
        }

        private void CommitSubscriptionConfigRename(SavedConfigItem item)
        {
            if (!item.IsRenaming) return;
            item.IsRenaming = false;
            string name = (item.EditLabel ?? "").Trim();
            if (name.Length == 0 || string.Equals(name, item.Label, StringComparison.Ordinal)) return;
            var entry = SelectedSubscription();
            if (entry == null) return;
            CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.config-rename",
                () => RenameSubscriptionConfigAsync(entry.Id, item, name));
        }

        private async Task RenameSubscriptionConfigAsync(string subscriptionId, SavedConfigItem item, string name)
        {
            await AbandonSubscriptionTestsAsync();
            var entry = _subscriptions.FirstOrDefault(e => AppSubscriptionStore.SameId(e.Id, subscriptionId))
                        ?? AppSubscriptionStore.FindMeta(subscriptionId);
            if (entry == null) return;
            string oldRaw = item.Raw;
            if (!ConfigConverter.TryWithLabel(oldRaw, name, out string renamed)
                || string.Equals(renamed, oldRaw, StringComparison.Ordinal))
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigRenameFailed, ToastKind.Error);
                return;
            }
            string oldKey = SubscriptionConfigCacheKey(oldRaw);
            var configs = AppSubscriptionStore.LoadConfigs(entry.Id);
            int index = configs.FindIndex(config =>
                string.Equals(config, oldRaw, StringComparison.Ordinal)
                || string.Equals(SubscriptionConfigCacheKey(config), oldKey, StringComparison.Ordinal));
            if (index < 0) return;
            var outcome = AppSubscriptionStore.RenameConfig(entry.Id, oldRaw, renamed);
            if (outcome != SubscriptionUpdateResult.Updated && outcome != SubscriptionUpdateResult.Unchanged)
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigRenameFailed, ToastKind.Error);
                return;
            }
            ReloadSubscriptions();
            MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigRenamed, ToastKind.Success);
            SimpleLogger.Log(
                $"[Subscriptions] Renamed a config in '{entry.Name}' to '{name}'.");
        }

        private void SubscriptionConfigEdit_Click(object? sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (_subscriptionBusy) return;
            if ((sender as Control)?.DataContext is not SavedConfigItem item || !item.CanEditProfile) return;
            var entry = SelectedSubscription();
            if (entry == null) return;
            CrimsonX.Services.BackgroundTask.RunOnUi(
                "settings.subscription.config-edit",
                () => EditSubscriptionConfigAsync(entry.Id, item));
        }

        private async Task EditSubscriptionConfigAsync(string subscriptionId, SavedConfigItem item)
        {
            await AbandonSubscriptionTestsAsync();
            var entry = _subscriptions.FirstOrDefault(e => AppSubscriptionStore.SameId(e.Id, subscriptionId))
                        ?? AppSubscriptionStore.FindMeta(subscriptionId);
            if (entry == null) return;
            string oldRaw = item.Raw;
            string? edited = await ShowConfigEditorAsync(oldRaw, ConfigBuilderScope.SavedPool, item.Label);
            if (string.IsNullOrWhiteSpace(edited)) return;
            string newRaw = edited.Trim();
            if (string.Equals(newRaw, oldRaw, StringComparison.Ordinal)) return;
            var outcome = AppSubscriptionStore.ReplaceConfig(entry.Id, oldRaw, newRaw);
            if (outcome == SubscriptionUpdateResult.Unchanged) return;
            if (outcome != SubscriptionUpdateResult.Updated)
            {
                MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigEditFailed, ToastKind.Error);
                return;
            }
            ReloadSubscriptions();
            MainWindow.Instance?.ShowToast(AppStrings.ToastSubscriptionConfigUpdated, ToastKind.Success);
            SimpleLogger.Log("[Subscriptions] Edited a subscription config.");
        }

        private void SubscriptionConfigSave_Click(object? sender, RoutedEventArgs e)
        {
            if (_subscriptionBusy) return;
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            switch (AppCustomConfigStore.Store(cfg, item.Raw, out string label, out string reason))
            {
                case CustomConfigSaveResult.Saved:
                case CustomConfigSaveResult.Updated:
                    MainWindow.Instance?.ShowToast($"{AppStrings.ToastCustomProxySaved}: {label}", ToastKind.Success);
                    RefreshSavedConfigs();
                    break;
                case CustomConfigSaveResult.PoolFull:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastCustomProxyPoolFull, ToastKind.Error);
                    break;
                default:
                    MainWindow.Instance?.ShowToast(AppStrings.ToastConfigUnreadable + ConfigValidator.RefusalSuffix(reason), ToastKind.Error);
                    break;
            }
        }

        private void SubscriptionConfigCopy_Click(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not SavedConfigItem item) return;
            CrimsonX.Services.BackgroundTask.RunOnUi("settings.subscription.copy", () => CopySavedConfigAsync(item));
        }
        private void SubscriptionsScroller_ScrollChanged(object? sender, ScrollChangedEventArgs e)
            => UpdateSubscriptionScrollButton();

        private void SubscriptionsScroller_SizeChanged(object? sender, SizeChangedEventArgs e)
            => UpdateSubscriptionScrollButton();

        private void SubscriptionsChips_SizeChanged(object? sender, SizeChangedEventArgs e)
            => UpdateSubscriptionScrollButton();

        private void SubscriptionScroll_Click(object? sender, RoutedEventArgs e)
        {
            var scroller = this.FindControl<ScrollViewer>("subsScroller");
            if (scroller == null) return;
            double max = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
            if (max <= 0.5) return;
            bool atEnd = scroller.Offset.X >= max - 0.5;
            bool atStart = scroller.Offset.X <= 0.5;
            int direction = atEnd ? -1 : atStart ? 1 : _subscriptionScrollDirection;
            ScrollSubscriptionsBy(direction);
        }

        private void ScrollSubscriptionsBy(int direction)
        {
            var scroller = this.FindControl<ScrollViewer>("subsScroller");
            if (scroller == null) return;
            double max = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
            if (max <= 0.5) return;
            double step = Math.Max(80, scroller.Viewport.Width * 0.75);
            _subscriptionScrollTarget = Math.Max(0, Math.Min(max, scroller.Offset.X + direction * step));
            _subscriptionScrollTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _subscriptionScrollTimer.Tick -= SubscriptionScrollTimer_Tick;
            _subscriptionScrollTimer.Tick += SubscriptionScrollTimer_Tick;
            _subscriptionScrollTimer.Start();
        }

        private void SubscriptionScrollTimer_Tick(object? sender, EventArgs e)
        {
            var scroller = this.FindControl<ScrollViewer>("subsScroller");
            if (scroller == null)
            {
                _subscriptionScrollTimer?.Stop();
                return;
            }
            double current = scroller.Offset.X;
            double diff = _subscriptionScrollTarget - current;
            if (Math.Abs(diff) < 0.5)
            {
                scroller.Offset = new Vector(_subscriptionScrollTarget, scroller.Offset.Y);
                _subscriptionScrollTimer?.Stop();
                UpdateSubscriptionScrollButton();
                return;
            }
            scroller.Offset = new Vector(current + diff * 0.28, scroller.Offset.Y);
        }

        private void UpdateSubscriptionScrollButton()
        {
            var scroller = this.FindControl<ScrollViewer>("subsScroller");
            var button = this.FindControl<Button>("btnSubscriptionScroll");
            if (scroller == null || button == null) return;
            double max = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
            bool overflow = max > 0.5;
            button.IsVisible = overflow;
            if (!overflow)
            {
                _subscriptionScrollDirection = 1;
                if (scroller.Offset.X > 0.5)
                    scroller.Offset = new Vector(0, scroller.Offset.Y);
                return;
            }
            bool atEnd = scroller.Offset.X >= max - 0.5;
            bool atStart = scroller.Offset.X <= 0.5;
            if (atEnd) _subscriptionScrollDirection = -1;
            else if (atStart) _subscriptionScrollDirection = 1;
            bool showLeft = _subscriptionScrollDirection < 0;
            var leftIcon = this.FindControl<PathIcon>("icoSubscriptionScrollLeft");
            var rightIcon = this.FindControl<PathIcon>("icoSubscriptionScrollRight");
            if (leftIcon != null) leftIcon.IsVisible = showLeft;
            if (rightIcon != null) rightIcon.IsVisible = !showLeft;
            AppStrings.ApplyToolTip(button, showLeft ? AppStrings.TtSubscriptionScrollLeft : AppStrings.TtSubscriptionScrollRight);
        }
    }
}



