/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia.Controls;
using Avalonia.Input;

namespace CrimsonX.Controls
{
    public partial class DialogResizeGrip : UserControl
    {
        public DialogResizeGrip()
        {
            InitializeComponent();
        }

        private void Grip_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (TopLevel.GetTopLevel(this) is Window window)
                window.BeginResizeDrag(WindowEdge.SouthEast, e);
        }
    }
}
