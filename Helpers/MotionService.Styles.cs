/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System.Collections.Generic;
using Avalonia.Animation;
using Avalonia.Styling;

namespace CrimsonX.Helpers
{
    public static partial class MotionService
    {
        private sealed class StyleState
        {
            public StyleState(StyleBase style, List<IAnimation> animations)
            {
                Style = style;
                Animations = animations;
            }

            public StyleBase Style { get; }
            public List<IAnimation> Animations { get; }
        }

        private static readonly List<StyleState> StyleStates = new();

        private static void RegisterStylesCore(IEnumerable<IStyle> styles)
        {
            foreach (var style in styles) RegisterStyle(style);
        }

        private static void RegisterStyle(IStyle style)
        {
            if (style is not StyleBase styleBase) return;

            if (styleBase.Animations.Count > 0)
            {
                var state = StyleStates.Find(item => ReferenceEquals(item.Style, styleBase));
                if (state == null)
                {
                    var animations = new List<IAnimation>();
                    foreach (var animation in styleBase.Animations) animations.Add(animation);
                    state = new StyleState(styleBase, animations);
                    StyleStates.Add(state);
                }

                if (_paused) styleBase.Animations.Clear();
            }

            foreach (var child in styleBase.Children)
                RegisterStyle(child);
        }

        private static void DisableStyleAnimations()
        {
            foreach (var state in StyleStates)
            {
                if (state.Style.Animations.Count > 0)
                    state.Style.Animations.Clear();
            }
        }

        private static void RestoreStyleAnimations()
        {
            foreach (var state in StyleStates)
            {
                foreach (var animation in state.Animations)
                {
                    if (!state.Style.Animations.Contains(animation))
                        state.Style.Animations.Add(animation);
                }
            }
        }
    }
}
