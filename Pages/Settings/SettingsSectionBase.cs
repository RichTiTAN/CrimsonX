/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CrimsonX.Models;

namespace CrimsonX.Pages
{
    public abstract class SettingsSectionBase : UserControl
    {
        protected bool _isInitializingSettings;
        internal SettingsPage? Page { get; set; }
        protected SettingsPage? Host => Page ?? SettingsPage.Instance;
        protected static AppConfig? Config => MainWindow.Instance?.Config;
        internal bool IsSectionExpanded { get; private set; }
        protected string SectionKey => GetType().Name.Replace("Section", "");

        private Border? _headerBorder;
        private Border? _contentBorder;
        private Control? _contentStack;
        private Avalonia.Animation.Transitions? _contentTransitions;
        private TranslateTransform? _stickyTransform;
        private bool _isStuck;
        private int _sectionGeneration;

        protected void ToggleSection() => SetSectionExpanded(!IsSectionExpanded);

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            EnsureSwitchTransitions(this);
        }

        internal static void EnsureSwitchTransitions(Visual root)
        {
            foreach (var toggle in root.GetVisualDescendants().OfType<ToggleSwitch>())
            {
                var knobTransitions = toggle.KnobTransitions;
                if (knobTransitions == null) continue;
                foreach (var panel in toggle.GetVisualDescendants().OfType<Panel>())
                {
                    if (panel.Name != "PART_MovingKnobs" || panel.Transitions != null) continue;
                    panel.Transitions = knobTransitions;
                }
            }
        }

        internal void SetSectionExpanded(bool expanded)
        {
            if (expanded == IsSectionExpanded) return;
            var pan = _contentBorder ??= this.FindControl<Border>($"panSection{SectionKey}");
            var ico = this.FindControl<PathIcon>($"icoSection{SectionKey}");
            if (pan == null) return;
            EnsureContentHook(pan);
            int generation = ++_sectionGeneration;
            if (expanded)
            {
                IsSectionExpanded = true;
                pan.IsVisible = true;
                var transitions = _contentTransitions ??= pan.Transitions;
                pan.Transitions = null;
                pan.MaxHeight = 0;
                pan.Opacity = 0;
                pan.Transitions = transitions;
                double target = MeasureContentHeight(pan);
                EnsureSwitchTransitions(pan);
                pan.Opacity = 1;
                if (target > 0) pan.MaxHeight = target;
                else SetMaxHeightImmediate(pan, double.PositiveInfinity);
                if (ico != null) ico.RenderTransform = new RotateTransform(180);
                DispatcherTimer.RunOnce(() =>
                {
                    if (!IsSectionExpanded || generation != _sectionGeneration) return;
                    SetMaxHeightImmediate(pan, double.PositiveInfinity);
                    Host?.RefreshStickyHeaders();
                }, TimeSpan.FromMilliseconds(320));
            }
            else
            {
                IsSectionExpanded = false;
                double current = pan.Bounds.Height;
                if (current <= 0) current = MeasureContentHeight(pan);
                if (ico != null) ico.RenderTransform = new RotateTransform(0);
                if (current > 0)
                {
                    SetMaxHeightImmediate(pan, current);
                    pan.MaxHeight = 0;
                    pan.Opacity = 0;
                    int collapseGeneration = generation;
                    DispatcherTimer.RunOnce(() =>
                    {
                        if (IsSectionExpanded || collapseGeneration != _sectionGeneration) return;
                        pan.IsVisible = false;
                        Host?.RefreshStickyHeaders();
                    }, TimeSpan.FromMilliseconds(320));
                }
                else
                {
                    SetMaxHeightImmediate(pan, 0);
                    pan.Opacity = 0;
                    pan.IsVisible = false;
                }
            }
            Host?.RefreshStickyHeaders();
            OnSectionExpandedChanged(expanded);
        }

        protected virtual void OnSectionExpandedChanged(bool expanded) { }

        private void SetMaxHeightImmediate(Border pan, double value)
        {
            var transitions = _contentTransitions ??= pan.Transitions;
            pan.Transitions = null;
            pan.MaxHeight = value;
            pan.Transitions = transitions;
        }

        private void EnsureContentHook(Border pan)
        {
            if (ReferenceEquals(_contentBorder, pan) && _contentStack != null) return;
            _contentBorder = pan;
            _contentStack = pan.Child as Control;
            if (_contentStack != null) _contentStack.SizeChanged += OnContentSizeChanged;
        }

        private void OnContentSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (!IsSectionExpanded || _contentBorder == null) return;
            if (double.IsPositiveInfinity(_contentBorder.MaxHeight)) Host?.RefreshStickyHeaders();
        }

        private double MeasureContentHeight(Border pan)
        {
            if (pan.Child is Control child)
            {
                double width = pan.Bounds.Width > 0 ? pan.Bounds.Width : (this.Bounds.Width > 0 ? this.Bounds.Width : 520);
                child.Measure(new Size(width, double.PositiveInfinity));
                double height = child.DesiredSize.Height;
                if (height > 0)
                {
                    double chrome = pan.Padding.Top + pan.Padding.Bottom + pan.BorderThickness.Top + pan.BorderThickness.Bottom;
                    return Math.Ceiling(height + chrome);
                }
            }
            return 0;
        }

        internal void UpdateSticky(ScrollViewer scroller)
        {
            var header = _headerBorder ??= this.FindControl<Border>($"panSection{SectionKey}Header");
            var content = _contentBorder ??= this.FindControl<Border>($"panSection{SectionKey}");
            if (header == null || content == null) return;
            if (!IsSectionExpanded || !content.IsVisible)
            {
                ResetSticky(header);
                return;
            }
            var transform = _stickyTransform ??= new TranslateTransform();
            if (!ReferenceEquals(header.RenderTransform, transform)) header.RenderTransform = transform;
            transform.Y = 0;
            Point? headerPoint = header.TranslatePoint(new Point(0, 0), scroller);
            Point? contentPoint = content.TranslatePoint(new Point(0, 0), scroller);
            if (headerPoint == null || contentPoint == null)
            {
                ResetSticky(header);
                return;
            }
            double headerTop = headerPoint.Value.Y;
            double max = contentPoint.Value.Y + content.Bounds.Height - headerTop - header.Bounds.Height;
            double desired = -headerTop;
            double y = desired <= 0 ? 0 : Math.Min(desired, Math.Max(0, max));
            if (y <= 0.01)
            {
                ResetSticky(header);
                return;
            }
            transform.Y = y;
            if (!_isStuck)
            {
                _isStuck = true;
                header.Classes.Add("stuck");
                header.ZIndex = 20;
            }
        }

        private void ResetSticky(Border header)
        {
            if (_stickyTransform != null) _stickyTransform.Y = 0;
            if (!_isStuck) return;
            _isStuck = false;
            header.Classes.Remove("stuck");
            header.ZIndex = 0;
        }

        protected static List<string> AdapterItems()
        {
            var items = new List<string>();
            foreach (var adapter in CrimsonX.Services.ConnectivityService.Snapshot())
            {
                if (!adapter.IsUp) continue;
                if (adapter.Type == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                var ipv4 = adapter.Ipv4Addresses.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(ipv4))
                    items.Add($"{adapter.Name} - {ipv4}");
            }
            return items;
        }
    }
}
