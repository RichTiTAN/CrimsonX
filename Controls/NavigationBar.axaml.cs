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
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using CrimsonX.Models;
using CrimsonX.Services;

namespace CrimsonX.Controls;

public class LocationOption : INotifyPropertyChanged
{
    public string Tag { get; set; } = "";

    public string DisplayName { get; set; } = "";

    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNotSelected)));
        }
    }

    public bool IsNotSelected => !IsSelected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Kind { get; set; } = "region";

    public string FlagCode { get; set; } = "";

    public IImage? FlagImage { get; set; }

    public bool HasFlag => FlagImage != null;

    public Avalonia.Media.Geometry? IconGeometry { get; set; }

    public bool HasIcon => IconGeometry != null;
}

internal static class LocationIcons
{
    public static readonly Avalonia.Media.Geometry? Auto = Avalonia.Media.StreamGeometry.Parse("M3.9 12c0-1.71 1.39-3.1 3.1-3.1h4V7H7c-2.76 0-5 2.24-5 5s2.24 5 5 5h4v-1.9H7c-1.71 0-3.1-1.39-3.1-3.1zM8 13h8v-2H8v2zm9-6h-4v1.9h4c1.71 0 3.1 1.39 3.1 3.1s-1.39 3.1-3.1 3.1h-4V17h4c2.76 0 5-2.24 5-5s-2.24-5-5-5z");

    public static readonly Avalonia.Media.Geometry? Custom = Avalonia.Media.StreamGeometry.Parse("M3 13h2v-2H3v2zm0 4h2v-2H3v2zm0-8h2V7H3v2zm4 4h14v-2H7v2zm0 4h14v-2H7v2zM7 7v2h14V7H7z");
}

internal static class LocationFlags
{
    private static readonly Dictionary<string, IImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IImage? For(string? code)
    {
        string cc = (code ?? "").Trim().ToLowerInvariant();
        if (cc.Length != 2) return null;
        if (Cache.TryGetValue(cc, out var cached)) return cached;
        IImage? image = null;
        try
        {
            var uri = new Uri($"avares://CrimsonX/Assets/Flags/{cc}.png");
            using var stream = Avalonia.Platform.AssetLoader.Open(uri);
            image = new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch
        {
            image = null;
        }
        Cache[cc] = image;
        return image;
    }

    private static List<string>? _preloadCodes;
    private static int _preloadIndex;

    public static void Preload(IEnumerable<string>? codes)
    {
        if (codes == null) return;
        _preloadCodes = codes.Where(code => !string.IsNullOrWhiteSpace(code))
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .ToList();
        _preloadIndex = 0;
        SchedulePreload();
    }

    private static void SchedulePreload()
    {
        var codes = _preloadCodes;
        if (codes == null || _preloadIndex >= codes.Count) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(codes, _preloadCodes)) return;
            int end = Math.Min(_preloadIndex + 8, codes.Count);
            for (; _preloadIndex < end; _preloadIndex++) For(codes[_preloadIndex]);
            SchedulePreload();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }
}

internal static class ContinentIcons
{
    private static readonly Dictionary<string, IImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IImage? For(string? region)
    {
        string slug = Slug(region);
        if (slug.Length == 0) return null;
        if (Cache.TryGetValue(slug, out var cached)) return cached;
        IImage? image = null;
        try
        {
            var uri = new Uri($"avares://CrimsonX/Assets/Continents/{slug}.png");
            using var stream = Avalonia.Platform.AssetLoader.Open(uri);
            image = new Avalonia.Media.Imaging.Bitmap(stream);
        }
        catch
        {
            image = null;
        }
        Cache[slug] = image;
        return image;
    }

    private static string Slug(string? region) => (region ?? "").Trim().ToLowerInvariant() switch
    {
        "all" => "all",
        "africa" => "africa",
        "asia" => "asia",
        "europe" => "europe",
        "oceania" => "oceania",
        "north america" => "north-america",
        "south america" => "south-america",
        _ => ""
    };
}

public partial class NavigationBar : UserControl
{
    public event EventHandler<string>? NavChanged;

    public event EventHandler<bool>? AdBlockerToggled;

    private bool _syncingAdBlocker;

    private static readonly IBrush AdBlockShieldIdle = new SolidColorBrush(Color.Parse("#909090"));

    private static readonly IBrush AdBlockShieldOn = new SolidColorBrush(Color.Parse("#68D391"));

    private bool _themesTabOpen;

    private string _mode = "REGIONS";

    public NavigationBar()
    {
        InitializeComponent();
        var lstLocations = this.FindControl<ItemsControl>("lstLocations");
        if (lstLocations != null) lstLocations.ItemsSource = LocationOptions;
        CountryExitFeed.Changed += OnCountryFeedChanged;
        LocationFlags.Preload(CountryExitFeed.Nodes.Select(node => node.Code));
    }

    private void OnCountryFeedChanged()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            LocationFlags.Preload(CountryExitFeed.Nodes.Select(node => node.Code));
            var popup = this.FindControl<Popup>("LocationsPopup");
            if (popup?.IsOpen == true && CountriesMode) RefreshLocationOptions();
        });
    }

    private bool CountriesMode => string.Equals(_mode, "COUNTRIES", StringComparison.OrdinalIgnoreCase);

    // Localization

    public void ApplyLanguage()
    {
        SetTip("btnNavHome", CrimsonX.Localization.AppStrings.NavHome);
        SetTip("btnNavSplit", CrimsonX.Localization.AppStrings.NavSplitTunneling);
        SetTip("btnNavThemes", CrimsonX.Localization.AppStrings.NavThemes);
        SetTip("btnNavUdp", CrimsonX.Localization.AppStrings.UdpScannerTitle);
        SetTip("btnNavLocations", CrimsonX.Localization.AppStrings.LocationsTitle);
        SetTip("btnNavAppsGames", CrimsonX.Localization.AppStrings.NavAppsGames);
        SetTip("btnNavSettings", CrimsonX.Localization.AppStrings.NavSettings);
        SetTip("btnNavAdBlock", CrimsonX.Localization.AppStrings.AdBlocker);
        var modeRegions = this.FindControl<TextBlock>("lblLocModeRegions");
        if (modeRegions != null) modeRegions.Text = CrimsonX.Localization.AppStrings.LocationsRegions;
        var modeCountries = this.FindControl<TextBlock>("lblLocModeCountries");
        if (modeCountries != null) modeCountries.Text = CrimsonX.Localization.AppStrings.LocationsCountries;
        RefreshLocationOptions();
    }

    private void SetTip(string name, string text)
    {
        var control = this.FindControl<Control>(name);
        if (control != null) CrimsonX.Localization.AppStrings.ApplyToolTip(control, text);
    }

    // Ad & tracker blocker tile

    private void AdBlocker_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton tile)
        {
            ShowAdBlockerIcon(tile.IsChecked == true);
            if (_syncingAdBlocker) return;
            AdBlockerToggled?.Invoke(this, tile.IsChecked == true);
        }
    }

    public void SetAdBlockerState(bool enabled)
    {
        var tile = this.FindControl<ToggleButton>("btnNavAdBlock");
        if (tile == null) return;
        ShowAdBlockerIcon(enabled);
        if (tile.IsChecked == enabled) return;
        _syncingAdBlocker = true;
        try
        {
            tile.IsChecked = enabled;
        }
        finally
        {
            _syncingAdBlocker = false;
        }
    }

    private void ShowAdBlockerIcon(bool enabled)
    {
        var icon = this.FindControl<PathIcon>("adBlockIcon");
        if (icon != null) icon.Foreground = enabled ? AdBlockShieldOn : AdBlockShieldIdle;
    }

    // Themes tile colour

    public static IBrush? ThemesIconBrush(bool selected) => selected ? Brushes.White : null;

    public void ApplyTheme() => ShowThemeIcon();

    private void ShowThemeIcon()
    {
        var icon = this.FindControl<PathIcon>("themeNavIcon");
        if (icon == null) return;
        var brush = ThemesIconBrush(_themesTabOpen);
        if (brush == null) icon.ClearValue(PathIcon.ForegroundProperty);
        else               icon.Foreground = brush;
    }

    // Locations overlay

    public const string AllTag = "*";

    public const string CustomTag = "custom";

    public const string AutoTag = "auto";

    public static readonly string[] ContinentNames = CrimsonX.Localization.CountryContinents.Names;

    public ObservableCollection<LocationOption> LocationOptions { get; } = new();

    public static List<string> ExcludedContinentsFor(IEnumerable<string> allowed)
    {
        var keep = new HashSet<string>(allowed, StringComparer.Ordinal);
        var excluded = new List<string>();
        foreach (var name in ContinentNames)
            if (!keep.Contains(name)) excluded.Add(name);
        return excluded;
    }

    private static IEnumerable<(string FullName, string DisplayName)> ContinentOptions()
    {
        yield return ("Asia", CrimsonX.Localization.AppStrings.ExcludeContinentAsia);
        yield return ("Europe", CrimsonX.Localization.AppStrings.ExcludeContinentEurope);
        yield return ("North America", CrimsonX.Localization.AppStrings.ExcludeContinentNorthAmerica);
        yield return ("South America", CrimsonX.Localization.AppStrings.ExcludeContinentSouthAmerica);
        yield return ("Africa", CrimsonX.Localization.AppStrings.ExcludeContinentAfrica);
        yield return ("Oceania", CrimsonX.Localization.AppStrings.ExcludeContinentOceania);
    }

    private void RefreshLocationOptions()
    {
        var cfg = MainWindow.Instance?.Config;
        _mode = string.Equals(cfg?.LocationsMode, "COUNTRIES", StringComparison.OrdinalIgnoreCase) ? "COUNTRIES" : "REGIONS";
        UpdateModeButtons();
        LocationOptions.Clear();
        if (CountriesMode) BuildCountryOptions(cfg);
        else BuildRegionOptions(cfg);
    }

    private void UpdateSelection()
    {
        var cfg = MainWindow.Instance?.Config;
        if (cfg == null) return;
        if (CountriesMode)
        {
            bool sourceIsCustom = string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase);
            bool auto = cfg.ExitNodeAuto == true;
            bool exitOn = cfg.EnableV2rayChain == true;
            string chosen = (cfg.ExitNodeCountry ?? "").Trim();
            foreach (var option in LocationOptions)
            {
                option.IsSelected = option.Kind switch
                {
                    "auto" => auto,
                    "custom" => sourceIsCustom && !auto,
                    "country" => !sourceIsCustom && exitOn
                                 && string.Equals(option.Tag, chosen, StringComparison.OrdinalIgnoreCase),
                    _ => false
                };
            }
            return;
        }
        var excluded = cfg.ExcludedContinents ?? new List<string>();
        int excludedCount = ContinentNames.Count(name => excluded.Contains(name));
        if (cfg.EnableExcludedContinents && (excludedCount == 0 || excludedCount >= ContinentNames.Length))
            cfg.EnableExcludedContinents = false;
        bool filtering = cfg.EnableExcludedContinents
                         && excludedCount > 0 && excludedCount < ContinentNames.Length;
        foreach (var option in LocationOptions)
        {
            if (option.Kind != "region") continue;
            option.IsSelected = option.Tag == AllTag
                ? !filtering
                : filtering && !excluded.Contains(option.Tag ?? "");
        }
    }

    private void BuildRegionOptions(AppConfig? cfg)
    {
        var excluded = cfg?.ExcludedContinents ?? new List<string>();
        int excludedCount = ContinentNames.Count(name => excluded.Contains(name));
        if (cfg != null && cfg.EnableExcludedContinents && (excludedCount == 0 || excludedCount >= ContinentNames.Length))
            cfg.EnableExcludedContinents = false;
        bool filtering = cfg != null && cfg.EnableExcludedContinents
                         && excludedCount > 0 && excludedCount < ContinentNames.Length;
        LocationOptions.Add(new LocationOption
        {
            Kind = "region",
            Tag = AllTag,
            DisplayName = CrimsonX.Localization.AppStrings.FilterAll,
            FlagImage = ContinentIcons.For("all"),
            IsSelected = !filtering,
        });
        foreach (var (fullName, displayName) in ContinentOptions())
        {
            LocationOptions.Add(new LocationOption
            {
                Kind = "region",
                Tag = fullName,
                DisplayName = displayName,
                FlagImage = ContinentIcons.For(fullName),
                IsSelected = filtering && !excluded.Contains(fullName),
            });
        }
    }

    private void BuildCountryOptions(AppConfig? cfg)
    {
        bool sourceIsCustom = cfg == null
            || string.Equals(cfg.ExitNodeSource, "CUSTOM", StringComparison.OrdinalIgnoreCase);
        bool auto = cfg?.ExitNodeAuto == true;
        bool exitOn = cfg?.EnableV2rayChain == true;
        string chosen = (cfg?.ExitNodeCountry ?? "").Trim();
        LocationOptions.Add(new LocationOption
        {
            Kind = "auto",
            Tag = AutoTag,
            DisplayName = CrimsonX.Localization.AppStrings.ExitNodeAutoRow,
            IconGeometry = LocationIcons.Auto,
            IsSelected = auto,
        });
        if (CountryExitFeed.CustomExitAvailable(cfg))
        {
            LocationOptions.Add(new LocationOption
            {
                Kind = "custom",
                Tag = CustomTag,
                DisplayName = CrimsonX.Localization.AppStrings.ExitNodeCustomRow,
                IconGeometry = LocationIcons.Custom,
                IsSelected = sourceIsCustom && !auto,
            });
        }
        var allowed = CountryExitFeed.AllowedContinents(cfg);
        bool persian = CrimsonX.Localization.AppStrings.IsPersian;
        var nodes = CountryExitFeed.DisplayOrder(
            CountryExitFeed.Nodes.Where(node => CountryExitFeed.IsVisible(node, allowed)), persian);
        foreach (var node in nodes)
        {
            LocationOptions.Add(new LocationOption
            {
                Kind = "country",
                Tag = node.Code,
                FlagCode = node.Code,
                FlagImage = LocationFlags.For(node.Code),
                DisplayName = CountryExitFeed.DisplayName(node, persian),
                IsSelected = !sourceIsCustom && exitOn
                             && string.Equals(node.Code, chosen, StringComparison.OrdinalIgnoreCase),
            });
        }
        if (LocationOptions.All(o => o.Kind != "country"))
        {
            LocationOptions.Add(new LocationOption
            {
                Kind = "info",
                Tag = "",
                DisplayName = CountryExitFeed.Loaded
                    ? CrimsonX.Localization.AppStrings.ExitNodeNoCountries
                    : CrimsonX.Localization.AppStrings.ExitNodeFetching,
            });
        }
    }

    private void UpdateModeButtons()
    {
        SetSelectedClass(this.FindControl<Button>("btnLocModeRegions"), !CountriesMode);
        SetSelectedClass(this.FindControl<Button>("btnLocModeCountries"), CountriesMode);
    }

    private static void SetSelectedClass(Button? button, bool selected)
    {
        if (button == null) return;
        if (selected)
        {
            if (!button.Classes.Contains("selected")) button.Classes.Add("selected");
        }
        else
        {
            button.Classes.Remove("selected");
        }
    }

    private void NavLocations_Changed(object? sender, RoutedEventArgs e)
        => CrimsonX.Services.BackgroundTask.RunOnUi("nav.locations", () => NavLocationsChangedAsync(sender, e));

    private async Task NavLocationsChangedAsync(object? sender, RoutedEventArgs e)
    {
        var tile = sender as ToggleButton;
        var popup = this.FindControl<Popup>("LocationsPopup");
        if (tile == null || popup == null) return;
        if (tile.IsChecked == true)
        {
            CrimsonX.Pages.SettingsPage.Instance?.ClosePopups();
            QuickSettingsPanel.Instance?.ClosePopups();
            RefreshLocationOptions();
            if (CountriesMode) _ = RefreshCountryFeedAsync();
            popup.PlacementTarget = tile;
            if (popup.Child is Border card) card.Classes.Remove("popupOpen");
            popup.IsOpen = true;
            ShowLightDismissLayer(visible: true);
            await Task.Delay(10);
            FitLocationsCard();
            if (popup.IsOpen && popup.Child is Border opened) opened.Classes.Add("popupOpen");
        }
        else if (popup.IsOpen)
        {
            await CloseLocationsAnimatedAsync();
        }
    }

    private void FitLocationsCard()
    {
        var card = this.FindControl<Border>("LocationsCard");
        var regions = this.FindControl<Button>("btnLocModeRegions");
        var countries = this.FindControl<Button>("btnLocModeCountries");
        var regionsLabel = this.FindControl<TextBlock>("lblLocModeRegions");
        var countriesLabel = this.FindControl<TextBlock>("lblLocModeCountries");
        if (card == null || regions == null || countries == null
            || regionsLabel == null || countriesLabel == null) return;
        if (regions.Bounds.Width <= 0 || countries.Bounds.Width <= 0) return;

        double englishRegions = EnglishPillWidth(regions, regionsLabel, "REGIONS");
        double englishCountries = EnglishPillWidth(countries, countriesLabel, "COUNTRIES");
        if (regions.MinWidth < englishRegions) regions.MinWidth = englishRegions;
        if (countries.MinWidth < englishCountries) countries.MinWidth = englishCountries;

        double spacing = Math.Max(0, countries.Bounds.X - regions.Bounds.Right);
        double englishPills = englishRegions + spacing + englishCountries;
        double pills = Math.Max(countries.Bounds.Right - regions.Bounds.X, englishPills);
        double sides = card.BorderThickness.Left + card.BorderThickness.Right
                       + card.Padding.Left + card.Padding.Right;
        double gap = card.Padding.Left;
        double width = Math.Ceiling(pills + sides + gap);

        if (double.IsNaN(card.Width) || Math.Abs(card.Width - width) > 0.5) card.Width = width;
    }

    private static double EnglishPillWidth(Button pill, TextBlock label, string text)
    {
        var probe = new TextBlock
        {
            Text = text,
            FontFamily = label.FontFamily,
            FontSize = label.FontSize,
            FontWeight = label.FontWeight,
            FontStyle = label.FontStyle,
            FontStretch = label.FontStretch,
            LetterSpacing = label.LetterSpacing
        };
        probe.Measure(new global::Avalonia.Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width
             + pill.Padding.Left + pill.Padding.Right
             + pill.BorderThickness.Left + pill.BorderThickness.Right;
    }

    private void LocationsPopup_Closed(object? sender, EventArgs e)
    {
        var tile = this.FindControl<ToggleButton>("btnNavLocations");
        if (tile != null && tile.IsChecked == true) tile.IsChecked = false;
    }

    private async Task CloseLocationsAnimatedAsync()
    {
        var popup = this.FindControl<Popup>("LocationsPopup");
        if (popup == null || !popup.IsOpen) return;
        if (popup.Child is Border card)
        {
            card.Classes.Remove("popupOpen");
            await Task.Delay(200);
        }
        popup.IsOpen = false;
        ShowLightDismissLayer(visible: false);
    }

    public void ClosePopups() => _ = CloseLocationsAnimatedAsync();

    private void ShowLightDismissLayer(bool visible) => MainWindow.Instance?.SetLightDismissLayer(visible);

    private void LocationOption_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not LocationOption option) return;
        var window = MainWindow.Instance;
        var cfg = window?.Config;
        if (cfg == null) return;
        if (option.Kind is "country" or "custom" or "auto")
        {
            ApplyCountryPick(window!, cfg, option);
            return;
        }
        if (option.Kind != "region") return;
        var selected = LocationOptions.Where(o => o.Kind == "region" && o.IsSelected && o.Tag != AllTag)
                                      .Select(o => o.Tag).ToList();
        if (option.Tag == AllTag) selected.Clear();
        else if (!selected.Remove(option.Tag)) selected.Add(option.Tag);
        bool allowEverything = selected.Count == 0;
        cfg.EnableExcludedContinents = !allowEverything;
        cfg.ExcludedContinents = allowEverything ? new List<string>() : ExcludedContinentsFor(selected);
        UpdateSelection();
        CrimsonX.Pages.SettingsPage.Instance?.RefreshExitNodePane();
        window!.RequestConfigSave();
        if (window.State.IsEngineRunning)
            window.ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
    }

    private void LocModeRegions_Click(object? sender, RoutedEventArgs e) => SetLocationsMode("REGIONS");

    private void LocModeCountries_Click(object? sender, RoutedEventArgs e) => SetLocationsMode("COUNTRIES");

    private void SetLocationsMode(string mode)
    {
        var window = MainWindow.Instance;
        if (window?.Config != null) window.Config.LocationsMode = mode;
        _mode = mode;
        RefreshLocationOptions();
        window?.RequestConfigSave();
        if (CountriesMode) _ = RefreshCountryFeedAsync();
    }

    private async Task RefreshCountryFeedAsync()
    {
        var cfg = MainWindow.Instance?.Config;
        try
        {
            if (!CountryExitFeed.Loaded)
            {
                await CountryExitFeed.RefreshAsync(cfg);
                if (CountriesMode) RefreshLocationOptions();
            }
        }
        catch { }
    }

    private void ApplyCountryPick(MainWindow window, AppConfig cfg, LocationOption option)
    {
        bool changed;
        if (option.Kind == "custom")
        {
            if (!CountryExitFeed.CustomExitAvailable(cfg)) return;
            changed = CountryExitFeed.SelectCustom(cfg, arm: true);
        }
        else if (option.Kind == "auto")
        {
            changed = CountryExitFeed.SelectAuto(cfg);
        }
        else
        {
            var node = CountryExitFeed.NodeFor(option.Tag);
            if (node == null) return;
            changed = CountryExitFeed.SelectCountry(cfg, node);
        }
        UpdateSelection();
        window.RequestConfigSave();
        if (changed && window.State.IsEngineRunning) window.SmartRestartXray();
        CrimsonX.Pages.SettingsPage.Instance?.RefreshExitNodePane();
        if (option.Kind is "country" or "auto") ClosePopups();
    }

    // Nav Selection

    public void SelectTab(string tag)
    {
        var radio = this.GetVisualDescendants()
                        .OfType<RadioButton>()
                        .FirstOrDefault(r => r.Tag is string candidate && candidate == tag)
                    ?? this.GetLogicalDescendants()
                        .OfType<RadioButton>()
                        .FirstOrDefault(r => r.Tag is string candidate && candidate == tag);
        if (radio != null) radio.IsChecked = true;
    }

    private void NavButton_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb)
        {
            if (rb.IsChecked == true)
            {
                _themesTabOpen = rb.Tag is "Themes";
                ShowThemeIcon();
                ClosePopups();
                if (rb.Tag is string tag)
                {
                    NavChanged?.Invoke(this, tag);
                }
            }
        }
    }
}
