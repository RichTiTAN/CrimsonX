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
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CrimsonX.Helpers;

namespace CrimsonX.Controls
{
    public partial class DialogTitleBar : UserControl
    {
        public static readonly StyledProperty<string> TitleProperty =
            AvaloniaProperty.Register<DialogTitleBar, string>(nameof(Title), string.Empty);

        public string Title
        {
            get => GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }

        public DialogTitleBar()
        {
            InitializeComponent();
            AttachedToVisualTree += (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is Window window)
                {
                    DialogCenter.Attach(window);
                    DialogMotion.Attach(window);
                }
            };
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property != TitleProperty || lblTitle == null) return;
            string text = change.GetNewValue<string>() ?? string.Empty;
            lblTitle.Text = text.ToUpperInvariant();
        }

        private void Bar_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (IsInsideButton(e.Source as Visual)) return;
            if (TopLevel.GetTopLevel(this) is Window window)
                window.BeginMoveDrag(e);
        }

        private static bool IsInsideButton(Visual? visual)
        {
            while (visual != null)
            {
                if (visual is Button) return true;
                visual = visual.GetVisualParent();
            }
            return false;
        }

        private void Close_Click(object? sender, RoutedEventArgs e)
        {
            if (TopLevel.GetTopLevel(this) is Window window)
                DialogMotion.Close(window, null);
        }
    }
}
