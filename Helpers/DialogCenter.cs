/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;

namespace CrimsonX.Helpers
{
    public static class DialogCenter
    {
        private sealed class State
        {
            public Size LastSize;
            public bool HasSize;
        }

        private static readonly ConditionalWeakTable<Window, State> Tracked =
            new ConditionalWeakTable<Window, State>();

        public static void Attach(Window dialog)
        {
            if (dialog.CanResize) return;
            if (Tracked.TryGetValue(dialog, out _)) return;
            var state = new State();
            Tracked.Add(dialog, state);
            dialog.Opened += (_, _) =>
            {
                state.LastSize = dialog.Bounds.Size;
                state.HasSize = true;
                CenterOnOwner(dialog);
            };
            dialog.SizeChanged += (_, _) => KeepCenter(dialog, state);
        }

        private static void CenterOnOwner(Window dialog)
        {
            if (!dialog.IsVisible) return;
            if (dialog.Owner is not Window owner) return;
            PixelPoint center = owner.PointToScreen(new Point(owner.Bounds.Width / 2, owner.Bounds.Height / 2));
            double scale = dialog.RenderScaling;
            dialog.Position = new PixelPoint(
                center.X - (int)Math.Round(dialog.Bounds.Width * scale / 2),
                center.Y - (int)Math.Round(dialog.Bounds.Height * scale / 2));
        }

        private static void KeepCenter(Window dialog, State state)
        {
            if (!dialog.IsVisible || dialog.WindowState != WindowState.Normal) return;
            Size size = dialog.Bounds.Size;
            if (!state.HasSize)
            {
                state.LastSize = size;
                state.HasSize = true;
                return;
            }
            if (size == state.LastSize) return;
            double scale = dialog.RenderScaling;
            double centerX = dialog.Position.X + state.LastSize.Width * scale / 2;
            double centerY = dialog.Position.Y + state.LastSize.Height * scale / 2;
            state.LastSize = size;
            dialog.Position = new PixelPoint(
                (int)Math.Round(centerX - size.Width * scale / 2),
                (int)Math.Round(centerY - size.Height * scale / 2));
        }
    }
}
