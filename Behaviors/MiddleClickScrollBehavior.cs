/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace CrimsonX.Behaviors
{
    public static class MiddleClickScrollBehavior
    {
        private const double ScrollSpeed = 7.8;
        private const double DeadZone = 4.0;
        private const double LockMoveThreshold = 4.0;
        private const long QuickClickMs = 250;

        public static readonly AttachedProperty<bool> IsEnabledProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(MiddleClickScrollBehavior), false);

        public static bool GetIsEnabled(AvaloniaObject element) => element.GetValue(IsEnabledProperty);
        public static void SetIsEnabled(AvaloniaObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        private sealed class ScrollState
        {
            public ScrollViewer Scroller = null!;
            public IPointer Pointer = null!;
            public Point Origin;
            public Point Position;
            public Cursor? PreviousCursor;
            public Control? Overlay;
            public Stopwatch Clock = Stopwatch.StartNew();
            public bool Locked;
            public bool Moved;
            public long PressStartedAt;
            public List<TopLevel> TopLevels = new();
        }

        private static ScrollState? _state;
        private static readonly DispatcherTimer ScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };

        static MiddleClickScrollBehavior()
        {
            IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
            ScrollTimer.Tick += OnScrollTick;
        }

        private static void OnIsEnabledChanged(ScrollViewer scroller, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
            {
                scroller.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                scroller.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                scroller.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                scroller.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            }
            else
            {
                scroller.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
                scroller.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
                scroller.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
                scroller.RemoveHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost);
                if (_state != null && ReferenceEquals(_state.Scroller, scroller)) End(scroller);
            }
        }

        private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (_state != null) return;
            if (sender is not ScrollViewer scroller) return;
            if (!scroller.IsEffectivelyEnabled) return;
            if (!e.GetCurrentPoint(scroller).Properties.IsMiddleButtonPressed) return;

            var target = FindScrollableAncestor(e.Source as Visual);
            if (!ReferenceEquals(target, scroller) || !CanScroll(scroller)) return;

            SmoothScrollBehavior.Cancel(scroller);
            Point origin = e.GetPosition(scroller);
            _state = new ScrollState
            {
                Scroller = scroller,
                Pointer = e.Pointer,
                Origin = origin,
                Position = origin,
                PreviousCursor = scroller.Cursor,
                PressStartedAt = Environment.TickCount64
            };
            scroller.Cursor = new Cursor(StandardCursorType.SizeAll);
            ShowOverlay(scroller);
            AttachTopLevels(_state, scroller);
            scroller.DetachedFromVisualTree += OnScrollerDetached;
            e.Pointer.Capture(scroller);
            ScrollTimer.Start();
            e.Handled = true;
        }

        private static void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (_state is not { } state || sender is not ScrollViewer scroller) return;
            if (!ReferenceEquals(state.Scroller, scroller) || !ReferenceEquals(state.Pointer, e.Pointer)) return;
            state.Position = e.GetPosition(scroller);
            if (Math.Abs(state.Position.X - state.Origin.X) >= LockMoveThreshold
                || Math.Abs(state.Position.Y - state.Origin.Y) >= LockMoveThreshold)
                state.Moved = true;
            e.Handled = true;
        }

        private static void OnScrollTick(object? sender, EventArgs e)
        {
            if (_state is not { } state)
            {
                ScrollTimer.Stop();
                return;
            }
            var scroller = state.Scroller;
            if (!CanScroll(scroller))
            {
                End(scroller);
                return;
            }
            double seconds = state.Clock.Elapsed.TotalSeconds;
            state.Clock.Restart();
            seconds = Math.Min(seconds, 0.05);
            double dx = state.Position.X - state.Origin.X;
            double dy = state.Position.Y - state.Origin.Y;
            if (Math.Abs(dx) < DeadZone) dx = 0;
            if (Math.Abs(dy) < DeadZone) dy = 0;
            double maxX = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
            double maxY = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
            double x = Math.Clamp(scroller.Offset.X + dx * ScrollSpeed * seconds, 0, maxX);
            double y = Math.Clamp(scroller.Offset.Y + dy * ScrollSpeed * seconds, 0, maxY);
            if (Math.Abs(x - scroller.Offset.X) < 0.25 && Math.Abs(y - scroller.Offset.Y) < 0.25) return;
            scroller.Offset = new Vector(x, y);
        }

        private static void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (_state is not { } state || sender is not ScrollViewer scroller) return;
            if (!ReferenceEquals(state.Scroller, scroller) || !ReferenceEquals(state.Pointer, e.Pointer)) return;
            if (state.Locked) return;
            bool quickClick = !state.Moved
                && Environment.TickCount64 - state.PressStartedAt <= QuickClickMs;
            if (quickClick)
            {
                LockScroll(scroller, state);
                e.Handled = true;
                return;
            }
            End(scroller);
            e.Handled = true;
        }

        private static void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (_state is not { } state || sender is not ScrollViewer scroller) return;
            if (!ReferenceEquals(state.Scroller, scroller) || state.Locked) return;
            End(scroller);
        }

        private static void LockScroll(ScrollViewer scroller, ScrollState state)
        {
            if (state.TopLevels.Count == 0)
            {
                End(scroller);
                return;
            }
            state.Locked = true;
            foreach (var topLevel in state.TopLevels)
                topLevel.AddHandler(InputElement.PointerMovedEvent, OnGlobalPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            try { state.Pointer.Capture(null); } catch { }
        }

        private static void AttachTopLevels(ScrollState state, ScrollViewer scroller)
        {
            AttachTopLevel(state, TopLevel.GetTopLevel(scroller));
            AttachTopLevel(state, CrimsonX.MainWindow.Instance);
        }

        private static void AttachTopLevel(ScrollState state, TopLevel? topLevel)
        {
            if (topLevel == null || state.TopLevels.Contains(topLevel)) return;
            state.TopLevels.Add(topLevel);
            topLevel.AddHandler(InputElement.PointerPressedEvent, OnGlobalPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }

        private static void OnScrollerDetached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (sender is ScrollViewer scroller) End(scroller);
        }

        private static void OnGlobalPointerMoved(object? sender, PointerEventArgs e)
        {
            if (_state is not { Locked: true } state) return;
            state.Position = e.GetPosition(state.Scroller);
        }

        private static void OnGlobalPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (_state is not { } state) return;
            bool inside = IsInside(state.Scroller, e.GetPosition(state.Scroller));
            bool cancel = state.Locked;
            if (!cancel)
            {
                var point = e.GetCurrentPoint(state.Scroller);
                cancel = point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed;
            }
            if (!cancel) return;
            End(state.Scroller);
            if (inside) e.Handled = true;
        }

        private static void End(ScrollViewer scroller)
        {
            var state = _state;
            if (state == null || !ReferenceEquals(state.Scroller, scroller)) return;
            _state = null;
            ScrollTimer.Stop();
            scroller.DetachedFromVisualTree -= OnScrollerDetached;
            foreach (var topLevel in state.TopLevels)
            {
                topLevel.RemoveHandler(InputElement.PointerMovedEvent, OnGlobalPointerMoved);
                topLevel.RemoveHandler(InputElement.PointerPressedEvent, OnGlobalPointerPressed);
            }
            state.TopLevels.Clear();
            scroller.Cursor = state.PreviousCursor;
            try { AdornerLayer.SetAdorner(scroller, null); } catch { }
            try { state.Pointer.Capture(null); } catch { }
        }

        private static ScrollViewer? FindScrollableAncestor(Visual? visual)
        {
            while (visual != null)
            {
                if (visual is ScrollViewer scroller && CanScroll(scroller)) return scroller;
                visual = visual.GetVisualParent();
            }
            return null;
        }

        private static bool CanScroll(ScrollViewer scroller)
            => scroller.Extent.Width > scroller.Viewport.Width
            || scroller.Extent.Height > scroller.Viewport.Height;

        private static bool IsInside(ScrollViewer scroller, Point point)
            => point.X >= 0 && point.Y >= 0
            && point.X <= scroller.Bounds.Width && point.Y <= scroller.Bounds.Height;

        private static void ShowOverlay(ScrollViewer scroller)
        {
            if (_state == null) return;
            try
            {
                var overlay = new Border
                {
                    Width = scroller.Bounds.Width,
                    Height = scroller.Bounds.Height,
                    Background = Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.SizeAll),
                    IsHitTestVisible = true,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch
                };
                _state.Overlay = overlay;
                AdornerLayer.SetAdorner(scroller, overlay);
            }
            catch
            {
                _state.Overlay = null;
            }
        }
    }
}
