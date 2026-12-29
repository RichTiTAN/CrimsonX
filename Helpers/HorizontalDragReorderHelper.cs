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
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace CrimsonX.Helpers
{
    /// <summary>
    /// Horizontal, variable-width chip reordering. A short movement starts the
    /// drag; a normal click is left alone so the chip can still be selected.
    /// </summary>
    public sealed class HorizontalDragReorderHelper
    {
        private const double DragThreshold = 4;
        private const double AutoScrollEdge = 24;
        private const double AutoScrollStep = 10;
        private const double ChipGap = 3;

        private readonly ItemsControl _itemsControl;
        private readonly ScrollViewer _scroller;
        private readonly string[] _handleNames;
        private readonly Action<int, int> _onReordered;
        private readonly Action? _onDragStarted;
        private readonly Action? _onDragCompleted;

        private bool _pending;
        private bool _dragging;
        private IPointer? _pointer;
        private Control? _container;
        private int _originalIndex = -1;
        private int _currentIndex = -1;
        private Point _startPointer;
        private double _pointerViewportX;
        private double _dragWidth;
        private readonly List<(Control Container, Rect Bounds)> _originalBounds = new();
        private DispatcherTimer? _autoScrollTimer;
        private int _autoScrollDirection;

        public HorizontalDragReorderHelper(
            ItemsControl itemsControl,
            ScrollViewer scroller,
            string handleName,
            Action<int, int> onReordered,
            Action? onDragStarted = null,
            Action? onDragCompleted = null)
        {
            _itemsControl = itemsControl;
            _scroller = scroller;
            _handleNames = new[] { handleName };
            _onReordered = onReordered;
            _onDragStarted = onDragStarted;
            _onDragCompleted = onDragCompleted;

            _itemsControl.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            _itemsControl.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
            _itemsControl.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
            _itemsControl.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Tunnel);
        }

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (_dragging) ResetDrag();
            if (!e.GetCurrentPoint(_itemsControl).Properties.IsLeftButtonPressed) return;
            var source = e.Source as Visual;
            if (source == null) return;
            var handle = source.GetSelfAndVisualAncestors().OfType<Control>()
                .FirstOrDefault(c => _handleNames.Contains(c.Name));
            if (handle == null) return;

            var container = source.GetSelfAndVisualAncestors().OfType<Control>()
                .FirstOrDefault(c => _itemsControl.IndexFromContainer(c) >= 0);
            if (container == null) return;

            _pending = true;
            _dragging = false;
            _container = container;
            _pointer = e.Pointer;
            _originalIndex = _itemsControl.IndexFromContainer(container);
            _currentIndex = _originalIndex;
            _startPointer = e.GetPosition(_itemsControl);
            _pointerViewportX = e.GetPosition(_scroller).X;
            _dragWidth = container.Bounds.Width;
            _originalBounds.Clear();
            foreach (var item in _itemsControl.GetRealizedContainers().OfType<Control>())
            {
                var position = item.TranslatePoint(new Point(0, 0), _itemsControl);
                if (position.HasValue)
                    _originalBounds.Add((item, new Rect(position.Value, item.Bounds.Size)));
            }
        }

        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_pending && !_dragging) return;
            if (!e.GetCurrentPoint(_itemsControl).Properties.IsLeftButtonPressed)
            {
                ResetDrag();
                return;
            }
            var point = e.GetPosition(_itemsControl);
            if (!_dragging)
            {
                if (Math.Abs(point.X - _startPointer.X) < DragThreshold &&
                    Math.Abs(point.Y - _startPointer.Y) < DragThreshold)
                    return;
                BeginDrag(e);
            }

            _pointerViewportX = e.GetPosition(_scroller).X;
            UpdateDrag(point.X);
            UpdateAutoScroll();
            e.Handled = true;
        }

        private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_dragging)
            {
                _pending = false;
                _container = null;
                _pointer = null;
                return;
            }

            StopAutoScroll();
            int oldIndex = _originalIndex;
            int newIndex = _currentIndex;
            var pointer = _pointer;
            _pointer = null;
            _dragging = false;
            _pending = false;

            ResetTransforms();
            _container = null;
            _originalBounds.Clear();
            if (pointer != null)
            {
                try { pointer.Capture(null); } catch { }
            }

            if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
                _onReordered?.Invoke(oldIndex, newIndex);
            _onDragCompleted?.Invoke();
            e.Handled = true;
        }

        private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (!_dragging && !_pending) return;
            if (ReferenceEquals(e.Pointer.Captured, _itemsControl)) return;
            ResetDrag();
        }

        private void BeginDrag(PointerEventArgs e)
        {
            if (_container == null) return;
            _pending = false;
            _dragging = true;
            _container.ZIndex = 1000;
            foreach (var item in _itemsControl.GetRealizedContainers().OfType<Control>())
            {
                if (item.RenderTransform is not TranslateTransform transform)
                {
                    transform = new TranslateTransform();
                    item.RenderTransform = transform;
                }
                if (item == _container)
                {
                    transform.Transitions = null;
                }
                else
                {
                    transform.Transitions = new Transitions
                    {
                        new DoubleTransition
                        {
                            Property = TranslateTransform.XProperty,
                            Duration = TimeSpan.FromMilliseconds(150),
                            Easing = new CubicEaseOut()
                        }
                    };
                }
            }
            e.Pointer.Capture(_itemsControl);
            _onDragStarted?.Invoke();
        }

        private void UpdateDrag(double pointerContentX)
        {
            if (_container?.RenderTransform is TranslateTransform transform)
                transform.X = pointerContentX - _startPointer.X;

            int target = TargetIndex(pointerContentX);
            if (target == _currentIndex) return;
            _currentIndex = target;
            ShiftOtherChips();
        }

        private int TargetIndex(double pointerContentX)
        {
            if (_originalBounds.Count == 0) return _originalIndex;
            int result = _originalBounds.Count - 1;
            for (int i = 0; i < _originalBounds.Count; i++)
            {
                Rect bounds = _originalBounds[i].Bounds;
                if (pointerContentX < bounds.X + bounds.Width / 2)
                {
                    result = i;
                    break;
                }
            }
            return Math.Max(0, Math.Min(_originalBounds.Count - 1, result));
        }

        private void ShiftOtherChips()
        {
            double shift = _dragWidth + ChipGap;
            for (int i = 0; i < _originalBounds.Count; i++)
            {
                var container = _originalBounds[i].Container;
                if (container == _container) continue;
                if (container.RenderTransform is not TranslateTransform transform)
                {
                    transform = new TranslateTransform();
                    container.RenderTransform = transform;
                }
                if (_currentIndex > _originalIndex && i > _originalIndex && i <= _currentIndex)
                    transform.X = -shift;
                else if (_currentIndex < _originalIndex && i < _originalIndex && i >= _currentIndex)
                    transform.X = shift;
                else
                    transform.X = 0;
            }
        }

        private void UpdateAutoScroll()
        {
            double width = _scroller.Viewport.Width;
            int direction = _pointerViewportX < AutoScrollEdge ? -1
                : _pointerViewportX > width - AutoScrollEdge ? 1
                : 0;
            if (direction == 0)
            {
                StopAutoScroll();
                return;
            }

            _autoScrollDirection = direction;
            if (_autoScrollTimer == null)
            {
                _autoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                _autoScrollTimer.Tick += AutoScrollTimer_Tick;
            }
            if (!_autoScrollTimer.IsEnabled)
                _autoScrollTimer.Start();
        }

        private void AutoScrollTimer_Tick(object? sender, EventArgs e)
        {
            if (!_dragging)
            {
                StopAutoScroll();
                return;
            }

            double max = Math.Max(0, _scroller.Extent.Width - _scroller.Viewport.Width);
            if (max <= 0.5) return;
            double next = Math.Max(0, Math.Min(max, _scroller.Offset.X + _autoScrollDirection * AutoScrollStep));
            if (Math.Abs(next - _scroller.Offset.X) < 0.1) return;
            _scroller.Offset = new Vector(next, _scroller.Offset.Y);
            UpdateDrag(_scroller.Offset.X + _pointerViewportX);
        }

        private void StopAutoScroll()
        {
            _autoScrollTimer?.Stop();
            _autoScrollDirection = 0;
        }

        private void ResetDrag()
        {
            StopAutoScroll();
            var pointer = _pointer;
            _pointer = null;
            _dragging = false;
            _pending = false;
            ResetTransforms();
            _container = null;
            _originalBounds.Clear();
            _originalIndex = -1;
            _currentIndex = -1;
            if (pointer != null)
            {
                try { pointer.Capture(null); } catch { }
            }
        }

        private void ResetTransforms()
        {
            if (_container != null) _container.ZIndex = 0;
            foreach (var item in _itemsControl.GetRealizedContainers().OfType<Control>())
            {
                if (item.RenderTransform is TranslateTransform transform)
                {
                    transform.Transitions = null;
                    transform.X = 0;
                }
            }
        }
    }
}
