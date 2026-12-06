/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace CrimsonX.Helpers
{
    public static partial class MotionService
    {
        private sealed class TransitionState
        {
            public Transitions? Value;
        }

        private sealed class PageState
        {
            public IPageTransition? Value;
        }

        private static readonly ConditionalWeakTable<Animatable, TransitionState> TransitionStates = new();
        private static readonly List<WeakReference<Animatable>> TransitionTargets = new();
        private static readonly ConditionalWeakTable<Carousel, PageState> PageStates = new();
        private static readonly List<WeakReference<Carousel>> PageTargets = new();
        private static bool _initialized;
        private static bool _paused;

        public static bool IsPaused => _paused;

        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            Animatable.TransitionsProperty.Changed.AddClassHandler<Animatable>(OnTransitionsChanged);
            Carousel.PageTransitionProperty.Changed.AddClassHandler<Carousel>(OnPageTransitionChanged);
        }

        public static void RegisterStyles(Styles styles) => RegisterStylesCore(styles);

        public static void SetPaused(bool paused, Control? root = null, Styles? styles = null)
        {
            if (styles != null) RegisterStylesCore(styles);
            if (_paused == paused)
            {
                if (paused && root != null) ApplyToVisual(root);
                return;
            }

            _paused = paused;
            if (paused)
            {
                DisableStyleAnimations();
                ClearTrackedTransitions();
                ClearTrackedPageTransitions();
                if (root != null) ApplyToVisual(root);
            }
            else
            {
                RestoreTransitions();
                RestorePageTransitions();
                RestoreStyleAnimations();
            }
        }

        private static void OnTransitionsChanged(Animatable sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.NewValue is Transitions transitions)
            {
                RememberTransition(sender, transitions);
                if (_paused) sender.Transitions = null;
                return;
            }

            if (!_paused && TransitionStates.TryGetValue(sender, out var state))
                state.Value = null;
        }

        private static void OnPageTransitionChanged(Carousel sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.NewValue is IPageTransition transition)
            {
                RememberPageTransition(sender, transition);
                if (_paused) sender.PageTransition = null;
                return;
            }

            if (!_paused && PageStates.TryGetValue(sender, out var state))
                state.Value = null;
        }

        private static void ApplyToVisual(Visual visual)
        {
            if (visual is Animatable animatable && animatable.Transitions is { } transitions)
            {
                RememberTransition(animatable, transitions);
                animatable.Transitions = null;
            }

            if (visual is Carousel carousel && carousel.PageTransition is { } pageTransition)
            {
                RememberPageTransition(carousel, pageTransition);
                carousel.PageTransition = null;
            }

            foreach (var child in visual.GetVisualChildren())
                ApplyToVisual(child);
        }

        private static void RememberTransition(Animatable target, Transitions transitions)
        {
            if (TransitionStates.TryGetValue(target, out var state))
            {
                state.Value = transitions;
                return;
            }

            TransitionStates.Add(target, new TransitionState { Value = transitions });
            TransitionTargets.Add(new WeakReference<Animatable>(target));
        }

        private static void RememberPageTransition(Carousel target, IPageTransition transition)
        {
            if (PageStates.TryGetValue(target, out var state))
            {
                state.Value = transition;
                return;
            }

            PageStates.Add(target, new PageState { Value = transition });
            PageTargets.Add(new WeakReference<Carousel>(target));
        }

        private static void ClearTrackedTransitions()
        {
            foreach (var reference in TransitionTargets)
            {
                if (!reference.TryGetTarget(out var target)) continue;
                if (target.Transitions is not { } transitions) continue;
                RememberTransition(target, transitions);
                target.Transitions = null;
            }
        }

        private static void ClearTrackedPageTransitions()
        {
            foreach (var reference in PageTargets)
            {
                if (!reference.TryGetTarget(out var target)) continue;
                if (target.PageTransition is not { } transition) continue;
                RememberPageTransition(target, transition);
                target.PageTransition = null;
            }
        }

        private static void RestoreTransitions()
        {
            foreach (var reference in TransitionTargets)
            {
                if (!reference.TryGetTarget(out var target)) continue;
                if (!TransitionStates.TryGetValue(target, out var state)) continue;
                target.Transitions = state.Value;
            }
        }

        private static void RestorePageTransitions()
        {
            foreach (var reference in PageTargets)
            {
                if (!reference.TryGetTarget(out var target)) continue;
                if (!PageStates.TryGetValue(target, out var state)) continue;
                target.PageTransition = state.Value;
            }
        }

    }
}
