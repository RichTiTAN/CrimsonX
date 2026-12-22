/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using CrimsonX.Services;
using AS = CrimsonX.Localization.AppStrings;

namespace CrimsonX;

public sealed class ProfilePickerItem
{
    public string ProfileId { get; init; } = "";
    public string Name { get; init; } = "";
    public IBrush? Swatch { get; init; }
    public bool HasSwatch => Swatch != null;
    public bool IsActive { get; init; }
}

public partial class MainWindow
{
    private readonly ObservableCollection<ProfilePickerItem> _profilePickerItems = new();
    private bool _profilePickerOpen;
    private bool _profilesHooked;

    // ── Profiles ──

    internal void InitProfiles()
    {
        if (_profilesHooked) return;
        _profilesHooked = true;
        ConnectionProfileService.EnsureLoaded();
        ConnectionProfileService.RepairActiveForConfig();
        ConnectionProfileService.Changed += OnProfilesChanged;
        var lst = this.FindControl<ItemsControl>("lstProfilePicker");
        if (lst != null) lst.ItemsSource = _profilePickerItems;
        UpdateProfilePicker();
    }

    private void OnProfilesChanged()
    {
        if (Dispatcher.UIThread.CheckAccess()) RefreshAfterProfileChange();
        else Dispatcher.UIThread.Post(RefreshAfterProfileChange);
    }

    internal void RefreshAfterProfileChange()
    {
        ApplyWarpUI();
        Pages.SettingsPage.Instance?.SyncUI();
        Pages.SplitTunnelPage.Instance?.SyncUI();
        UpdateProfilePicker();
    }

    internal void UpdateProfilePicker()
    {
        var title = this.FindControl<TextBlock>("lblProfilePopupTitle");
        if (title != null) title.Text = AS.NavProfiles;
        var addEdit = this.FindControl<Button>("btnProfilePickerAddEdit");
        if (addEdit != null) AS.ApplyBtn(addEdit, AS.ProfilesAddEdit);
        if (_profilePickerOpen) FillProfilePicker();
    }

    private static IBrush ProfileSwatch(string? color)
    {
        string hex = ConnectionProfileService.NormalizeColor(color);
        return new SolidColorBrush(Color.Parse(hex));
    }

    private void FillProfilePicker()
    {
        _profilePickerItems.Clear();
        _profilePickerItems.Add(new ProfilePickerItem
        {
            ProfileId = "",
            Name = AS.ProfilesNone,
            IsActive = string.IsNullOrEmpty(ConnectionProfileService.ActiveId)
        });
        string active = ConnectionProfileService.ActiveId;
        foreach (var profile in ConnectionProfileService.Profiles)
        {
            _profilePickerItems.Add(new ProfilePickerItem
            {
                ProfileId = profile.Id,
                Name = profile.Name,
                Swatch = ProfileSwatch(profile.Color),
                IsActive = string.Equals(profile.Id, active, StringComparison.Ordinal)
            });
        }
    }

    private void NavBar_ProfilesOverlayToggled(object? sender, bool open)
    {
        if (!open)
        {
            CloseProfilePopup();
            return;
        }
        if (_profilePickerOpen) return;
        var nav = this.FindControl<Controls.NavigationBar>("navBar");
        var anchor = nav?.ProfilesNavAnchor;
        var popup = this.FindControl<Popup>("ProfilePopup");
        if (nav == null || anchor == null || popup == null) return;
        Pages.SettingsPage.Instance?.ClosePopups();
        Controls.QuickSettingsPanel.Instance?.ClosePopups();
        nav.ClosePopups();
        FillProfilePicker();
        popup.PlacementTarget = anchor;
        popup.Placement = PlacementMode.AnchorAndGravity;
        popup.PlacementAnchor = PopupAnchor.TopRight;
        popup.PlacementGravity = PopupGravity.BottomRight;
        popup.HorizontalOffset = -1;
        popup.VerticalOffset = -12;
        if (popup.Child is Border card) card.Classes.Remove("popupOpen");
        popup.IsOpen = true;
        _profilePickerOpen = true;
        SetLightDismissLayer(true);
        Dispatcher.UIThread.Post(() =>
        {
            if (_profilePickerOpen && popup.Child is Border opened) opened.Classes.Add("popupOpen");
        }, DispatcherPriority.Loaded);
    }

    private async void ProfilePickerAddEdit_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await CloseProfilePopupAsync();
            this.FindControl<Controls.NavigationBar>("navBar")?.SelectTab("Profiles");
        }
        catch (Exception ex)
        {
            SimpleLogger.Log(ex);
        }
    }

    private void ProfilePopup_Closed(object? sender, EventArgs e)
    {
        _profilePickerOpen = false;
        this.FindControl<Controls.NavigationBar>("navBar")?.SetProfilesOverlayOpen(false);
        _profilePickerItems.Clear();
        ConnectionProfileService.Release();
    }

    internal bool IsProfileOverlayOpen => _profilePickerOpen;

    private async Task CloseProfilePopupAsync()
    {
        var nav = this.FindControl<Controls.NavigationBar>("navBar");
        var popup = this.FindControl<Popup>("ProfilePopup");
        nav?.SetProfilesOverlayOpen(false);
        if (popup == null || !popup.IsOpen)
        {
            _profilePickerOpen = false;
            return;
        }
        _profilePickerOpen = false;
        if (popup.Child is Border card)
        {
            card.Classes.Remove("popupOpen");
            await Task.Delay(150);
        }
        popup.IsOpen = false;
        if (nav?.IsLocationsPopupOpen != true) SetLightDismissLayer(false);
    }

    internal void CloseProfilePopup() => _ = CloseProfilePopupAsync();

    private async void ProfilePickerOption_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Control control || control.DataContext is not ProfilePickerItem item) return;
            CloseProfilePopup();
            if (item.ProfileId.Length == 0)
            {
                if (!string.IsNullOrEmpty(ConnectionProfileService.ActiveId)) ConnectionProfileService.Deactivate();
                return;
            }
            if (ConnectionProfileService.IsActive(item.ProfileId))
            {
                ConnectionProfileService.Deactivate();
                return;
            }
            await ConnectionProfileService.ApplyAsync(item.ProfileId);
        }
        catch (Exception ex)
        {
            SimpleLogger.Log(ex);
        }
    }
}