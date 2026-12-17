/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CrimsonX.Pages
{
    public partial class PersonalizationSection : SettingsSectionBase
    {
        public PersonalizationSection()
        {
            InitializeComponent();
        }

        private bool _isInitializing = false;

        private void SectionToggle_Click(object? sender, RoutedEventArgs e) => ToggleSection();

        private void ThemeSelect_Click(object? sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;
            string themeName = btn.CommandParameter?.ToString() ?? "Crimson";
            MainWindow.Instance.Config.ThemeColor = themeName;
            MainWindow.Instance.RequestSave();
            Avalonia.Threading.DispatcherTimer.RunOnce(() => {
                MainWindow.Instance.ApplyTheme(themeName);
            }, System.TimeSpan.FromMilliseconds(300));
        }

        internal void SyncFromConfig()
        {
            _isInitializing = true;
            try
            {
                UpdateGlowButtons();
                var pauseAll = this.FindControl<ToggleSwitch>("togPauseAllAnimations");
                if (pauseAll != null) pauseAll.IsChecked = MainWindow.Instance.Config.PauseAllAnimations;
                MainWindow.Instance.UpdateGlobalAnimations();
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void UpdateGlowButtons()
        {
            var btnPause = this.FindControl<Button>("btnPauseGlows");
            var btnDisable = this.FindControl<Button>("btnDisableGlows");
            if (btnPause != null)
            {
                if (MainWindow.Instance.Config.PauseGlows || MainWindow.Instance.Config.PauseAllAnimations)
                    btnPause.Classes.Add("activeMode");
                else
                    btnPause.Classes.Remove("activeMode");
            }
            if (btnDisable != null)
            {
                if (MainWindow.Instance.Config.DisableGlows)
                    btnDisable.Classes.Add("activeMode");
                else
                    btnDisable.Classes.Remove("activeMode");
            }
        }

        private void btnPauseGlows_Click(object? sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            MainWindow.Instance.Config.PauseGlows = !MainWindow.Instance.Config.PauseGlows;
            UpdateGlowButtons();
            MainWindow.Instance.RequestSave();
            MainWindow.Instance.UpdateGlobalAnimations();
        }

        private void btnDisableGlows_Click(object? sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            MainWindow.Instance.Config.DisableGlows = !MainWindow.Instance.Config.DisableGlows;
            UpdateGlowButtons();
            MainWindow.Instance.RequestSave();
            MainWindow.Instance.UpdateGlobalAnimations();
        }

        private void PauseAllAnimations_CheckedChanged(object? sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            var toggle = sender as ToggleSwitch;
            MainWindow.Instance.Config.PauseAllAnimations = toggle?.IsChecked ?? false;
            UpdateGlowButtons();
            MainWindow.Instance.RequestSave();
            MainWindow.Instance.UpdateGlobalAnimations();
        }

        internal void ApplyLanguage()
        {
            var F = new System.Func<string, Avalonia.Controls.TextBlock>(name => this.FindControl<Avalonia.Controls.TextBlock>(name));
            CrimsonX.Localization.AppStrings.Apply(F("lblSectionPersonalization"), CrimsonX.Localization.AppStrings.SectionPersonalization);
            CrimsonX.Localization.AppStrings.Apply(F("lblChooseAColour"), CrimsonX.Localization.AppStrings.AccentColor);
            CrimsonX.Localization.AppStrings.Apply(F("lblColorCrimson"), CrimsonX.Localization.AppStrings.ColorCrimson);
            CrimsonX.Localization.AppStrings.Apply(F("lblColorBlue"), CrimsonX.Localization.AppStrings.ColorBlue);
            CrimsonX.Localization.AppStrings.Apply(F("lblColorPurple"), CrimsonX.Localization.AppStrings.ColorPurple);
            CrimsonX.Localization.AppStrings.Apply(F("lblColorGreen"), CrimsonX.Localization.AppStrings.ColorGreen);
            CrimsonX.Localization.AppStrings.Apply(F("lblColorPink"), CrimsonX.Localization.AppStrings.ColorPink);
            CrimsonX.Localization.AppStrings.Apply(F("lblColorYellow"), CrimsonX.Localization.AppStrings.ColorYellow);
            CrimsonX.Localization.AppStrings.Apply(F("lblManageGlow"), CrimsonX.Localization.AppStrings.BackgroundGlowSetting);
            CrimsonX.Localization.AppStrings.Apply(F("lblPauseGlows"), CrimsonX.Localization.AppStrings.ThemePauseGlows);
            CrimsonX.Localization.AppStrings.Apply(F("lblDisableGlows"), CrimsonX.Localization.AppStrings.ThemeDisableGlows);
            CrimsonX.Localization.AppStrings.Apply(F("lblPauseAllAnimations"), CrimsonX.Localization.AppStrings.DisableAllAnimations);
        }
    }
}
