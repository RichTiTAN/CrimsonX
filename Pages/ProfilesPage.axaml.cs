/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using CrimsonX.Models;
using CrimsonX.Services;
using CrimsonX.Services.Proton;
using AS = CrimsonX.Localization.AppStrings;

namespace CrimsonX.Pages;

public sealed class ProfileViewModel
{
    public string ProfileId { get; init; } = "";
    public string Name { get; init; } = "";
    public IBrush ColorBrush { get; init; } = new SolidColorBrush(Color.Parse("#68D391"));
    public bool IsActive { get; init; }
    public bool IsPinned { get; init; }
    public bool CanDelete { get; init; }
    public string EditTooltip => AS.EditTooltip;
    public string DeleteTooltip => AS.Delete;
    public string PinTooltip => AS.PinUnpin;
    public string EnableTooltip => IsActive ? AS.ProfilesDisableTip : AS.ProfilesEnableTip;
}

public partial class ProfilesPage : UserControl
{
    public static ProfilesPage? Instance { get; private set; }

    private const double ProfilesTopGap = 10;
    private const double ProfilesBottomGap = 16;

    private static readonly Dictionary<string, IBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] EntryPathValues = { ProfilePaths.Default, ProfilePaths.Warp, ProfilePaths.Custom, ProfilePaths.Proton };
    private static readonly string[] EngineValues = { WarpEngines.Usque, WarpEngines.Aether };

    private readonly ObservableCollection<ProfileViewModel> _rows = new();
    private readonly Dictionary<string, string> _configRaw = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<AppCustomConfigEntry>> _configPool = new(StringComparer.Ordinal);

    private string[] _entryPaths = EntryPathValues;
    private string[] _middlePaths = { ProfilePaths.None };
    private string[] _exitPaths = { ProfilePaths.None };

    private bool _isReady;
    private bool _syncing;
    private bool _isClosing;
    private int _editorVersion;
    private string _editingId = "";
    private string _editingColor = "#68D391";
    private Avalonia.Controls.Panel? _defaultEditorParent;
    private Border? _hiddenProfileWrapper;
    private bool _nameTouched;
    private string _autoName = "";
    private bool _settingName;
    private bool _renamingName;
    private bool _colorPopupOpen;
    private int _colorPopupVersion;
    private double _readoutInset;
    private CrimsonX.Helpers.DragReorderHelper? _dragHelper;

    private AppConfig _cfg => MainWindow.Instance.Config;

    private ConfigBoxPresenter? _configBoxes;

    private ConfigBoxPresenter ConfigBoxes => _configBoxes ??= new ConfigBoxPresenter(ReadConfigRaw, WriteConfigRaw, CrimsonX.Services.ConfigConverter.LabelFor);

    public ProfilesPage()
    {
        InitializeComponent();
        Instance = this;
        ApplyLanguage();
        var lst = this.FindControl<ItemsControl>("lstProfiles");
        if (lst != null) lst.ItemsSource = _rows;
        ConfigBoxes.Attach("cbEntryConfig", this.FindControl<Control>("cbEntryConfig"));
        ConfigBoxes.Attach("cbMiddleConfig", this.FindControl<Control>("cbMiddleConfig"));
        ConfigBoxes.Attach("cbExitConfig", this.FindControl<Control>("cbExitConfig"));
        BuildColorOptions();
        ConnectionProfileService.EnsureLoaded();
        _isReady = true;
        RefreshList();
        var scroller = this.FindControl<ScrollViewer>("Scroller");
        if (scroller != null) scroller.SizeChanged += (_, _) => ApplyProfilesCenter();
        var stack = this.FindControl<StackPanel>("panProfilesStack");
        if (stack != null) stack.SizeChanged += (_, _) => ApplyProfilesCenter();
        ProtonLocations.Changed += OnProtonLocationsChanged;
        CountryExitFeed.Changed += OnCountryFeedChanged;
        ConnectionProfileService.Changed += OnProfilesChanged;
    }

    protected override void OnAttachedToVisualTree(global::Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_dragHelper == null)
        {
            var lst = this.FindControl<ItemsControl>("lstProfiles");
            if (lst != null) _dragHelper = new CrimsonX.Helpers.DragReorderHelper(lst, "DragHandle", OnProfileReordered);
        }
        ApplyProfilesCenter();
    }

    protected override void OnDetachedFromVisualTree(global::Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _dragHelper?.Detach();
        _dragHelper = null;
    }

    private void OnProfileReordered(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _rows.Count || newIndex < 0 || newIndex >= _rows.Count) return;
        string movedId = _rows[oldIndex].ProfileId;
        string targetId = _rows[newIndex].ProfileId;
        var list = ConnectionProfileService.Profiles;
        int actualOld = list.FindIndex(profile => profile.Id == movedId);
        int actualNew = list.FindIndex(profile => profile.Id == targetId);
        if (actualOld < 0 || actualNew < 0) return;
        var moved = list[actualOld];
        list.RemoveAt(actualOld);
        list.Insert(actualNew, moved);
        var normalized = list.OrderBy(profile => !profile.IsPinned).ToList();
        list.Clear();
        foreach (var profile in normalized) list.Add(profile);
        ConnectionProfileService.SaveProfiles();
        ApplyReorderedRows();
    }

    private void ApplyReorderedRows()
    {
        var wanted = ConnectionProfileService.Profiles.Select(profile => profile.Id).ToList();
        if (wanted.Count != _rows.Count) { RefreshList(); return; }
        for (int slot = 0; slot < wanted.Count; slot++)
        {
            if (string.Equals(_rows[slot].ProfileId, wanted[slot], StringComparison.Ordinal)) continue;
            int from = -1;
            for (int i = slot + 1; i < _rows.Count; i++)
            {
                if (!string.Equals(_rows[i].ProfileId, wanted[slot], StringComparison.Ordinal)) continue;
                from = i;
                break;
            }
            if (from < 0) { RefreshList(); return; }
            _rows.Move(from, slot);
        }
    }

    internal void ReleaseTransientData()
    {
        CloseColorPopupInstant();
        _configPool.Clear();
        BrushCache.Clear();
        _protonValues = new[] { ProfilePaths.RandomLocation };
        _exitLocationValues = new[] { ProfilePaths.RandomLocation };
        if (string.IsNullOrEmpty(_editingId) && !_isClosing) _rows.Clear();
        ConnectionProfileService.Release();
    }

    private void OnProfilesChanged()
    {
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) SyncFromService();
        else global::Avalonia.Threading.Dispatcher.UIThread.Post(SyncFromService);
    }

    public void SyncFromService()
    {
        RefreshList();
    }

    internal void SetReadoutInset(double barHeight)
    {
        _readoutInset = barHeight > 0 ? barHeight : 0;
        ApplyProfilesCenter();
        var scroller = this.FindControl<ScrollViewer>("Scroller");
        if (scroller != null) CrimsonX.Behaviors.ScrollScrimBehavior.SetTopInset(scroller, _readoutInset);
    }

    private void ApplyProfilesCenter()
    {
        var center = this.FindControl<Grid>("panProfilesCenter");
        var scroller = this.FindControl<ScrollViewer>("Scroller");
        var stack = this.FindControl<StackPanel>("panProfilesStack");
        if (center == null || scroller == null || stack == null) return;
        double viewport = scroller.Bounds.Height;
        if (viewport <= 0) return;
        double content = stack.Bounds.Height > 0 ? stack.Bounds.Height : stack.DesiredSize.Height;
        double rest = _readoutInset + ProfilesTopGap;
        double centered = Math.Max(0, (viewport - content - ProfilesBottomGap) / 2);
        Thickness margin;
        double minHeight;
        if (centered >= rest)
        {
            margin = default;
            minHeight = Math.Max(viewport, content + ProfilesBottomGap);
        }
        else
        {
            margin = new Thickness(0, rest, 0, 0);
            minHeight = Math.Max(viewport - rest, content + ProfilesBottomGap);
        }
        if (center.Margin != margin) center.Margin = margin;
        if (Math.Abs(center.MinHeight - minHeight) > 0.1) center.MinHeight = minHeight;
    }

    private static IBrush BrushFor(string? color)
    {
        string hex = ConnectionProfileService.NormalizeColor(color);
        if (BrushCache.TryGetValue(hex, out var brush)) return brush;
        if (BrushCache.Count >= 64) BrushCache.Clear();
        brush = new SolidColorBrush(Color.Parse(hex));
        BrushCache[hex] = brush;
        return brush;
    }

    public void RefreshList()
    {
        if (!_isReady) return;
        var profiles = ConnectionProfileService.Profiles;
        string active = ConnectionProfileService.ActiveId;
        if (!RowsMatch(profiles, active))
        {
            _rows.Clear();
            foreach (var profile in profiles)
            {
                _rows.Add(new ProfileViewModel
                {
                    ProfileId = profile.Id,
                    Name = profile.Name,
                    ColorBrush = BrushFor(profile.Color),
                    IsActive = string.Equals(profile.Id, active, StringComparison.Ordinal),
                    IsPinned = profile.IsPinned,
                    CanDelete = !profile.IsBuiltIn
                });
            }
        }
        RehostOpenEditor();
    }

    private bool RowsMatch(System.Collections.Generic.IReadOnlyList<ConnectionProfile> profiles, string active)
    {
        if (profiles.Count != _rows.Count) return false;
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            var row = _rows[i];
            if (!string.Equals(row.ProfileId, profile.Id, StringComparison.Ordinal)) return false;
            if (!string.Equals(row.Name, profile.Name, StringComparison.Ordinal)) return false;
            if (!ReferenceEquals(row.ColorBrush, BrushFor(profile.Color))) return false;
            if (row.IsActive != string.Equals(profile.Id, active, StringComparison.Ordinal)) return false;
            if (row.IsPinned != profile.IsPinned) return false;
            if (row.CanDelete != !profile.IsBuiltIn) return false;
        }
        return true;
    }

    private void RehostOpenEditor()
    {
        if (string.IsNullOrEmpty(_editingId) || _isClosing) return;
        if (ConnectionProfileService.Find(_editingId) == null)
        {
            CloseEditor(true);
            return;
        }
        global::Avalonia.Threading.Dispatcher.UIThread.Post(RehostProfileEditor, global::Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void RehostProfileEditor()
    {
        if (string.IsNullOrEmpty(_editingId) || _isClosing) return;
        var panEditor = this.FindControl<Border>("panEditor");
        var lst = this.FindControl<ItemsControl>("lstProfiles");
        if (panEditor == null || lst == null) return;
        if (panEditor.Opacity <= 0) return;
        if (panEditor.Parent is Visual currentHost
            && Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(currentHost).Contains(lst)) return;
        int index = _rows.ToList().FindIndex(v => string.Equals(v.ProfileId, _editingId, StringComparison.Ordinal));
        if (index < 0) return;
        var row = lst.ContainerFromIndex(index);
        if (row == null) return;
        var targetHost = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(row)
            .OfType<ContentControl>().FirstOrDefault(c => c.Name == "EditContainer");
        if (targetHost == null) return;
        if (panEditor.Parent is Panel oldPanel) oldPanel.Children.Remove(panEditor);
        else if (panEditor.Parent is ContentControl oldHost) { oldHost.Content = null; oldHost.IsVisible = false; }
        targetHost.IsVisible = true;
        targetHost.Content = panEditor;
        panEditor.MaxHeight = 800;
        panEditor.Opacity = 1;
        var parentStack = targetHost.Parent as StackPanel;
        _hiddenProfileWrapper = parentStack?.Children.OfType<Border>().FirstOrDefault(b => b.Name == "panProfileWrapper");
        if (_hiddenProfileWrapper != null)
        {
            SetTransitionSpeed(_hiddenProfileWrapper, 0);
            _hiddenProfileWrapper.MaxHeight = 0;
            _hiddenProfileWrapper.Opacity = 0;
        }
    }
    private void ProfileCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_isReady || _syncing) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().OfType<Button>().Any()) return;
        if (sender is Control control && control.DataContext is ProfileViewModel vm)
            ToggleProfile(vm.ProfileId);
    }

    private async void ToggleProfile(string profileId)
    {
        if (string.IsNullOrEmpty(profileId)) return;
        if (ConnectionProfileService.IsActive(profileId))
        {
            ConnectionProfileService.Deactivate();
            return;
        }
        await ConnectionProfileService.ApplyAsync(profileId);
    }

    private void DeleteProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id) DeleteProfile(id);
    }

    private void DeleteProfile(string profileId)
    {
        var profile = ConnectionProfileService.Find(profileId);
        if (profile == null || profile.IsBuiltIn) return;
        if (ConnectionProfileService.IsActive(profileId)) ConnectionProfileService.Deactivate();
        ConnectionProfileService.Profiles.Remove(profile);
        ConnectionProfileService.SaveProfiles();
        if (string.Equals(_editingId, profileId, StringComparison.Ordinal)) CloseEditor(true);
        RefreshList();
    }

    private void PinProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id) TogglePin(id);
    }

    private void TogglePin(string profileId)
    {
        var profile = ConnectionProfileService.Find(profileId);
        if (profile == null) return;
        var list = ConnectionProfileService.Profiles;
        profile.IsPinned = !profile.IsPinned;
        list.Remove(profile);
        if (profile.IsPinned) list.Insert(0, profile);
        else list.Insert(list.Count(item => item.IsPinned), profile);
        ConnectionProfileService.SaveProfiles();
        RefreshList();
    }

    private void EditProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var profile = ConnectionProfileService.Find(id);
        if (profile == null) return;
        var stack = btn.GetVisualAncestors().OfType<StackPanel>().FirstOrDefault(sp =>
            sp.Children.OfType<ContentControl>().Any(c => c.Name == "EditContainer"));
        var container = stack?.Children.OfType<ContentControl>().FirstOrDefault(c => c.Name == "EditContainer");
        OpenEditor(profile, container);
    }

    private void EnableProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id) ToggleProfile(id);
    }

    private void AddToggle_Click(object? sender, PointerPressedEventArgs e) => OpenEditor(null);

    private string RandomColor()
    {
        var palette = ConnectionProfileService.PaletteColors;
        return palette[Random.Shared.Next(palette.Length)];
    }

    private void OpenEditor(ConnectionProfile? existing, ContentControl? targetContainer = null)
    {
        var panAddToggleWrapper = this.FindControl<Border>("panAddToggleWrapper");
        var panEditor = this.FindControl<Border>("panEditor");
        if (panEditor == null) return;
        if (panEditor.Opacity > 0 || _isClosing) CloseEditor(true);
        _isClosing = false;
        _editorVersion++;
        if (_defaultEditorParent == null) _defaultEditorParent = panEditor.Parent as Panel;
        if (panEditor.Parent is Panel oldPanel) oldPanel.Children.Remove(panEditor);
        else if (panEditor.Parent is ContentControl oldHost) { oldHost.Content = null; oldHost.IsVisible = false; }
        if (existing == null)
        {
            _editingId = "";
            _editingColor = RandomColor();
            LoadEditor(new ConnectionProfile());
            var submit = this.FindControl<Button>("btnSubmit");
            if (submit != null) submit.Content = AS.Submit;
        }
        else
        {
            _editingId = existing.Id;
            _editingColor = ConnectionProfileService.NormalizeColor(existing.Color);
            LoadEditor(existing);
            var submit = this.FindControl<Button>("btnSubmit");
            if (submit != null) submit.Content = AS.Update;
        }
        ApplyEditingColor();
        if (targetContainer != null)
        {
            targetContainer.IsVisible = true;
            targetContainer.Content = panEditor;
            var parentStack = targetContainer.Parent as StackPanel;
            _hiddenProfileWrapper = parentStack?.Children.OfType<Border>().FirstOrDefault(b => b.Name == "panProfileWrapper");
            if (_hiddenProfileWrapper != null)
            {
                SetTransitionSpeed(_hiddenProfileWrapper, 0);
                _hiddenProfileWrapper.MaxHeight = 0;
                _hiddenProfileWrapper.Opacity = 0;
            }
        }
        else
        {
            _defaultEditorParent?.Children.Add(panEditor);
            if (panAddToggleWrapper != null)
            {
                SetTransitionSpeed(panAddToggleWrapper, 0);
                panAddToggleWrapper.MaxHeight = 0;
                panAddToggleWrapper.Opacity = 0;
            }
        }
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            panEditor.MaxHeight = 800;
            panEditor.Opacity = 1;
            _ = RevealEditorAsync(panEditor);
        });
        SetListDimmed(true);
    }

    private async Task RevealEditorAsync(Border editor)
    {
        var scroller = this.FindControl<ScrollViewer>("Scroller");
        if (scroller == null || scroller.Content is not Visual || editor == null) return;
        int version = _editorVersion;
        await Task.Delay(16);
        if (_editorVersion != version) return;
        CrimsonX.Behaviors.SmoothScrollBehavior.Cancel(scroller);
        var timer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int settled = 0;
        double written = double.NaN;
        timer.Tick += (_, _) =>
        {
            if (_editorVersion != version || sw.Elapsed.TotalMilliseconds > 2000) { timer.Stop(); return; }
            double maxOffset = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
            double y = scroller.Offset.Y;
            double want = maxOffset;
            var m = Avalonia.VisualExtensions.TransformToVisual(editor, scroller);
            if (m.HasValue)
            {
                double top = m.Value.Transform(new Avalonia.Point(0, 0)).Y;
                double rest = _readoutInset + ProfilesTopGap;
                want = Math.Min(maxOffset, Math.Max(0, y + top - rest));
            }
            if (!double.IsNaN(written) && Math.Abs(y - written) > 2.0) { timer.Stop(); return; }
            double diff = want - y;
            if (Math.Abs(diff) < 1.0)
            {
                if (++settled >= 2) timer.Stop();
                return;
            }
            settled = 0;
            written = y + diff * 0.18;
            scroller.Offset = new Avalonia.Vector(scroller.Offset.X, written);
        };
        timer.Start();
    }

    private async void CloseEditor(bool instant = false)
    {
        try
        {
            var panAddToggleWrapper = this.FindControl<Border>("panAddToggleWrapper");
            var panEditor = this.FindControl<Border>("panEditor");
            if (panEditor == null) return;
            _isClosing = true;
            int editorVersion = ++_editorVersion;
            CloseColorPopup();
            if (panAddToggleWrapper != null)
            {
                SetTransitionSpeed(panAddToggleWrapper, instant ? 0 : 0.3);
                panAddToggleWrapper.MaxHeight = 800;
                panAddToggleWrapper.Opacity = 1;
            }
            if (_hiddenProfileWrapper != null)
            {
                SetTransitionSpeed(_hiddenProfileWrapper, instant ? 0 : 0.3);
                _hiddenProfileWrapper.MaxHeight = 800;
                _hiddenProfileWrapper.Opacity = 1;
            }
            if (!instant)
            {
                panEditor.MaxHeight = 0;
                panEditor.Opacity = 0;
                SetListDimmed(false);
                await Task.Delay(300);
            }
            if (editorVersion != _editorVersion || !_isClosing) return;
            if (_defaultEditorParent != null)
            {
                if (panEditor.Parent is Panel oldPanel) oldPanel.Children.Remove(panEditor);
                else if (panEditor.Parent is ContentControl oldHost) { oldHost.Content = null; oldHost.IsVisible = false; }
                _defaultEditorParent.Children.Add(panEditor);
            }
            if (instant)
            {
                panEditor.MaxHeight = 0;
                panEditor.Opacity = 0;
            }
            _editingId = "";
            _hiddenProfileWrapper = null;
            _isClosing = false;
            _renamingName = false;
            _configPool.Clear();
            _configRaw.Clear();
            SetListDimmed(false);
        }
        catch (Exception ex)
        {
            SimpleLogger.Log(ex);
        }
    }

    private void SetListDimmed(bool dimmed)
    {
        var list = this.FindControl<ItemsControl>("lstProfiles");
        if (list == null) return;
        if (dimmed) list.Classes.Add("editing");
        else list.Classes.Remove("editing");
    }

    private static void SetTransitionSpeed(Border? border, double seconds)
    {
        if (border == null || border.Transitions == null) return;
        foreach (var transition in border.Transitions)
        {
            if (transition is Avalonia.Animation.DoubleTransition doubleTransition)
                doubleTransition.Duration = TimeSpan.FromSeconds(seconds);
        }
    }
    private string[] _exitLocationValues = { ProfilePaths.RandomLocation };
    private string[] _protonValues = { ProfilePaths.RandomLocation };

    private static string PathLabel(string path) => path switch
    {
        ProfilePaths.None => AS.ProfilesNone,
        ProfilePaths.Warp => AS.ProfilesPathWarp,
        ProfilePaths.Custom => AS.ProfilesPathCustom,
        ProfilePaths.Proton => AS.ProfilesPathProton,
        _ => AS.ProfilesPathDefault
    };

    private static List<string> PathLabels(IEnumerable<string> paths) => paths.Select(PathLabel).ToList();

    private string SelectedValue(string comboName, string[] values, string fallback)
    {
        int index = this.FindControl<ComboBox>(comboName)?.SelectedIndex ?? -1;
        return index >= 0 && values != null && index < values.Length ? values[index] : fallback;
    }

    private void FillComboByValue(string comboName, string[] values, IList<string> labels, string? selected)
    {
        var cb = this.FindControl<ComboBox>(comboName);
        if (cb == null) return;
        bool was = _syncing;
        _syncing = true;
        try
        {
            cb.ItemsSource = labels;
            int index = values == null ? -1 : Array.IndexOf(values, selected ?? "");
            cb.SelectedIndex = index >= 0 ? index : (values != null && values.Length > 0 ? 0 : -1);
        }
        finally { _syncing = was; }
    }

    private void FillLocationCombo(string? location)
    {
        var values = ConnectionProfileService.LocationOptions;
        var labels = new List<string>
        {
            AS.ProfilesLocationAll, AS.RegionNorthAmerica, AS.RegionSouthAmerica, AS.RegionEurope,
            AS.RegionAsia, AS.RegionAfrica, AS.RegionOceania
        };
        FillComboByValue("cbEntryLocation", values, labels, ConnectionProfileService.NormalizeLocation(location));
    }

    private void FillEngineCombo(string? engine)
    {
        var labels = new List<string> { AS.ProfilesEngineUsque, AS.ProfilesEngineAether };
        FillComboByValue("cbEntryEngine", EngineValues, labels, ConnectionProfileService.NormalizeEngine(engine));
    }

    private void FillExitLocationCombo(string? location)
    {
        string current = ConnectionProfileService.NormalizeCountry(location);
        var values = new List<string> { ProfilePaths.RandomLocation };
        var labels = new List<string> { AS.ProfilesLocationRandom };
        foreach (var node in CountryExitFeed.DisplayOrder(CountryExitFeed.Nodes, AS.IsPersian))
        {
            values.Add(node.Code);
            labels.Add(CountryExitFeed.DisplayName(node, AS.IsPersian));
        }
        _exitLocationValues = values.ToArray();
        FillComboByValue("cbExitLocation", _exitLocationValues, labels, current);
    }

    private void FillProtonCombo(string comboName, string? country)
    {
        string current = ConnectionProfileService.NormalizeProtonCountry(country);
        var values = new List<string> { ProfilePaths.RandomLocation, ProfilePaths.AutoLocation };
        var labels = new List<string> { AS.ProfilesLocationRandom, AS.ProfilesLocationAuto };
        foreach (string code in ProtonLocations.DisplayOrder(ProtonLocations.Codes, AS.IsPersian))
        {
            values.Add(code);
            labels.Add(ProtonLocations.DisplayName(code, AS.IsPersian));
        }
        _protonValues = values.ToArray();
        FillComboByValue(comboName, _protonValues, labels, current);
    }

    private void ApplyMiddlePathOptions(string? selected)
    {
        string entry = SelectedValue("cbEntryPath", _entryPaths, ProfilePaths.Default);
        var values = ConnectionProfileService.MiddlePathOptions(entry);
        _middlePaths = values;
        string current = ConnectionProfileService.NormalizeMiddlePath(selected, entry);
        FillComboByValue("cbMiddlePath", values, PathLabels(values), current);
    }

    private void ApplyExitPathOptions(string? selected)
    {
        string entry = SelectedValue("cbEntryPath", _entryPaths, ProfilePaths.Default);
        var values = ConnectionProfileService.ExitPathOptions(entry);
        _exitPaths = values;
        string current = ConnectionProfileService.NormalizeExitPath(selected, entry);
        FillComboByValue("cbExitPath", values, PathLabels(values), current);
    }

    private void LoadEditor(ConnectionProfile profile)
    {
        _syncing = true;
        try
        {
            _entryPaths = EntryPathValues;
            FillComboByValue("cbEntryPath", _entryPaths, PathLabels(_entryPaths), ConnectionProfileService.NormalizeEntryPath(profile.Entry.Path));
            FillLocationCombo(profile.Entry.Location);
            FillEngineCombo(profile.Entry.Engine);
            FillProtonCombo("cbEntryProton", profile.Entry.ProtonCountry);
            ShowConfigInBox("cbEntryConfig", profile.Entry.Config);
            ApplyMiddlePathOptions(profile.Middle.Path);
            ShowConfigInBox("cbMiddleConfig", profile.Middle.Config);
            ApplyExitPathOptions(profile.Exit.Path);
            ShowConfigInBox("cbExitConfig", profile.Exit.Config);
            FillExitLocationCombo(profile.Exit.Location);
            FillProtonCombo("cbExitProton", profile.Exit.ProtonCountry);
        }
        finally { _syncing = false; }
        string existingName = (profile.Name ?? "").Trim();
        string auto = ComputeAutoName();
        _autoName = auto;
        _nameTouched = existingName.Length > 0 && !string.Equals(existingName, auto, StringComparison.Ordinal);
        _renamingName = false;
        SetNameValue(_nameTouched ? existingName : auto);
        UpdateNameVisibility();
        UpdateNodeVisibility();
    }
    private string ReadConfigRaw(string key) => _configRaw.TryGetValue(key, out string raw) ? raw : "";

    private void WriteConfigRaw(string key, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) _configRaw.Remove(key);
        else _configRaw[key] = raw.Trim();
    }

    private void RefreshConfigPool(string comboName)
    {
        var cb = this.FindControl<ComboBox>(comboName);
        if (cb == null) return;
        string text = cb.Text ?? "";
        var entries = AppCustomConfigStore.LoadIndex(_cfg);
        _configPool[comboName] = entries;
        bool was = _syncing;
        _syncing = true;
        try
        {
            cb.ItemsSource = AppCustomConfigStore.DisplayOptions(entries);
            cb.SelectedIndex = -1;
            cb.Text = text;
        }
        finally { _syncing = was; }
    }

    private void ShowConfigInBox(string comboName, string? raw)
    {
        string text = (raw ?? "").Trim();
        WriteConfigRaw(comboName, text);
        string label = text.Length == 0 ? "" : CrimsonX.Services.ConfigConverter.LabelFor(text);
        ConfigBoxes.ShowLabel(comboName, label.Length > 0 ? label : text);
    }

    private void ConfigBox_DropDownOpened(object? sender, EventArgs e)
    {
        if (sender is ComboBox cb && !string.IsNullOrEmpty(cb.Name)) RefreshConfigPool(cb.Name);
    }

    private string ReadConfigBox(string comboName)
    {
        var cb = this.FindControl<ComboBox>(comboName);
        string visible = (cb?.Text ?? "").Trim();
        if (visible.Length == 0) return "";
        if (_configRaw.TryGetValue(comboName, out string raw) && raw.Length > 0)
        {
            string label = CrimsonX.Services.ConfigConverter.LabelFor(raw);
            if (string.Equals(visible, raw, StringComparison.Ordinal)
                || (label.Length > 0 && string.Equals(visible, label, StringComparison.Ordinal)))
                return raw;
        }
        if (_configPool.TryGetValue(comboName, out var entries))
        {
            var match = entries.FirstOrDefault(entry => string.Equals((entry.Label ?? "").Trim(), visible, StringComparison.Ordinal));
            if (match != null) return AppCustomConfigStore.LoadRawByKey(_cfg, match.Key);
        }
        return visible;
    }

    private void ConfigBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || _syncing) return;
        if (sender is not ComboBox cb || cb.SelectedIndex < 0) return;
        string boxName = cb.Name ?? "";
        if (boxName.Length == 0) return;
        string raw = "";
        if (cb.SelectedIndex > 0 && _configPool.TryGetValue(boxName, out var entries) && cb.SelectedIndex - 1 < entries.Count)
            raw = AppCustomConfigStore.LoadRawByKey(_cfg, entries[cb.SelectedIndex - 1].Key);
        ShowConfigInBox(boxName, raw);
    }

    private void EntryPath_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || _syncing) return;
        string entry = SelectedValue("cbEntryPath", _entryPaths, ProfilePaths.Default);
        string middle = SelectedValue("cbMiddlePath", _middlePaths, ProfilePaths.None);
        string exit = SelectedValue("cbExitPath", _exitPaths, ProfilePaths.None);
        bool was = _syncing;
        _syncing = true;
        try
        {
            var mids = ConnectionProfileService.MiddlePathOptions(entry);
            _middlePaths = mids;
            FillComboByValue("cbMiddlePath", mids, PathLabels(mids), mids.Contains(middle) ? middle : ProfilePaths.None);
            var exits = ConnectionProfileService.ExitPathOptions(entry);
            _exitPaths = exits;
            FillComboByValue("cbExitPath", exits, PathLabels(exits), exits.Contains(exit) ? exit : ProfilePaths.None);
        }
        finally { _syncing = was; }
        UpdateNodeVisibility();
        if (entry == ProfilePaths.Proton) EnsureProtonLocations();
    }

    private void MiddlePath_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || _syncing) return;
        UpdateNodeVisibility();
    }

    private void ExitPath_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isReady || _syncing) return;
        UpdateNodeVisibility();
        if (SelectedValue("cbExitPath", _exitPaths, ProfilePaths.None) == ProfilePaths.Proton) EnsureProtonLocations();
    }

    private void EnsureProtonLocations()
    {
        var window = MainWindow.Instance;
        if (window == null) return;
        ProtonLocations.LoadCached(window.Config);
        if (ProtonLocations.Codes.Count > 0)
        {
            RefreshProtonCombos();
            return;
        }
        window.ShowToast(AS.ToastProfileProtonSetupRequired, CrimsonX.ToastKind.Error);
    }

    private void RefreshProtonCombos()
    {
        string entryCountry = SelectedValue("cbEntryProton", _protonValues, "");
        string exitCountry = SelectedValue("cbExitProton", _protonValues, "");
        FillProtonCombo("cbEntryProton", entryCountry);
        FillProtonCombo("cbExitProton", exitCountry);
    }

    private void OnProtonLocationsChanged()
    {
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_isReady) return;
            var editor = this.FindControl<Border>("panEditor");
            if (editor == null || editor.Opacity <= 0) return;
            bool was = _syncing;
            _syncing = true;
            try { RefreshProtonCombos(); }
            finally { _syncing = was; }
            UpdateNodeVisibility();
        });
    }

    private void UpdateNodeVisibility()
    {
        string entry = SelectedValue("cbEntryPath", _entryPaths, ProfilePaths.Default);
        string middle = SelectedValue("cbMiddlePath", _middlePaths, ProfilePaths.None);
        string exit = SelectedValue("cbExitPath", _exitPaths, ProfilePaths.None);
        SetVisible("panEntryLocation", entry == ProfilePaths.Default);
        SetVisible("panEntryEngine", entry == ProfilePaths.Warp);
        SetVisible("panEntryConfig", entry == ProfilePaths.Custom);
        SetVisible("panEntryProton", entry == ProfilePaths.Proton);
        SetVisible("panMiddleConfig", middle == ProfilePaths.Custom);
        SetVisible("panExitConfig", exit == ProfilePaths.Custom);
        SetVisible("panExitLocation", exit == ProfilePaths.Default);
        SetVisible("panExitProton", exit == ProfilePaths.Proton);
        RefreshAutoName();
    }

    private static string AutoName(string entry, string middle, string exit)
    {
        var parts = new List<string> { PathLabel(entry) };
        if (middle != ProfilePaths.None) parts.Add(PathLabel(middle));
        if (exit != ProfilePaths.None) parts.Add(PathLabel(exit));
        return string.Join(" → ", parts);
    }

    private string ComputeAutoName()
    {
        string entry = SelectedValue("cbEntryPath", _entryPaths, ProfilePaths.Default);
        string middle = SelectedValue("cbMiddlePath", _middlePaths, ProfilePaths.None);
        string exit = SelectedValue("cbExitPath", _exitPaths, ProfilePaths.None);
        return AutoName(entry, middle, exit);
    }

    private void RefreshAutoName()
    {
        string auto = ComputeAutoName();
        _autoName = auto;
        if (_nameTouched) return;
        var box = this.FindControl<TextBox>("txtProfileName");
        if (box == null || string.Equals(box.Text, auto, StringComparison.Ordinal)) return;
        SetNameValue(auto);
    }

    private void SetNameValue(string name)
    {
        var box = this.FindControl<TextBox>("txtProfileName");
        if (box != null)
        {
            _settingName = true;
            try { box.Text = name; }
            finally { _settingName = false; }
        }
        SyncNameLabel();
    }

    private void SyncNameLabel()
    {
        var label = this.FindControl<TextBlock>("lblProfileName");
        var box = this.FindControl<TextBox>("txtProfileName");
        if (label != null) label.Text = (box?.Text ?? "").Trim();
    }

    private void UpdateNameVisibility()
    {
        var label = this.FindControl<TextBlock>("lblProfileName");
        var box = this.FindControl<TextBox>("txtProfileName");
        if (label != null) label.IsVisible = !_renamingName;
        if (box != null) box.IsVisible = _renamingName;
    }

    private void ProfileNameLabel_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control source || !e.GetCurrentPoint(source).Properties.IsLeftButtonPressed) return;
        var box = this.FindControl<TextBox>("txtProfileName");
        if (box == null) return;
        _renamingName = true;
        UpdateNameVisibility();
        e.Handled = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        }, global::Avalonia.Threading.DispatcherPriority.Background);
    }

    private void CommitProfileName()
    {
        if (!_renamingName) return;
        _renamingName = false;
        var box = this.FindControl<TextBox>("txtProfileName");
        string typed = (box?.Text ?? "").Trim();
        if (typed.Length == 0) typed = _autoName;
        _nameTouched = !string.Equals(typed, _autoName, StringComparison.Ordinal);
        SetNameValue(typed);
        UpdateNameVisibility();
    }

    private void CancelProfileName()
    {
        if (!_renamingName) return;
        _renamingName = false;
        string committed = (this.FindControl<TextBlock>("lblProfileName")?.Text ?? "").Trim();
        SetNameValue(committed);
        UpdateNameVisibility();
    }

    private void SetVisible(string name, bool visible)
    {
        var control = this.FindControl<Control>(name);
        if (control != null && control.IsVisible != visible) control.IsVisible = visible;
    }

    private void BuildColorOptions()
    {
        var host = this.FindControl<StackPanel>("panProfileColors");
        if (host == null || host.Children.Count > 0) return;
        foreach (string color in ConnectionProfileService.PaletteColors)
        {
            var button = new Button
            {
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                Content = new Avalonia.Controls.Shapes.Ellipse { Width = 16, Height = 16, Fill = BrushFor(color) },
                Tag = color,
                Cursor = new Cursor(StandardCursorType.Hand),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            button.Click += ProfileColorOption_Click;
            host.Children.Add(button);
        }
    }

    private void ProfileColor_Click(object? sender, RoutedEventArgs e)
    {
        var popup = this.FindControl<Popup>("ProfileColorPopup");
        var button = this.FindControl<Button>("btnProfileColor");
        if (popup == null || button == null) return;
        if (_colorPopupOpen)
        {
            CloseColorPopup();
            return;
        }
        int version = ++_colorPopupVersion;
        popup.PlacementTarget = button;
        if (popup.Child is Border card) card.Classes.Remove("popupOpen");
        popup.IsOpen = true;
        _colorPopupOpen = true;
        MainWindow.Instance?.SetLightDismissLayer(true);
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (version != _colorPopupVersion || !_colorPopupOpen) return;
            if (popup.Child is Border opened) opened.Classes.Add("popupOpen");
        }, global::Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void ProfileColorOption_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string color })
        {
            _editingColor = ConnectionProfileService.NormalizeColor(color);
            ApplyEditingColor();
        }
        CloseColorPopup();
    }

    public void CloseColorPopup() => _ = CloseColorPopupAsync();

    private async Task CloseColorPopupAsync()
    {
        int version = ++_colorPopupVersion;
        _colorPopupOpen = false;
        var popup = this.FindControl<Popup>("ProfileColorPopup");
        if (popup == null || !popup.IsOpen)
        {
            MainWindow.Instance?.SetLightDismissLayer(false);
            return;
        }
        if (popup.Child is Border card)
        {
            card.Classes.Remove("popupOpen");
            await Task.Delay(200);
        }
        if (version != _colorPopupVersion) return;
        popup.IsOpen = false;
        MainWindow.Instance?.SetLightDismissLayer(false);
    }

    private void CloseColorPopupInstant()
    {
        _colorPopupVersion++;
        _colorPopupOpen = false;
        var popup = this.FindControl<Popup>("ProfileColorPopup");
        if (popup == null) return;
        if (popup.Child is Border card) card.Classes.Remove("popupOpen");
        if (popup.IsOpen) popup.IsOpen = false;
        MainWindow.Instance?.SetLightDismissLayer(false);
    }

    private void ProfileColorPopup_Closed(object? sender, EventArgs e)
    {
        _colorPopupOpen = false;
        _colorPopupVersion++;
        if (sender is Popup popup && popup.Child is Border card) card.Classes.Remove("popupOpen");
        MainWindow.Instance?.SetLightDismissLayer(false);
    }

    private void ApplyEditingColor()
    {
        var dot = this.FindControl<Avalonia.Controls.Shapes.Ellipse>("ellProfileColor");
        if (dot != null) dot.Fill = BrushFor(_editingColor);
    }

    private void ProfileName_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncing || _settingName) return;
        if (sender is TextBox box)
            _nameTouched = !string.Equals((box.Text ?? "").Trim(), _autoName, StringComparison.Ordinal);
    }

    private void ProfileName_LostFocus(object? sender, RoutedEventArgs e) => CommitProfileName();

    private void ProfileName_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitProfileName();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelProfileName();
            e.Handled = true;
        }
    }
    private void BtnSubmit_Click(object? sender, RoutedEventArgs e) => SubmitProfile();

    private void BtnCancel_Click(object? sender, RoutedEventArgs e) => CloseEditor();

    private async void SubmitProfile()
    {
        try { await SubmitAsync(); }
        catch (Exception ex) { SimpleLogger.Log(ex); }
    }

    private async Task SubmitAsync()
    {
        var window = MainWindow.Instance;
        if (window == null || _syncing) return;
        if (_renamingName) CommitProfileName();
        string name = (this.FindControl<TextBox>("txtProfileName")?.Text ?? "").Trim();
        if (name.Length == 0) name = ComputeAutoName();
        if (name.Length == 0)
        {
            window.ShowToast(AS.ToastProfileNameRequired, CrimsonX.ToastKind.Error);
            return;
        }
        string entry = SelectedValue("cbEntryPath", _entryPaths, ProfilePaths.Default);
        string middle = ConnectionProfileService.NormalizeMiddlePath(SelectedValue("cbMiddlePath", _middlePaths, ProfilePaths.None), entry);
        string exit = ConnectionProfileService.NormalizeExitPath(SelectedValue("cbExitPath", _exitPaths, ProfilePaths.None), entry);
        string entryLocation = ConnectionProfileService.NormalizeLocation(SelectedValue("cbEntryLocation", ConnectionProfileService.LocationOptions, ProfilePaths.AllLocations));
        string entryEngine = ConnectionProfileService.NormalizeEngine(SelectedValue("cbEntryEngine", EngineValues, WarpEngines.Usque));
        string entryProton = SelectedValue("cbEntryProton", _protonValues, "");
        string exitLocation = SelectedValue("cbExitLocation", _exitLocationValues, "");
        string exitProton = SelectedValue("cbExitProton", _protonValues, "");
        string entryConfig = entry == ProfilePaths.Custom ? ReadConfigBox("cbEntryConfig") : "";
        string middleConfig = middle == ProfilePaths.Custom ? ReadConfigBox("cbMiddleConfig") : "";
        string exitConfig = exit == ProfilePaths.Custom ? ReadConfigBox("cbExitConfig") : "";
        if (entry == ProfilePaths.Custom && !ValidConfig(entryConfig, window)) return;
        if (middle == ProfilePaths.Custom && !ValidConfig(middleConfig, window)) return;
        if (exit == ProfilePaths.Custom && !ValidConfig(exitConfig, window)) return;
        if ((entry == ProfilePaths.Proton || exit == ProfilePaths.Proton) && ProtonLocations.Codes.Count == 0)
        {
            window.ShowToast(AS.ToastProfileProtonSetupRequired, CrimsonX.ToastKind.Error);
            return;
        }
        var profile = string.IsNullOrEmpty(_editingId) ? null : ConnectionProfileService.Find(_editingId);
        bool isNew = profile == null;
        profile ??= new ConnectionProfile { Id = string.IsNullOrEmpty(_editingId) ? Guid.NewGuid().ToString() : _editingId };
        profile.Name = name;
        profile.Color = ConnectionProfileService.NormalizeColor(_editingColor);
        profile.Entry.Path = entry;
        profile.Entry.Location = entryLocation;
        profile.Entry.Engine = entryEngine;
        profile.Entry.Config = entryConfig;
        profile.Entry.ProtonCountry = entry == ProfilePaths.Proton ? entryProton : "";
        profile.Middle.Path = middle;
        profile.Middle.Config = middleConfig;
        profile.Exit.Path = exit;
        profile.Exit.Location = exit == ProfilePaths.Default ? exitLocation : "";
        profile.Exit.Config = exitConfig;
        profile.Exit.ProtonCountry = exit == ProfilePaths.Proton ? exitProton : "";
        if (isNew) ConnectionProfileService.Profiles.Add(profile);
        ConnectionProfileService.SaveProfiles();
        CloseEditor();
        RefreshList();
        if (ConnectionProfileService.IsActive(profile.Id)) await ConnectionProfileService.ApplyAsync(profile.Id);
    }

    private static bool ValidConfig(string raw, MainWindow window)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            window.ShowToast(AS.CustomProxyEmpty, CrimsonX.ToastKind.Error);
            return false;
        }
        if (AppCustomConfigStore.IsUsableConfig(raw.Trim(), out string error)) return true;
        window.ShowToast(AS.InvalidConfig + (error.Length > 0 ? " " + AS.InvalidConfigReason + error : ""), CrimsonX.ToastKind.Error);
        return false;
    }

    public void ApplyLanguage()
    {
        void Apply(string name, string text) => AS.Apply(this.FindControl<TextBlock>(name), text);
        Apply("lblAddToggle", AS.AddToggle);
        Apply("lblEntryNode", AS.ProfilesEntryNode);
        Apply("lblMiddleNode", AS.ProfilesMiddleNode);
        Apply("lblExitNode", AS.ProfilesExitNode);
        Apply("lblEntryPath", AS.ProfilesPath);
        Apply("lblMiddlePath", AS.ProfilesPath);
        Apply("lblExitPath", AS.ProfilesPath);
        Apply("lblEntryLocation", AS.ProfilesLocation);
        Apply("lblExitLocation", AS.ProfilesLocation);
        Apply("lblEntryEngine", AS.ProfilesEngine);
        Apply("lblEntryConfig", AS.ProfilesConfig);
        Apply("lblMiddleConfig", AS.ProfilesConfig);
        Apply("lblExitConfig", AS.ProfilesConfig);
        Apply("lblEntryProton", AS.ProfilesLocation);
        Apply("lblExitProton", AS.ProfilesLocation);
        AS.ApplyBtn(this.FindControl<Button>("btnSubmit"), string.IsNullOrEmpty(_editingId) ? AS.Submit : AS.Update);
        AS.ApplyBtn(this.FindControl<Button>("btnCancel"), AS.Cancel);
        AS.ApplyToolTip(this.FindControl<Control>("btnProfileColor"), AS.ProfilesColorTooltip);
        AS.ApplyToolTip(this.FindControl<Control>("lblProfileName"), AS.RenameDisplayName);
    }
    private void OnCountryFeedChanged()
    {
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_isReady) return;
            var editor = this.FindControl<Border>("panEditor");
            if (editor == null || editor.Opacity <= 0) return;
            bool was = _syncing;
            _syncing = true;
            try { FillExitLocationCombo(SelectedValue("cbExitLocation", _exitLocationValues, "")); }
            finally { _syncing = was; }
            UpdateNodeVisibility();
        });
    }
}