/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using CrimsonX.Localization;
using CrimsonX.Services;

namespace CrimsonX.Pages
{
    public partial class AdvancedSection
    {
        internal void SyncDpiBypassFromConfig()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            var toggle = this.FindControl<ToggleSwitch>("togDpiBypass");
            if (toggle != null) toggle.IsChecked = cfg.EnableDpiBypass;
            RefreshDpiPresetItems();
        }

        internal void ApplyDpiBypassLanguage()
        {
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiBypassTitle"), AppStrings.DpiBypassTitle);
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiPresetTitle"), AppStrings.DpiBypassPresetLabel);
            AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblDpiBypassTitle"), AppStrings.TtDpiBypass);
            AppStrings.ApplyToolTip(this.FindControl<ToggleSwitch>("togDpiBypass"), AppStrings.TtDpiBypass);
            AppStrings.ApplyToolTip(this.FindControl<ComboBox>("cmbDpiPreset"), AppStrings.TtDpiBypassPreset);
            RefreshDpiPresetItems();
        }

        private void RefreshDpiPresetItems()
        {
            var combo = this.FindControl<ComboBox>("cmbDpiPreset");
            if (combo == null) return;
            var cfg = MainWindow.Instance?.Config;
            var names = new List<string>();
            foreach (string preset in DpiBypass.Presets) names.Add(AppStrings.DpiBypassPresetName(preset));
            int index = cfg == null
                ? 1
                : Array.IndexOf(DpiBypass.Presets, DpiBypass.NormalizePreset(cfg.DpiBypassPreset));
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                combo.ItemsSource = names;
                combo.SelectedIndex = index < 0 ? 1 : index;
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
            RefreshDpiPresetCaption();
        }

        private void RefreshDpiPresetCaption()
        {
            var caption = this.FindControl<TextBlock>("lblDpiPresetCaption");
            if (caption == null) return;
            var cfg = MainWindow.Instance?.Config;
            caption.Text = AppStrings.DpiBypassPresetName(cfg?.DpiBypassPreset);
            caption.IsVisible = cfg?.EnableDpiBypass == true;
        }

        private void togDpiBypass_IsCheckedChanged(object? sender, RoutedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var window = MainWindow.Instance;
            if (window == null) return;
            bool on = (sender as ToggleSwitch)?.IsChecked == true;
            if (window.Config.EnableDpiBypass == on) return;
            window.Config.EnableDpiBypass = on;
            RefreshDpiPresetCaption();
            window.RequestConfigSave();
            if (window.State.IsEngineRunning || window.State.IsConnected)
                window.ShowToast(AppStrings.ToastReconnectChanges);
        }

        private void cmbDpiPreset_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var window = MainWindow.Instance;
            if (window == null || sender is not ComboBox combo) return;
            int index = combo.SelectedIndex;
            if (index < 0 || index >= DpiBypass.Presets.Length) return;
            string preset = DpiBypass.Presets[index];
            if (string.Equals(DpiBypass.NormalizePreset(window.Config.DpiBypassPreset), preset, StringComparison.Ordinal)) return;
            window.Config.DpiBypassPreset = preset;
            RefreshDpiPresetCaption();
            window.RequestConfigSave();
            if (DpiBypass.Enabled(window.Config) && (window.State.IsEngineRunning || window.State.IsConnected))
                window.ShowToast(AppStrings.ToastReconnectChanges);
        }

        private void btnDpiBypassToggle_Click(object? sender, RoutedEventArgs e)
        {
            var src = e.Source as Control;
            while (src != null)
            {
                if (src.Name == "togDpiBypass") return;
                src = src.Parent as Control;
            }
            var pan = this.FindControl<Border>("panDpiBypass");
            var ico = this.FindControl<PathIcon>("icoDpiBypassExpander");
            var panToggle = this.FindControl<Border>("panDpiBypassToggle");
            var btnToggle = this.FindControl<Button>("btnDpiBypassToggle");
            if (pan == null) return;
            bool open = pan.MaxHeight == 0;
            pan.MaxHeight = open ? 120 : 0;
            pan.Opacity = open ? 1 : 0;
            if (ico != null) ico.RenderTransform = new RotateTransform(open ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = open ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = open ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        }
    }
}

