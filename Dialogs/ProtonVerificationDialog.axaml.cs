using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CrimsonX.Helpers;
using CrimsonX.Services.Proton;

namespace CrimsonX.Dialogs
{
    public partial class ProtonVerificationDialog : Window
    {
        private ProtonHumanVerification _challenge;
        private bool _checking;

        public event EventHandler<Dictionary<string, string>>? VerifyRequested;
        public event EventHandler? Cancelled;

        public ProtonVerificationDialog()
            : this(new ProtonHumanVerification())
        {
        }

        public ProtonVerificationDialog(ProtonHumanVerification challenge)
        {
            _challenge = challenge ?? new ProtonHumanVerification();
            if (CrimsonX.Localization.AppStrings.IsPersian)
                FlowDirection = Avalonia.Media.FlowDirection.RightToLeft;
            InitializeComponent();
            Title = "PROTON VERIFICATION";
            var bar = this.FindControl<CrimsonX.Controls.DialogTitleBar>("titleBar");
            if (bar != null) bar.Title = Title;
        }

        public void UpdateChallenge(ProtonHumanVerification challenge)
        {
            if (challenge != null) _challenge = challenge;
        }

        public void BeginChecking()
        {
            _checking = true;
            var verify = this.FindControl<Button>("btnVerify");
            if (verify != null)
            {
                verify.Content = "CHECKING...";
                verify.IsEnabled = false;
            }
            var error = this.FindControl<TextBlock>("lblError");
            if (error != null) error.IsVisible = false;
        }

        public void EndChecking()
        {
            _checking = false;
            var verify = this.FindControl<Button>("btnVerify");
            if (verify != null)
            {
                verify.Content = "VERIFY";
                verify.IsEnabled = true;
            }
        }

        public void ShowRejected(string message)
        {
            EndChecking();
            var error = this.FindControl<TextBlock>("lblError");
            if (error == null || string.IsNullOrEmpty(message)) return;
            error.Text = message;
            error.IsVisible = true;
        }

        private void Open_Click(object? sender, RoutedEventArgs e)
        {
            try
            {
                if (_challenge.Url.Length > 0)
                    Process.Start(new ProcessStartInfo(_challenge.Url) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void Verify_Click(object? sender, RoutedEventArgs e)
        {
            if (_checking) return;
            var error = this.FindControl<TextBlock>("lblError");
            var headers = _challenge.VerificationHeaders();
            if (headers == null)
            {
                if (error != null)
                {
                    error.Text = "Proton did not offer a verification type this window can complete.";
                    error.IsVisible = true;
                }
                return;
            }
            if (error != null) error.IsVisible = false;
            BeginChecking();
            VerifyRequested?.Invoke(this, headers);
        }

        private void Cancel_Click(object? sender, RoutedEventArgs e)
        {
            Cancelled?.Invoke(this, EventArgs.Empty);
            DialogMotion.Close(this, (Dictionary<string, string>?)null);
        }
    }

    public static class ProtonVerificationPrompt
    {
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static ProtonVerificationDialog? _dialog;
        private static TaskCompletionSource<Dictionary<string, string>?>? _answer;

        public static void Install()
        {
            ProtonClient.VerificationHandler = HandleAsync;
            ProtonClient.VerificationOutcomeHandler = OnOutcome;
        }

        private static async Task<Dictionary<string, string>?> HandleAsync(ProtonHumanVerification challenge, CancellationToken ct)
        {
            await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var completion = new TaskCompletionSource<Dictionary<string, string>?>();
                Dispatcher.UIThread.Post(() => Present(challenge, completion));
                return await completion.Task.ConfigureAwait(false);
            }
            finally
            {
                Gate.Release();
            }
        }

        private static void Present(ProtonHumanVerification challenge, TaskCompletionSource<Dictionary<string, string>?> completion)
        {
            try
            {
                if (_dialog == null)
                {
                    var owner = MainWindow.Instance;
                    if (owner == null)
                    {
                        completion.TrySetResult(null);
                        return;
                    }
                    var dialog = new ProtonVerificationDialog(challenge);
                    dialog.VerifyRequested += (_, headers) =>
                    {
                        var answer = _answer;
                        _answer = null;
                        answer?.TrySetResult(headers);
                    };
                    dialog.Cancelled += (_, _) =>
                    {
                        var answer = _answer;
                        _answer = null;
                        answer?.TrySetResult(null);
                    };
                    dialog.Closed += (_, _) =>
                    {
                        if (ReferenceEquals(_dialog, dialog)) _dialog = null;
                        var answer = _answer;
                        _answer = null;
                        answer?.TrySetResult(null);
                    };
                    _dialog = dialog;
                    _answer = completion;
                    _ = dialog.ShowDialog(owner);
                    return;
                }
                _dialog.UpdateChallenge(challenge);
                _answer = completion;
                _dialog.EndChecking();
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        }

        private static void OnOutcome(ProtonVerificationResult result)
        {
            var window = MainWindow.Instance;
            if (result == ProtonVerificationResult.Accepted)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    window?.ShowToast(CrimsonX.Localization.AppStrings.ToastProtonVerificationAccepted, CrimsonX.ToastKind.Success);
                    if (_dialog != null) DialogMotion.Close(_dialog, null);
                });
                return;
            }
            if (result == ProtonVerificationResult.Rejected)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    string message = CrimsonX.Localization.AppStrings.ToastProtonVerificationRejected;
                    window?.ShowToast(message, CrimsonX.ToastKind.Error);
                    _dialog?.ShowRejected(message);
                });
                return;
            }
            Dispatcher.UIThread.Post(() =>
            {
                window?.ShowToast(CrimsonX.Localization.AppStrings.ToastProtonVerificationFailed, CrimsonX.ToastKind.Error);
                if (_dialog != null) DialogMotion.Close(_dialog, null);
            });
        }
    }
}
