/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System;
using System.Collections.Generic;

namespace CrimsonX.Behaviors
{
    public static class ScrollScrimBehavior
    {
        private const double BandFraction = 0.03;

        private const double BandMidFraction = 0.5;

        private static readonly Color BandMidColour = Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF);
        private static readonly Dictionary<ScrollViewer, (bool Top, double Inset)> MaskStates = new();

        public static readonly AttachedProperty<bool> IsEnabledProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(ScrollScrimBehavior), false);

        public static bool GetIsEnabled(AvaloniaObject element) => element.GetValue(IsEnabledProperty);
        public static void SetIsEnabled(AvaloniaObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        public static readonly AttachedProperty<bool> FadeTopProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("FadeTop", typeof(ScrollScrimBehavior), true);

        public static bool GetFadeTop(AvaloniaObject element) => element.GetValue(FadeTopProperty);
        public static void SetFadeTop(AvaloniaObject element, bool value) => element.SetValue(FadeTopProperty, value);

        public static readonly AttachedProperty<double> TopInsetProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, double>("TopInset", typeof(ScrollScrimBehavior), 0d);

        public static double GetTopInset(AvaloniaObject element) => element.GetValue(TopInsetProperty);
        public static void SetTopInset(AvaloniaObject element, double value) => element.SetValue(TopInsetProperty, value);

        static ScrollScrimBehavior()
        {
            IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
            FadeTopProperty.Changed.AddClassHandler<ScrollViewer>((scroller, _) => Apply(scroller));
            TopInsetProperty.Changed.AddClassHandler<ScrollViewer>((scroller, _) => Apply(scroller));
        }

        private static void OnIsEnabledChanged(ScrollViewer scroller, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
            {
                scroller.ScrollChanged += OnScrollChanged;
                scroller.SizeChanged += OnSizeChanged;
                Apply(scroller);
            }
            else
            {
                scroller.ScrollChanged -= OnScrollChanged;
                scroller.SizeChanged -= OnSizeChanged;
                MaskStates.Remove(scroller);
                scroller.OpacityMask = null;
            }
        }

        private static void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (sender is ScrollViewer scroller) Apply(scroller);
        }

        private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            if (sender is ScrollViewer scroller) Apply(scroller);
        }

        private static void Apply(ScrollViewer scroller)
        {
            bool fadeTop = GetFadeTop(scroller);
            bool topBand = fadeTop && scroller.Offset.Y > 0.5;
            double insetFraction = topBand ? InsetFraction(scroller.Bounds.Height, GetTopInset(scroller)) : 0;
            if (MaskStates.TryGetValue(scroller, out var last)
                && last.Top == topBand
                && Math.Abs(last.Inset - insetFraction) < 0.001)
                return;
            MaskStates[scroller] = (topBand, insetFraction);
            scroller.OpacityMask = BuildMask(topBand, insetFraction);
        }

        public static double InsetFraction(double viewportHeight, double insetPixels)
        {
            if (viewportHeight <= 0 || insetPixels <= 0) return 0;
            double cap = Math.Max(0, 1 - (BandFraction * 2) - 0.01);
            double fraction = insetPixels / viewportHeight;
            return fraction > cap ? cap : fraction;
        }

        public static IBrush BuildMask(bool topBand, double insetFraction = 0)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative)
            };
            double edge = BandFraction;
            double mid = BandFraction * BandMidFraction;
            double start = topBand && insetFraction > 0 ? insetFraction : 0;
            brush.GradientStops.Add(new GradientStop(topBand ? Colors.Transparent : Colors.White, 0));
            if (start > 0) brush.GradientStops.Add(new GradientStop(Colors.Transparent, start));
            brush.GradientStops.Add(new GradientStop(topBand ? BandMidColour : Colors.White, start + mid));
            brush.GradientStops.Add(new GradientStop(Colors.White, start + edge));
            brush.GradientStops.Add(new GradientStop(Colors.White, 1 - edge));
            brush.GradientStops.Add(new GradientStop(BandMidColour, 1 - mid));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            return brush;
        }
    }
}
