/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CrimsonX.Helpers;
using CrimsonX.Services;
using AS = CrimsonX.Localization.AppStrings;

namespace CrimsonX.Dialogs
{
    public sealed class SubscriptionPoolWarningChoice
    {
        public bool Enabled { get; set; }
        public bool DontShowAgain { get; set; }
    }

    public partial class SubscriptionPoolWarningDialog : Window
    {
        private readonly SubscriptionKind _kind;

        public SubscriptionPoolWarningDialog() : this(SubscriptionKind.Online)
        {
        }

        public SubscriptionPoolWarningDialog(SubscriptionKind kind)
        {
            _kind = kind;
            InitializeComponent();
            ApplyLanguage();
        }

        public static Task<SubscriptionPoolWarningChoice?> ShowAsync(Window? owner, SubscriptionKind kind = SubscriptionKind.Online)
        {
            if (owner == null) return Task.FromResult<SubscriptionPoolWarningChoice?>(null);
            return Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var dialog = new SubscriptionPoolWarningDialog(kind);
                return await dialog.ShowDialog<SubscriptionPoolWarningChoice?>(owner);
            });
        }

        private void ApplyLanguage()
        {
            FlowDirection = AS.IsPersian
                ? Avalonia.Media.FlowDirection.RightToLeft
                : Avalonia.Media.FlowDirection.LeftToRight;
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            Title = AS.SubscriptionPoolWarningTitle;
            titleBar.Title = Title;
            AS.Apply(F("lblPoolWarningBody"), _kind == SubscriptionKind.Local
                ? AS.SubscriptionPoolWarningBodyLocal
                : AS.SubscriptionPoolWarningBody);
            var dontShow = this.FindControl<CheckBox>("chkPoolWarningDontShow");
            if (dontShow != null) dontShow.Content = AS.SubscriptionPoolWarningDontShow;
            AS.ApplyBtn(this.FindControl<Button>("btnPoolWarningEnable"), AS.SubscriptionPoolWarningEnable);
            AS.ApplyBtn(this.FindControl<Button>("btnPoolWarningCancel"), AS.Cancel);
        }

        private void Enable_Click(object? sender, RoutedEventArgs e)
            => DialogMotion.Close(this, new SubscriptionPoolWarningChoice
            {
                Enabled = true,
                DontShowAgain = this.FindControl<CheckBox>("chkPoolWarningDontShow")?.IsChecked == true
            });

        private void Cancel_Click(object? sender, RoutedEventArgs e)
            => DialogMotion.Close(this, (SubscriptionPoolWarningChoice?)null);

        private void Dialog_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) DialogMotion.Close(this, (SubscriptionPoolWarningChoice?)null);
        }
    }
}
