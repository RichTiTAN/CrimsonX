/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CrimsonX.Helpers;
using AS = CrimsonX.Localization.AppStrings;

namespace CrimsonX.Dialogs
{
    public partial class CustomProxyHintDialog : Window
    {
        private const double StepPitch = 230;

        public CustomProxyHintDialog()
        {
            InitializeComponent();
            ApplyLanguage();
            Opened += (_, _) => UpdateNav();
            svSteps.ScrollChanged += (_, _) => UpdateNav();
        }

        private void ApplyLanguage()
        {
            FlowDirection = AS.IsPersian
                ? Avalonia.Media.FlowDirection.RightToLeft
                : Avalonia.Media.FlowDirection.LeftToRight;
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            Title = AS.CustomProxyHintTitle;
            titleBar.Title = Title;
            AS.Apply(F("lblStep1Tag"),  AS.CustomProxyHintStep1Tag, forceLtr: true);
            AS.Apply(F("lblStep1Text"), AS.CustomProxyHintStep1);
            AS.Apply(F("lblStep2Tag"),  AS.CustomProxyHintStep2Tag, forceLtr: true);
            AS.Apply(F("lblStep2Text"), AS.CustomProxyHintStep2);
            AS.Apply(F("lblStep3Tag"),  AS.CustomProxyHintStep3Tag, forceLtr: true);
            AS.Apply(F("lblStep3Text"), AS.CustomProxyHintStep3);
            AS.Apply(F("lblStep4Tag"),  AS.CustomProxyHintStep4Tag, forceLtr: true);
            AS.Apply(F("lblStep4Text"), AS.CustomProxyHintStep4);
            var textFlow = AS.IsPersian
                ? Avalonia.Media.FlowDirection.RightToLeft
                : Avalonia.Media.FlowDirection.LeftToRight;
            foreach (string name in new[] { "lblStep1Text", "lblStep2Text", "lblStep3Text", "lblStep4Text" })
            {
                var text = F(name);
                if (text != null) text.FlowDirection = textFlow;
            }
        }

        private void Prev_Click(object? sender, RoutedEventArgs e) => ScrollSteps(-1);

        private void Next_Click(object? sender, RoutedEventArgs e) => ScrollSteps(1);

        private void Close_Click(object? sender, RoutedEventArgs e) => DialogMotion.Close(this, "Close");

        private void ScrollSteps(int direction)
        {
            double max = Math.Max(0, svSteps.Extent.Width - svSteps.Viewport.Width);
            double target = Math.Clamp(svSteps.Offset.X + direction * StepPitch, 0, max);
            svSteps.Offset = new Vector(target, svSteps.Offset.Y);
        }

        private void UpdateNav()
        {
            double max = Math.Max(0, svSteps.Extent.Width - svSteps.Viewport.Width);
            btnPrev.IsEnabled = svSteps.Offset.X > 0.5;
            btnNext.IsEnabled = svSteps.Offset.X < max - 0.5;
        }

        private void Dialog_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) DialogMotion.Close(this, "Close");
        }
    }
}
