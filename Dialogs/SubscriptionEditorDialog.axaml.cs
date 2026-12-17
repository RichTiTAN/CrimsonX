/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Collections.Generic;
using System.Threading;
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
    public sealed class SubscriptionEditorResult
    {
        public SubscriptionKind Kind { get; set; }
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        public List<string> Configs { get; set; } = new();
    }

    public partial class SubscriptionEditorDialog : Window
    {
        private readonly AppSubscriptionEntry? _existing;
        private readonly List<string> _existingConfigs;
        private bool _busy;

        public SubscriptionEditorDialog() : this(null, null)
        {
        }

        public SubscriptionEditorDialog(AppSubscriptionEntry? existing, IReadOnlyList<string>? existingConfigs = null)
        {
            _existing = existing;
            _existingConfigs = existingConfigs == null ? new List<string>() : new List<string>(existingConfigs);
            InitializeComponent();
            ApplyLanguage();
            Populate();
        }

        public static Task<SubscriptionEditorResult?> ShowAsync(AppSubscriptionEntry? existing, IReadOnlyList<string>? existingConfigs = null)
        {
            var owner = MainWindow.Instance;
            if (owner == null) return Task.FromResult<SubscriptionEditorResult?>(null);
            return Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var dialog = new SubscriptionEditorDialog(existing, existingConfigs);
                return await dialog.ShowDialog<SubscriptionEditorResult?>(owner);
            });
        }

        private void ApplyLanguage()
        {
            FlowDirection = AS.IsPersian
                ? Avalonia.Media.FlowDirection.RightToLeft
                : Avalonia.Media.FlowDirection.LeftToRight;
            TextBlock? F(string name) => this.FindControl<TextBlock>(name);
            Title = EditorTitle();
            titleBar.Title = Title;
            AS.Apply(F("lblEditorName"), AS.SubscriptionEditorNameLabel);
            AS.Apply(F("lblEditorLink"), AS.SubscriptionEditorLinkLabel);
            AS.Apply(F("lblEditorLinkHint"), AS.SubscriptionEditorLinkHint);
            var name = this.FindControl<TextBox>("txtEditorName");
            if (name != null) name.PlaceholderText = AS.SubscriptionEditorNamePlaceholder;
            var link = this.FindControl<TextBox>("txtEditorLink");
            if (link != null) link.PlaceholderText = AS.SubscriptionEditorLinkPlaceholder;
            AS.ApplyBtn(this.FindControl<Button>("btnEditorSave"),
                _existing == null ? AS.SubscriptionEditorAdd : AS.Save);
            AS.ApplyBtn(this.FindControl<Button>("btnEditorCancel"), AS.Cancel);
            var error = this.FindControl<TextBlock>("lblEditorError");
            if (error != null) error.IsVisible = false;
        }

        private string EditorTitle()
            => _existing == null ? AS.SubscriptionEditorAddTitle : AS.SubscriptionEditorEditTitle;

        private void Populate()
        {
            if (_existing == null) return;
            var name = this.FindControl<TextBox>("txtEditorName");
            if (name != null) name.Text = _existing.Name;
            var link = this.FindControl<TextBox>("txtEditorLink");
            if (link != null) link.Text = _existing.Url;
        }

        private async void Save_Click(object? sender, RoutedEventArgs e)
        {
            if (_busy) return;
            ClearError();
            string name = this.FindControl<TextBox>("txtEditorName")?.Text?.Trim() ?? "";
            if (name.Length == 0)
            {
                ShowError(AS.SubscriptionEditorErrorName);
                return;
            }
            string excludeId = _existing?.Id ?? "";
            if (AppSubscriptionStore.NameExists(name, excludeId))
            {
                ShowError(AS.SubscriptionEditorErrorDuplicateName);
                return;
            }

            string url = this.FindControl<TextBox>("txtEditorLink")?.Text?.Trim() ?? "";
            if (url.Length == 0)
            {
                DialogMotion.Close(this, new SubscriptionEditorResult
                {
                    Kind = SubscriptionKind.Local,
                    Name = name,
                    Url = "",
                    Configs = _existing == null ? new List<string>() : new List<string>(_existingConfigs)
                });
                return;
            }

            if (!AppSubscriptionStore.IsHttpUrl(url))
            {
                ShowError(AS.SubscriptionEditorErrorLink);
                return;
            }
            if (AppSubscriptionStore.UrlExists(url, excludeId))
            {
                ShowError(AS.SubscriptionEditorErrorDuplicateUrl);
                return;
            }
            bool needsFetch = _existing == null
                              || _existing.Kind != SubscriptionKind.Online
                              || !AppSubscriptionStore.SameUrl(_existing.Url, url);
            List<string> configs;
            if (!needsFetch)
            {
                configs = new List<string>(_existingConfigs);
            }
            else
            {
                SetBusy(true);
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var fetch = await SubscriptionFeed.FetchAsync(url, cts.Token);
                    if (!fetch.Ok)
                    {
                        ShowError(WithReason(AS.SubscriptionEditorErrorFetch, fetch.Error));
                        return;
                    }
                    configs = fetch.Configs;
                    SimpleLogger.Log($"[Subscriptions] Fetched online subscription '{name}': {configs.Count} config(s).");
                }
                catch (OperationCanceledException)
                {
                    SimpleLogger.Log($"[Subscriptions] Fetching online subscription '{name}' timed out.");
                    ShowError(AS.SubscriptionEditorErrorFetch);
                    return;
                }
                catch (Exception ex)
                {
                    SimpleLogger.Log(ex);
                    ShowError(AS.SubscriptionEditorErrorFetch);
                    return;
                }
                finally
                {
                    SetBusy(false);
                }
            }
            if (needsFetch && configs.Count == 0)
            {
                ShowError(AS.SubscriptionEditorErrorNoConfigs);
                return;
            }
            DialogMotion.Close(this, new SubscriptionEditorResult
            {
                Kind = SubscriptionKind.Online,
                Name = name,
                Url = url,
                Configs = configs
            });
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            var save = this.FindControl<Button>("btnEditorSave");
            if (save != null)
            {
                save.IsEnabled = !busy;
                AS.ApplyBtn(save, busy
                    ? AS.SubscriptionEditorFetching
                    : _existing == null ? AS.SubscriptionEditorAdd : AS.Save);
            }
            var cancel = this.FindControl<Button>("btnEditorCancel");
            if (cancel != null) cancel.IsEnabled = !busy;
        }

        private void ShowError(string message)
        {
            var error = this.FindControl<TextBlock>("lblEditorError");
            if (error == null) return;
            error.Text = message;
            error.IsVisible = true;
        }

        private void ClearError()
        {
            var error = this.FindControl<TextBlock>("lblEditorError");
            if (error != null) error.IsVisible = false;
        }

        private static string WithReason(string prefix, string reason)
            => string.IsNullOrWhiteSpace(reason) ? prefix : prefix + ": " + reason;

        protected override void OnClosing(Avalonia.Controls.WindowClosingEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        private void Cancel_Click(object? sender, RoutedEventArgs e)
            => DialogMotion.Close(this, (SubscriptionEditorResult?)null);

        private void Dialog_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_busy) DialogMotion.Close(this, (SubscriptionEditorResult?)null);
        }
    }
}
