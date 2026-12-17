/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;

namespace CrimsonX.Behaviors
{
    public static class SmoothScrollBehavior
    {
        private const double EdgeTolerance = 0.5;

        public static readonly AttachedProperty<bool> IsEnabledProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(SmoothScrollBehavior), false);

        public static bool GetIsEnabled(AvaloniaObject element) => element.GetValue(IsEnabledProperty);
        public static void SetIsEnabled(AvaloniaObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        public static readonly AttachedProperty<double> StepProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, double>("Step", typeof(SmoothScrollBehavior), 170.0);

        public static double GetStep(AvaloniaObject element) => element.GetValue(StepProperty);
        public static void SetStep(AvaloniaObject element, double value) => element.SetValue(StepProperty, value);

        public static readonly AttachedProperty<bool> ChainAtEdgeProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("ChainAtEdge", typeof(SmoothScrollBehavior), false);

        public static bool GetChainAtEdge(AvaloniaObject element) => element.GetValue(ChainAtEdgeProperty);
        public static void SetChainAtEdge(AvaloniaObject element, bool value) => element.SetValue(ChainAtEdgeProperty, value);

        public static void Cancel(ScrollViewer scroller)
        {
            _activeStates.RemoveAll(s => s.Scroller == scroller);
            if (_activeStates.Count == 0) _animTimer?.Stop();
        }

        private sealed class ScrollState
        {
            public ScrollViewer Scroller = null!;
            public double TargetOffset;
            public double Velocity;
        }

        private static readonly List<ScrollState> _activeStates = new();
        private static DispatcherTimer? _animTimer;

        static SmoothScrollBehavior()
        {
            IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
        }

        private static void OnIsEnabledChanged(ScrollViewer scroller, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
            {
                scroller.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            }
            else
            {
                scroller.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
                _activeStates.RemoveAll(s => s.Scroller == scroller);
                if (_activeStates.Count == 0) _animTimer?.Stop();
            }
        }

        private static void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (sender is ScrollViewer scroller)
            {
                if (e.Handled || e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control))
                    return;
                var visual = e.Source as Avalonia.Visual;
                ScrollViewer? targetScroller = null;
                while (visual != null)
                {
                    if (visual is ScrollViewer sv && sv.Extent.Height > sv.Viewport.Height)
                    {
                        double max = sv.Extent.Height - sv.Viewport.Height;
                        bool chain = GetChainAtEdge(sv);
                        double y = chain
                            ? (_activeStates.FirstOrDefault(s => s.Scroller == sv)?.TargetOffset ?? sv.Offset.Y)
                            : sv.Offset.Y;
                        double edge = chain ? EdgeTolerance : 0;
                        bool canScroll = !((y <= edge && e.Delta.Y > 0) || (y >= max - edge && e.Delta.Y < 0));
                        if (canScroll)
                        {
                            targetScroller = sv;
                            break;
                        }
                    }
                    visual = visual.GetVisualParent();
                }
                if (targetScroller != null && targetScroller != scroller)
                    return;
                if (targetScroller != scroller)
                    return;
                var state = _activeStates.FirstOrDefault(s => s.Scroller == scroller);
                if (state == null)
                {
                    state = new ScrollState { Scroller = scroller, TargetOffset = scroller.Offset.Y };
                    _activeStates.Add(state);
                }
                if (Math.Sign(e.Delta.Y) != Math.Sign(state.Velocity))
                {
                    state.Velocity = 0;
                }
                double scrollAmount = GetStep(scroller);
                state.Velocity += e.Delta.Y * scrollAmount;
                state.TargetOffset = scroller.Offset.Y - state.Velocity;
                double maxOffset = scroller.Extent.Height - scroller.Viewport.Height;
                state.TargetOffset = Math.Max(0, Math.Min(state.TargetOffset, maxOffset));
                e.Handled = true;
                if (_animTimer == null)
                {
                    _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) }; 
                    _animTimer.Tick += AnimTimer_Tick;
                }
                if (!_animTimer.IsEnabled)
                    _animTimer.Start();
            }
        }

        private static void AnimTimer_Tick(object? sender, EventArgs e)
        {
            bool anyActive = false;
            for (int i = _activeStates.Count - 1; i >= 0; i--)
            {
                var state = _activeStates[i];
                var scroller = state.Scroller;
                double currentOffset = scroller.Offset.Y;
                double diff = state.TargetOffset - currentOffset;
                state.Velocity *= 0.82; 
                if (Math.Abs(diff) < 1.0 && Math.Abs(state.Velocity) < 1.0)
                {
                    scroller.Offset = new Vector(scroller.Offset.X, state.TargetOffset);
                    _activeStates.RemoveAt(i);
                }
                else
                {
                    double easeAmount = diff * 0.252; 
                    scroller.Offset = new Vector(scroller.Offset.X, currentOffset + easeAmount);
                    anyActive = true;
                }
            }
            if (!anyActive)
                _animTimer?.Stop();
        }
    }
}
