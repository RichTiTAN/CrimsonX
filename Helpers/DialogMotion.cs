/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CrimsonX.Helpers
{
    public static class DialogMotion
    {
        private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(140);
        private static readonly ConditionalWeakTable<Window, State> Tracked =
            new ConditionalWeakTable<Window, State>();

        private sealed class State
        {
            public bool AllowClose;
            public bool Closing;
        }

        public static void Attach(Window window)
        {
            if (Tracked.TryGetValue(window, out _)) return;
            var state = new State();
            Tracked.Add(window, state);
            window.Opacity = MotionService.IsPaused ? 1 : 0;
            if (!MotionService.IsPaused)
            {
                window.Transitions = new Transitions
                {
                    new DoubleTransition
                    {
                        Property = Visual.OpacityProperty,
                        Duration = FadeDuration,
                        Easing = new CubicEaseOut()
                    }
                };
                window.Opened += (_, _) => window.Opacity = 1;
            }
            window.Closing += (_, e) =>
            {
                if (state.AllowClose) return;
                if (e.Cancel) return;
                if (MotionService.IsPaused) return;
                e.Cancel = true;
                _ = FadeOutAndClose(window, state, null);
            };
        }

        public static void Close(Window window, object? result)
        {
            if (!Tracked.TryGetValue(window, out var state))
            {
                window.Close(result);
                return;
            }
            if (state.Closing || state.AllowClose) return;
            if (MotionService.IsPaused)
            {
                state.AllowClose = true;
                window.Close(result);
                return;
            }
            if (!window.IsVisible)
            {
                state.AllowClose = true;
                window.Close(result);
                return;
            }
            _ = FadeOutAndClose(window, state, result);
        }

        private static async Task FadeOutAndClose(Window window, State state, object? result)
        {
            if (state.Closing) return;
            if (MotionService.IsPaused)
            {
                state.AllowClose = true;
                window.Close(result);
                return;
            }
            state.Closing = true;
            window.Opacity = 0;
            await Task.Delay(FadeDuration + TimeSpan.FromMilliseconds(30));
            Dispatcher.UIThread.Post(() =>
            {
                state.AllowClose = true;
                window.Close(result);
                if (!window.IsVisible) return;
                state.AllowClose = false;
                state.Closing = false;
                window.Opacity = 1;
            });
        }
    }
}
