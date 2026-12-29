/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CrimsonX.Services;

namespace CrimsonX.Helpers
{
    public class DragReorderHelper
    {
        private static readonly Transitions SlideTransitions = new()
        {
            new DoubleTransition
            {
                Property = TranslateTransform.YProperty,
                Duration = TimeSpan.FromMilliseconds(250),
                Easing = new CubicEaseOut()
            }
        };

        private readonly ItemsControl _itemsControl;
        private readonly string[] _handleNames;
        private readonly Action<int, int> _onReordered;

        private bool _isDragging;
        private Control? _draggedContainer;
        private Panel? _panel;
        private IPointer? _pointer;
        private int _originalIndex = -1;
        private int _currentIndex = -1;
        private Point _startPointerPos;
        private int _glideGeneration;

        public DragReorderHelper(ItemsControl itemsControl, string handleName, Action<int, int> onReordered)
            : this(itemsControl, new[] { handleName }, onReordered)
        {
        }

        public DragReorderHelper(ItemsControl itemsControl, string[] handleNames, Action<int, int> onReordered)
        {
            _itemsControl = itemsControl;
            _handleNames = handleNames ?? new[] { "DragHandle" };
            _onReordered = onReordered;
            _itemsControl.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _itemsControl.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _itemsControl.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _itemsControl.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }

        public void Cancel() => ResetDrag();

        public void Detach()
        {
            ResetDrag();
            _itemsControl.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            _itemsControl.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
            _itemsControl.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
            _itemsControl.RemoveHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost);
        }
        
        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (_isDragging) ResetDrag();
            if (!e.GetCurrentPoint(_itemsControl).Properties.IsLeftButtonPressed) return;
            if (e.Source is not Visual src) return;
            var handle = src.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => _handleNames.Contains(c.Name));
            if (handle == null) return;
            int index = -1;
            Control? container = null;
            foreach (var candidate in src.GetSelfAndVisualAncestors().OfType<ContentPresenter>())
            {
                index = _itemsControl.IndexFromContainer(candidate);
                if (index < 0) continue;
                container = candidate;
                break;
            }
            if (container == null)
            {
                if (SimpleLogger.EnableLogging) LogDrag("press ignored: no container");
                return;
            }
            var panel = _itemsControl.ItemsPanelRoot;
            if (panel == null)
            {
                if (SimpleLogger.EnableLogging) LogDrag("press ignored: no panel");
                return;
            }

            e.Pointer.Capture(_itemsControl);
            _panel = panel;
            _draggedContainer = container;
            _pointer = e.Pointer;
            _originalIndex = index;
            _currentIndex = index;
            _isDragging = true;
            _glideGeneration++;
            _startPointerPos = e.GetPosition(panel);
            container.ZIndex = 1000;
            foreach (Control child in panel.Children)
            {
                if (ReferenceEquals(child, container)) continue;
                if (child.RenderTransform is not TranslateTransform)
                    child.RenderTransform = new TranslateTransform { Transitions = SlideTransitions };
            }
            if (container.RenderTransform is TranslateTransform dragged)
            {
                dragged.Transitions = null;
                dragged.Y = 0;
            }
            else
            {
                container.RenderTransform = new TranslateTransform();
            }
            e.Handled = true;
            if (SimpleLogger.EnableLogging) LogDrag($"start row={index}");
        }

        private static void LogDrag(string message) => SimpleLogger.Log("[AppRules] drag " + message);
        
        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_isDragging || _draggedContainer == null) return;
            var panel = _panel;
            if (panel == null || !panel.Children.Contains(_draggedContainer))
            {
                ResetDrag();
                return;
            }
            var pointer = e.GetPosition(panel);
            if (_draggedContainer.RenderTransform is TranslateTransform dragged)
                dragged.Y = pointer.Y - _startPointerPos.Y;

            int count = 0;
            int target = 0;
            foreach (Control child in panel.Children)
            {
                if (pointer.Y > child.Bounds.Y + child.Bounds.Height / 2) target = count;
                count++;
            }
            if (count == 0) return;
            target = Math.Clamp(target, 0, count - 1);
            if (target != _currentIndex)
            {
                _currentIndex = target;
                double shift = _draggedContainer.Bounds.Height;
                int slot = 0;
                foreach (Control child in panel.Children)
                {
                    int index = slot++;
                    if (index == _originalIndex || ReferenceEquals(child, _draggedContainer)) continue;
                    if (child.RenderTransform is not TranslateTransform move) continue;
                    if (index > _originalIndex && index <= _currentIndex) move.Y = -shift;
                    else if (index < _originalIndex && index >= _currentIndex) move.Y = shift;
                    else move.Y = 0;
                }
            }
            e.Handled = true;
        }

        private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_isDragging) return;
            int from = _originalIndex;
            int to = _currentIndex;
            bool attached = _draggedContainer != null && _panel != null && _panel.Children.Contains(_draggedContainer);
            e.Handled = true;
            if (SimpleLogger.EnableLogging) LogDrag($"drop {from}->{to} attached={attached}");
            if (attached && to != from && to >= 0)
            {
                DropAndSettle(from, to);
                return;
            }
            ResetDrag();
        }

        private void DropAndSettle(int from, int to)
        {
            var panel = _panel;
            var dragged = _draggedContainer;
            var glide = new List<TranslateTransform>();
            double pitch = 0;
            if (panel != null)
            {
                double previous = double.NaN;
                foreach (Control child in panel.Children)
                {
                    double y = child.Bounds.Y;
                    if (!double.IsNaN(previous))
                    {
                        double gap = y - previous;
                        if (gap > 0.5 && (pitch <= 0 || gap < pitch)) pitch = gap;
                    }
                    previous = y;
                }
                if (pitch <= 0) pitch = dragged?.Bounds.Height ?? 0;

                int slot = 0;
                foreach (Control child in panel.Children)
                {
                    int index = slot++;
                    if (child.RenderTransform is not TranslateTransform offset) continue;
                    int target = index;
                    if (index == from) target = to;
                    else if (to > from && index > from && index <= to) target = index - 1;
                    else if (to < from && index >= to && index < from) target = index + 1;
                    double residual = offset.Y - (target - index) * pitch;
                    offset.Transitions = null;
                    offset.Y = residual;
                    glide.Add(offset);
                }
            }
            ClearDragState();
            int generation = ++_glideGeneration;
            _onReordered?.Invoke(from, to);
            if (SimpleLogger.EnableLogging)
            {
                int moved = dragged != null && panel != null ? panel.Children.IndexOf(dragged) : -1;
                LogDrag($"settle pitch={pitch:F1} moved={moved} from={from} to={to} glide={glide.Count}");
            }
            if (glide.Count == 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _glideGeneration) return;
                foreach (var offset in glide) offset.Transitions = SlideTransitions;
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _glideGeneration) return;
                    foreach (var offset in glide) offset.Y = 0;
                }, DispatcherPriority.Render);
            }, DispatcherPriority.Loaded);
        }

        private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (!_isDragging) return;
            if (ReferenceEquals(e.Pointer.Captured, _itemsControl)) return;
            ResetDrag();
        }

        private void ClearDragState()
        {
            _isDragging = false;
            var pointer = _pointer;
            _pointer = null;
            var panel = _panel;
            _panel = null;
            var dragged = _draggedContainer;
            _draggedContainer = null;
            _originalIndex = -1;
            _currentIndex = -1;
            if (panel != null)
            {
                foreach (Control child in panel.Children) child.ZIndex = 0;
            }
            if (dragged != null) dragged.ZIndex = 0;
            if (pointer != null)
            {
                try { pointer.Capture(null); } catch { }
            }
        }

        private void ResetDrag()
        {
            var panel = _panel;
            ClearDragState();
            if (panel == null) return;
            foreach (Control child in panel.Children)
            {
                if (child.RenderTransform is not TranslateTransform transform) continue;
                if (transform.Transitions == null) transform.Transitions = SlideTransitions;
                transform.Y = 0;
            }
        }
    }
}
