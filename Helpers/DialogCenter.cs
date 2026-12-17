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

        private const double OwnerHeightMargin = 10;

        internal static double MaxDialogHeight(double ownerHeight)
            => Math.Max(0, ownerHeight - OwnerHeightMargin);

        public static void Attach(Window dialog)
        {
            if (Tracked.TryGetValue(dialog, out _)) return;
            var state = new State();
            Tracked.Add(dialog, state);
            ClampHeight(dialog);
            dialog.Opened += (_, _) =>
            {
                ClampHeight(dialog);
                state.LastSize = DialogSize(dialog);
                state.HasSize = true;
                CenterOnOwner(dialog);
            };
            if (!dialog.CanResize)
                dialog.SizeChanged += (_, _) => KeepCenter(dialog, state);
        }

        private static void ClampHeight(Window dialog)
        {
            if (dialog.Owner is not Window owner) return;
            double ownerHeight = owner.Bounds.Height > 0 ? owner.Bounds.Height : owner.Height;
            if (double.IsNaN(ownerHeight) || ownerHeight <= 0) return;
            double max = MaxDialogHeight(ownerHeight);
            if (dialog.MaxHeight <= 0 || dialog.MaxHeight > max) dialog.MaxHeight = max;
            if (!double.IsNaN(dialog.Height) && dialog.Height > max) dialog.Height = max;
            if (!double.IsNaN(dialog.MinHeight) && dialog.MinHeight > max) dialog.MinHeight = max;
        }

        private static Size DialogSize(Window dialog)
            => new Size(
                !double.IsNaN(dialog.Width) && dialog.Width > 0 ? dialog.Width : dialog.Bounds.Width,
                !double.IsNaN(dialog.Height) && dialog.Height > 0 ? dialog.Height : dialog.Bounds.Height);

        private static void CenterOnOwner(Window dialog)
        {
            if (!dialog.IsVisible) return;
            if (dialog.Owner is not Window owner) return;
            Size size = DialogSize(dialog);
            double scale = dialog.RenderScaling;
            if (owner.WindowState == WindowState.Minimized || !owner.IsVisible)
            {
                var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
                if (screen != null)
                {
                    dialog.Position = CenterInRect(screen.WorkingArea, size, scale);
                    return;
                }
            }
            PixelPoint center = owner.PointToScreen(new Point(owner.Bounds.Width / 2, owner.Bounds.Height / 2));
            dialog.Position = new PixelPoint(
                center.X - (int)Math.Round(size.Width * scale / 2),
                center.Y - (int)Math.Round(size.Height * scale / 2));
        }

        internal static PixelPoint CenterInRect(PixelRect rect, Size size, double scale)
        {
            int width = (int)Math.Round(size.Width * scale);
            int height = (int)Math.Round(size.Height * scale);
            int x = rect.X + (rect.Width - width) / 2;
            int y = rect.Y + (rect.Height - height) / 2;
            if (width >= rect.Width) x = rect.X;
            if (height >= rect.Height) y = rect.Y;
            return new PixelPoint(x, y);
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
