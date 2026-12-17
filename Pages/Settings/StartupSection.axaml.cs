/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CrimsonX.Pages
{
    public partial class StartupSection : SettingsSectionBase
    {
        private bool _syncingStartupTab;

        public StartupSection()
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
                var cmbStartup = this.FindControl<global::Avalonia.Controls.ComboBox>("cmbStartupTab");
                if (cmbStartup != null) {
                    int target = (_cfg.StartupTab == "AppsGames") ? 1 : 0;
                    _syncingStartupTab = true;
                    try
                    {
                        if (cmbStartup.SelectedIndex == target)
                            cmbStartup.SelectedIndex = -1;
                        cmbStartup.SelectedIndex = target;
                    }
                    finally
                    {
                        _syncingStartupTab = false;
                    }
                }
                var btnBootTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnBootTog");
                if (btnBootTog != null) btnBootTog.IsChecked = _cfg.LaunchOnBoot;
                var btnAutoTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnAutoTog");
                if (btnAutoTog != null) btnAutoTog.IsChecked = _cfg.AutoStart;
                var btnStartMinTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnStartMinTog");
                if (btnStartMinTog != null) btnStartMinTog.IsChecked = _cfg.StartMinimized;
                var btnTrayTog = this.FindControl<global::Avalonia.Controls.ToggleSwitch>("btnTrayTog");
                if (btnTrayTog != null) btnTrayTog.IsChecked = _cfg.MinimizeToTray;
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        internal void ApplyLanguage()
        {
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            CrimsonX.Localization.AppStrings.Apply(F("lblSectionStartup"), CrimsonX.Localization.AppStrings.SectionStartup);
            CrimsonX.Localization.AppStrings.Apply(F("lblStartupTab"), CrimsonX.Localization.AppStrings.StartupTabLabel);
            CrimsonX.Localization.AppStrings.ApplyToolTip(F("lblStartupTab"), CrimsonX.Localization.AppStrings.TtStartupTab);
            var cbiHome = this.FindControl<global::Avalonia.Controls.ComboBoxItem>("cbiHome");
            if (cbiHome != null) cbiHome.Content = CrimsonX.Localization.AppStrings.NavHome;
            var cbiAppsGames = this.FindControl<global::Avalonia.Controls.ComboBoxItem>("cbiAppsGames");
            if (cbiAppsGames != null) cbiAppsGames.Content = CrimsonX.Localization.AppStrings.TabAppsGames;
            CrimsonX.Localization.AppStrings.Apply(F("lblLaunchOnStartup"),  CrimsonX.Localization.AppStrings.LaunchOnStartup);
            CrimsonX.Localization.AppStrings.Apply(F("lblAutoConnect"), CrimsonX.Localization.AppStrings.AutoConnect);
            CrimsonX.Localization.AppStrings.Apply(F("lblStartMinimized"), CrimsonX.Localization.AppStrings.StartMinimized);
            CrimsonX.Localization.AppStrings.Apply(F("lblMinimizeToTray"), CrimsonX.Localization.AppStrings.MinimizeToTray);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblLaunchOnStartup"), CrimsonX.Localization.AppStrings.TtLaunchOnStartup);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblAutoConnect"), CrimsonX.Localization.AppStrings.TtAutoConnect);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblStartMinimized"), CrimsonX.Localization.AppStrings.TtStartMinimized);
            CrimsonX.Localization.AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblMinimizeToTray"), CrimsonX.Localization.AppStrings.TtMinimizeToTray);
        }

        private void SectionToggle_Click(object? sender, RoutedEventArgs e) => ToggleSection();

        private void CmbStartupTab_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings || _syncingStartupTab) return;
            var cmb = sender as global::Avalonia.Controls.ComboBox;
            if (cmb != null && cmb.SelectedIndex >= 0)
            {
                string newVal = cmb.SelectedIndex == 1 ? "AppsGames" : "Home";
                CrimsonX.Services.SimpleLogger.Log("[Settings] StartupTab changed to: " + newVal);
                MainWindow.Instance.Config.StartupTab = newVal;
                MainWindow.Instance.SaveConfig();
            }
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
                    case "btnBootTog":
                        try {
                            string exe = System.Environment.ProcessPath ?? "";
                            await CrimsonX.Services.ProcessService.UpdateBootScheduledTask(val, exe);
                            MainWindow.Instance.Config.LaunchOnBoot = val;
                        } catch (System.Exception ex) {
                            MainWindow.Instance.Config.LaunchOnBoot = false;
                            tog.IsChecked = false;
                            MainWindow.Instance.ShowToast(CrimsonX.Localization.AppStrings.ToastTaskFailed + ex.Message, ToastKind.Error);
                        }
                        break;
                    case "btnAutoTog":
                        MainWindow.Instance.Config.AutoStart = val;
                        break;
                    case "btnStartMinTog":
                        MainWindow.Instance.Config.StartMinimized = val;
                        break;
                    case "btnTrayTog":
                        MainWindow.Instance.Config.MinimizeToTray = val;
                        break;
                }
                MainWindow.Instance.RequestConfigSave();
            }
            catch (Exception ex)
            {
                CrimsonX.Services.SimpleLogger.Log(ex);
            }
        }
    }
}
