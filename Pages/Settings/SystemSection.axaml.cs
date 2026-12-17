/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CrimsonX.Pages
{
    public partial class SystemSection : SettingsSectionBase
    {
        public SystemSection()
        {
            InitializeComponent();
        }

        internal void SyncFromConfig()
        {
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                var _cfg = MainWindow.Instance.Config;
                var btnDebugTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnDebugTog");
                if (btnDebugTog != null) btnDebugTog.IsChecked = _cfg.DebugMode;
                var togDisableBgChecks = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togDisableBgChecks");
                if (togDisableBgChecks != null) togDisableBgChecks.IsChecked = _cfg.DisableBackgroundChecks;
                var togDisableRefreshTimer = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("togDisableRefreshTimer");
                if (togDisableRefreshTimer != null) togDisableRefreshTimer.IsChecked = _cfg.DisableRefreshTimer;
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        private void SectionToggle_Click(object? sender, RoutedEventArgs e) => ToggleSection();

        internal void ApplyLanguage()
        {
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            Button? B(string name)    => this.FindControl<Button>(name);
            var lblLanguage = F("lblCurrentLanguage");
            if (lblLanguage != null) lblLanguage.Text = CrimsonX.Localization.AppStrings.LblLanguageName;
            CrimsonX.Localization.AppStrings.Apply(F("lblSectionSystem"), CrimsonX.Localization.AppStrings.SectionSystem);
            var tbDisableBgChecks = F("lblDisableBgChecks");
            CrimsonX.Localization.AppStrings.Apply(tbDisableBgChecks, CrimsonX.Localization.AppStrings.DisableBackgroundChecks);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbDisableBgChecks, CrimsonX.Localization.AppStrings.TtDisableBackgroundChecks);
            var tbDisableRefreshTimer = F("lblDisableRefreshTimer");
            CrimsonX.Localization.AppStrings.Apply(tbDisableRefreshTimer, CrimsonX.Localization.AppStrings.DisableRefreshTimer);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbDisableRefreshTimer, CrimsonX.Localization.AppStrings.TtDisableRefreshTimer);
            var tbLanguageSetting = this.FindControl<TextBlock>("lblLanguageSetting");
            CrimsonX.Localization.AppStrings.Apply(tbLanguageSetting, CrimsonX.Localization.AppStrings.LanguageSetting);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbLanguageSetting, CrimsonX.Localization.AppStrings.TtLanguage);
            var tbDebugMode = this.FindControl<TextBlock>("lblDebugMode");
            CrimsonX.Localization.AppStrings.Apply(tbDebugMode, CrimsonX.Localization.AppStrings.DebugMode);
            CrimsonX.Localization.AppStrings.ApplyToolTip(tbDebugMode, CrimsonX.Localization.AppStrings.TtDebugMode);
            CrimsonX.Localization.AppStrings.Apply(F("lblDesktopShortcut"),  CrimsonX.Localization.AppStrings.DesktopShortcut);
            CrimsonX.Localization.AppStrings.Apply(F("lblStartMenuShortcut"), CrimsonX.Localization.AppStrings.StartMenuShortcut);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnDesktopShortcut"), CrimsonX.Localization.AppStrings.Create);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnStartMenuShortcut"), CrimsonX.Localization.AppStrings.Create);
            CrimsonX.Localization.AppStrings.Apply(F("lblClearWorkingCache"),  CrimsonX.Localization.AppStrings.ClearWorkingCache);
            CrimsonX.Localization.AppStrings.Apply(F("lblClearFetchedCache"),  CrimsonX.Localization.AppStrings.ClearFetchedCache);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblClearWorkingCache"), CrimsonX.Localization.AppStrings.TtClearWorkingCache);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblClearFetchedCache"), CrimsonX.Localization.AppStrings.TtClearFetchedCache);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnClearWorkingCache"), CrimsonX.Localization.AppStrings.Clear);
            CrimsonX.Localization.AppStrings.ApplyBtn(B("btnClearFetchedCache"), CrimsonX.Localization.AppStrings.Clear);
        }

        private async void SettingTog_CheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            try
            {
                if (_isInitializingSettings) return;
                var tog = sender as global::Avalonia.Controls.ToggleSwitch;
                if (tog == null) return;
                bool val = tog.IsChecked ?? false;
                switch (tog.Name)
                {
                    case "btnDebugTog":
                        MainWindow.Instance.Config.DebugMode = val;
                        CrimsonX.Services.SimpleLogger.EnableLogging = val;
                        MainWindow.Instance.SyncDebugDiagnostics(val);
                        break;
                    case "togDisableBgChecks":
                        MainWindow.Instance.Config.DisableBackgroundChecks = val;
                        break;
                    case "togDisableRefreshTimer":
                        MainWindow.Instance.Config.DisableRefreshTimer = val;
                        break;
                }
                MainWindow.Instance.RequestConfigSave();
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        private void Shortcut_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            var btn = sender as global::Avalonia.Controls.Button;
            if (btn == null) return;
            try
            {
                Type? wshType = Type.GetTypeFromProgID("WScript.Shell");
                if (wshType == null) return;
                var ws = (dynamic)Activator.CreateInstance(wshType)!;
                string destPath = "";
                if (btn.Name == "btnDesktopShortcut")
                {
                    destPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop), "CrimsonX.lnk");
                }
                else if (btn.Name == "btnStartMenuShortcut")
                {
                    string programsPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.StartMenu), "Programs");
                    if (!System.IO.Directory.Exists(programsPath)) System.IO.Directory.CreateDirectory(programsPath);
                    destPath = System.IO.Path.Combine(programsPath, "CrimsonX.lnk");
                }
                dynamic sc = ws.CreateShortcut(destPath);
                sc.TargetPath = System.Environment.ProcessPath ?? "";
                sc.WorkingDirectory = MainWindow.Instance.Config.BaseDir;
                sc.Save();
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastShortcutCreated, kind: ToastKind.Success);
            }
            catch
            {
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastShortcutFailed, ToastKind.Error);
            }
        }

        private void ClearWorkingCache_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            try
            {
                string cachePath = MainWindow.Instance.GetAppPath(@"Data\cache\cache.bin");
                if (System.IO.File.Exists(cachePath))
                    System.IO.File.Delete(cachePath);
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastCacheCleared, kind: ToastKind.Success);
            }
            catch
            {
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastCacheClearFailed, ToastKind.Error);
            }
        }

        private void ClearFetchedCache_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        {
            try
            {
                string cacheDir = MainWindow.Instance.GetAppPath(@"Data\cache");
                if (System.IO.Directory.Exists(cacheDir))
                {
                    foreach (var file in System.IO.Directory.GetFiles(cacheDir, "worker_*.bin"))
                    {
                        try { System.IO.File.Delete(file); } catch { }
                    }
                }
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastCacheCleared, kind: ToastKind.Success);
            }
            catch
            {
                MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastCacheClearFailed, ToastKind.Error);
            }
        }

        private async void BtnLanguage_Click(object? sender, RoutedEventArgs e)
        {
            try
            {
                bool isSelf = LanguagePopup != null && LanguagePopup.IsOpen && LanguagePopup.PlacementTarget?.Name == "btnLanguage";
                if (isSelf)
                {
                    _ = CloseLanguagePopupAsync();
                    return;
                }
                if (LanguagePopup != null && LanguagePopup.IsOpen)
                {
                    LanguagePopup.IsOpen = false;
                    if (LanguagePopup.Child is Border oldBorder) oldBorder.Classes.Remove("popupOpen");
                }
                Host?.ClosePopups();
                if (LanguagePopup != null)
                {
                    LanguagePopup.PlacementTarget  = this.FindControl<Control>("btnLanguage");
                    LanguagePopup.Placement        = PlacementMode.Bottom;
                    LanguagePopup.HorizontalOffset = 0;
                    LanguagePopup.VerticalOffset   = 5;
                    LanguagePopup.IsOpen           = true;
                    var sld = MainWindow.Instance.FindControl<global::Avalonia.Controls.Border>("LightDismissOverlay");
                    if (sld != null) sld.IsVisible = true;
                    await Task.Delay(10);
                    if (LanguagePopup.Child is Border border) border.Classes.Add("popupOpen");
                }
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }

        private void LanguageOption_Click(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string lang)
            {
                var lbl = this.FindControl<TextBlock>("lblCurrentLanguage");
                if (lbl != null) lbl.Text = lang;
                MainWindow.Instance.Config.Language = lang;
                MainWindow.Instance.SaveConfig();
                MainWindow.Instance.ApplyLanguage();
                _ = CloseLanguagePopupAsync();
            }
        }

        private async Task CloseLanguagePopupAsync()
        {
            if (LanguagePopup != null && LanguagePopup.IsOpen)
            {
                var popBorder = LanguagePopup.Child as Border;
                if (popBorder != null)
                {
                    popBorder.Classes.Remove("popupOpen");
                    await Task.Delay(200);
                }
                LanguagePopup.IsOpen = false;
            }
            Host?.UpdateLightDismissOverlay();
        }

        internal bool IsLanguagePopupOpen => LanguagePopup != null && LanguagePopup.IsOpen;

        internal void ClosePopups() => _ = CloseLanguagePopupAsync();
    }
}
