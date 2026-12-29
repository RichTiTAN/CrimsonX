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
        private bool _dpiTurnPending;

        internal void SyncDpiBypassFromConfig()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            var toggle = this.FindControl<ToggleSwitch>("togDpiBypass");
            if (toggle != null) toggle.IsChecked = cfg.EnableDpiBypass;
            _dpiTurnPending = false;
            string preset = DpiBypass.NormalizePreset(cfg.DpiBypassPreset);
            if (preset == DpiBypass.Turn)
            {
                if (!DpiBypass.TurnReady(cfg))
                {
                    cfg.DpiBypassPreset = DpiBypass.FallbackPreset(cfg);
                    MainWindow.Instance.RequestConfigSave();
                }
                cfg.DpiBypassFallbackPreset = DpiBypass.FallbackPreset(cfg);
            }
            else
            {
                cfg.DpiBypassPreset = preset;
                cfg.DpiBypassFallbackPreset = preset;
            }
            RefreshDpiPresetItems();
            SyncDpiTurnFields();
            SyncBlockReplyToggle();
        }

        internal void ApplyDpiBypassLanguage()
        {
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiBypassTitle"), AppStrings.DpiBypassTitle);
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiPresetTitle"), AppStrings.DpiBypassPresetLabel);
            AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblDpiBypassTitle"), AppStrings.TtDpiBypass);
            AppStrings.ApplyToolTip(this.FindControl<ToggleSwitch>("togDpiBypass"), AppStrings.TtDpiBypass);
            AppStrings.ApplyToolTip(this.FindControl<ComboBox>("cmbDpiPreset"), AppStrings.TtDpiBypassPreset);
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiTurnServers"), AppStrings.DpiTurnServersLabel);
            AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblDpiTurnServers"), AppStrings.TtDpiTurn);
            AppStrings.ApplyToolTip(this.FindControl<TextBox>("txtDpiTurnServers"), AppStrings.TtDpiTurn);
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiTurnUsername"), AppStrings.DpiTurnUsernameLabel);
            AppStrings.Apply(this.FindControl<TextBlock>("lblDpiTurnPassword"), AppStrings.DpiTurnPasswordLabel);
            AppStrings.Apply(this.FindControl<TextBlock>("lblBlockReply"), AppStrings.BlockReplyLabel);
            AppStrings.ApplyToolTip(this.FindControl<TextBlock>("lblBlockReply"), AppStrings.TtBlockReply);
            AppStrings.ApplyToolTip(this.FindControl<ToggleSwitch>("togBlockReply"), AppStrings.TtBlockReply);
            RefreshDpiPresetItems();
            SyncBlockReplyToggle();
        }

        private void SyncDpiTurnFields()
        {
            var cfg = MainWindow.Instance?.Config;
            if (cfg == null) return;
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                var servers = this.FindControl<TextBox>("txtDpiTurnServers");
                if (servers != null) servers.Text = cfg.TurnServers ?? "";
                var user = this.FindControl<TextBox>("txtDpiTurnUsername");
                if (user != null) user.Text = cfg.TurnUsername ?? "";
                var pass = this.FindControl<TextBox>("txtDpiTurnPassword");
                if (pass != null) pass.Text = cfg.TurnPassword ?? "";
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        private void RefreshDpiTurnVisibility()
        {
            var panel = this.FindControl<StackPanel>("panDpiTurn");
            if (panel == null) return;
            var cfg = MainWindow.Instance?.Config;
            bool turnSelected = _dpiTurnPending
                || string.Equals(DpiBypass.NormalizePreset(cfg?.DpiBypassPreset), DpiBypass.Turn, StringComparison.Ordinal);
            panel.IsVisible = cfg != null && turnSelected;
        }

        private void TurnField_TextChanged(object? sender, TextChangedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var window = MainWindow.Instance;
            if (window == null) return;
            var cfg = window.Config;
            string servers = this.FindControl<TextBox>("txtDpiTurnServers")?.Text ?? "";
            string user = this.FindControl<TextBox>("txtDpiTurnUsername")?.Text ?? "";
            string pass = this.FindControl<TextBox>("txtDpiTurnPassword")?.Text ?? "";
            if (servers == (cfg.TurnServers ?? "") && user == (cfg.TurnUsername ?? "") && pass == (cfg.TurnPassword ?? "")) return;
            cfg.TurnServers = servers;
            cfg.TurnUsername = user;
            cfg.TurnPassword = pass;
            bool turnSelected = _dpiTurnPending
                || string.Equals(DpiBypass.NormalizePreset(cfg.DpiBypassPreset), DpiBypass.Turn, StringComparison.Ordinal);
            if (turnSelected)
            {
                if (DpiBypass.TurnReady(cfg))
                {
                    if (!string.Equals(DpiBypass.NormalizePreset(cfg.DpiBypassPreset), DpiBypass.Turn, StringComparison.Ordinal))
                    {
                        cfg.DpiBypassPreset = DpiBypass.Turn;
                        _dpiTurnPending = false;
                    }
                }
                else
                {
                    _dpiTurnPending = true;
                    if (!string.Equals(DpiBypass.NormalizePreset(cfg.DpiBypassPreset), DpiBypass.FallbackPreset(cfg), StringComparison.Ordinal))
                        cfg.DpiBypassPreset = DpiBypass.FallbackPreset(cfg);
                }
                RefreshDpiPresetCaption();
                RefreshDpiTurnVisibility();
            }
            window.RequestConfigSave();
        }

        private void SyncBlockReplyToggle()
        {
            var toggle = this.FindControl<ToggleSwitch>("togBlockReply");
            if (toggle == null) return;
            var cfg = MainWindow.Instance?.Config;
            bool wasInit = _isInitializingSettings;
            _isInitializingSettings = true;
            try
            {
                toggle.IsChecked = cfg?.BlockHttpReply == true;
            }
            finally
            {
                _isInitializingSettings = wasInit;
            }
        }

        private void togBlockReply_IsCheckedChanged(object? sender, RoutedEventArgs e)
        {
            if (_isInitializingSettings) return;
            var window = MainWindow.Instance;
            if (window == null) return;
            bool on = (sender as ToggleSwitch)?.IsChecked == true;
            if (window.Config.BlockHttpReply == on) return;
            window.Config.BlockHttpReply = on;
            window.RequestConfigSave();
            if (window.State.IsEngineRunning || window.State.IsConnected)
                window.ShowToast(AppStrings.ToastReconnectChanges);
        }

        private void RefreshDpiPresetItems()
        {
            var combo = this.FindControl<ComboBox>("cmbDpiPreset");
            if (combo == null) return;
            var cfg = MainWindow.Instance?.Config;
            var names = new List<string>();
            foreach (string preset in DpiBypass.Presets) names.Add(AppStrings.DpiBypassPresetName(preset));
            string selected = _dpiTurnPending ? DpiBypass.Turn : DpiBypass.NormalizePreset(cfg?.DpiBypassPreset);
            int index = Array.IndexOf(DpiBypass.Presets, selected);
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
            RefreshDpiTurnVisibility();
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
            var cfg = window.Config;
            if (string.Equals(preset, DpiBypass.Turn, StringComparison.Ordinal))
            {
                _dpiTurnPending = !DpiBypass.TurnReady(cfg);
                if (_dpiTurnPending)
                {
                    RefreshDpiPresetCaption();
                    RefreshDpiTurnVisibility();
                    return;
                }
                if (string.Equals(DpiBypass.NormalizePreset(cfg.DpiBypassPreset), preset, StringComparison.Ordinal))
                {
                    RefreshDpiPresetCaption();
                    RefreshDpiTurnVisibility();
                    return;
                }
                cfg.DpiBypassPreset = preset;
            }
            else
            {
                _dpiTurnPending = false;
                cfg.DpiBypassFallbackPreset = preset;
                if (string.Equals(DpiBypass.NormalizePreset(cfg.DpiBypassPreset), preset, StringComparison.Ordinal))
                {
                    RefreshDpiPresetCaption();
                    RefreshDpiTurnVisibility();
                    return;
                }
                cfg.DpiBypassPreset = preset;
            }
            RefreshDpiPresetCaption();
            RefreshDpiTurnVisibility();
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
            if (!open && _dpiTurnPending)
            {
                _dpiTurnPending = false;
                var window = MainWindow.Instance;
                var cfg = window?.Config;
                if (cfg != null)
                {
                    string fallback = DpiBypass.FallbackPreset(cfg);
                    if (!string.Equals(DpiBypass.NormalizePreset(cfg.DpiBypassPreset), fallback, StringComparison.Ordinal))
                    {
                        cfg.DpiBypassPreset = fallback;
                        window?.RequestConfigSave();
                    }
                    var combo = this.FindControl<ComboBox>("cmbDpiPreset");
                    int index = Array.IndexOf(DpiBypass.Presets, fallback);
                    if (combo != null && index >= 0)
                    {
                        bool wasInit = _isInitializingSettings;
                        _isInitializingSettings = true;
                        try
                        {
                            combo.SelectedIndex = index;
                        }
                        finally
                        {
                            _isInitializingSettings = wasInit;
                        }
                    }
                }
                RefreshDpiPresetCaption();
                RefreshDpiTurnVisibility();
            }
            pan.MaxHeight = open ? 200 : 0;
            pan.Opacity = open ? 1 : 0;
            if (ico != null) ico.RenderTransform = new RotateTransform(open ? 180 : 0);
            if (panToggle != null) panToggle.CornerRadius = open ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
            if (btnToggle != null) btnToggle.CornerRadius = open ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        }
    }
}

