/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace CrimsonX.Pages;

public partial class AboutPage : UserControl
{
    internal static AboutPage? Instance { get; private set; }
    internal static void ClearInstance() => Instance = null;

    private static readonly IBrush ChangelogTitleBrush = new SolidColorBrush(Color.Parse("#E2E8F0"));
    private static readonly IBrush ChangelogMetaBrush = new SolidColorBrush(Color.Parse("#8B949E"));
    private static readonly IBrush ChangelogTextBrush = new SolidColorBrush(Color.Parse("#A0AEC0"));
    private static readonly IBrush ChangelogLinkBrush = new SolidColorBrush(Color.Parse("#63B3ED"));
    private static readonly IBrush ChangelogSeparatorBrush = new SolidColorBrush(Color.Parse("#2D3748"));

    private bool _changelogExpanded;
    private bool _changelogLoading;
    private bool _changelogFailed;
    private IReadOnlyList<Services.ChangelogEntry>? _changelogEntries;
    private TextBlock? _changelogMessage;
    private Button? _changelogRetry;
    private global::Avalonia.Threading.DispatcherTimer? _scrollIdleTimer;

    public AboutPage()
    {
        InitializeComponent();
        Instance = this;
        if (this.FindControl<ScrollViewer>("Scroller") is { } scroller)
            scroller.ScrollChanged += OnScrollerScrollChanged;
        this.DetachedFromVisualTree += (s, e) => _scrollIdleTimer?.Stop();
        var lblVersion = this.FindControl<TextBlock>("lblVersion");
        if (lblVersion != null)
        {
            lblVersion.Text = Services.UpdateService.AppVersion;
        }
    }

    private void OnScrollerScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y != 0) ShowScrollerBar();
    }

    private void ShowScrollerBar()
    {
        var scroller = this.FindControl<ScrollViewer>("Scroller");
        if (scroller == null) return;
        scroller.Classes.Set("scrolling", true);
        _scrollIdleTimer ??= new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _scrollIdleTimer.Tick -= ScrollIdleTick;
        _scrollIdleTimer.Tick += ScrollIdleTick;
        _scrollIdleTimer.Stop();
        _scrollIdleTimer.Start();
    }

    private void ScrollIdleTick(object? sender, EventArgs e)
    {
        _scrollIdleTimer?.Stop();
        this.FindControl<ScrollViewer>("Scroller")?.Classes.Set("scrolling", false);
    }

    // ── External Links ──

    private void BtnGithub_Click(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://github.com/RichTiTAN") { UseShellExecute = true })?.Dispose();
    }

    private void BtnTelegram_Click(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://t.me/itsTitanVPN") { UseShellExecute = true })?.Dispose();
    }

    private void BtnOtherApps_Click(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://github.com/RichTiTAN/CrimsonOnion") { UseShellExecute = true })?.Dispose();
    }

    private void BtnDonateCard_Click(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://buy.moonpay.com/?currencyCode=usdt_bsc&walletAddress=0xFc1d71C22DC2604f6C13Ca540ed842535cbE6d75") { UseShellExecute = true })?.Dispose();
    }

    private void BtnWalletToggle_Click(object? sender, RoutedEventArgs e)
    {
        var pan = this.FindControl<Border>("panWalletAddresses");
        var ico = this.FindControl<PathIcon>("icoWalletExpander");
        var panToggle = this.FindControl<Border>("panWalletToggle");
        var btnToggle = this.FindControl<Button>("btnWalletToggle");
        bool expanded = pan != null && pan.MaxHeight == 0;
        if (pan != null) { pan.MaxHeight = expanded ? 260 : 0; pan.Opacity = expanded ? 1 : 0; }
        if (ico != null) ico.RenderTransform = new global::Avalonia.Media.RotateTransform(expanded ? 180 : 0);
        if (panToggle != null) panToggle.CornerRadius = expanded ? new global::Avalonia.CornerRadius(8, 8, 0, 0) : new global::Avalonia.CornerRadius(8);
        if (btnToggle != null) btnToggle.CornerRadius = expanded ? new global::Avalonia.CornerRadius(8, 8, 0, 0) : new global::Avalonia.CornerRadius(8);
    }

    // ── Change Logs ──

    private void BtnChangelogToggle_Click(object? sender, RoutedEventArgs e)
    {
        var pan = this.FindControl<Border>("panChangelog");
        var ico = this.FindControl<PathIcon>("icoChangelogExpander");
        var panToggle = this.FindControl<Border>("panChangelogToggle");
        var btnToggle = this.FindControl<Button>("btnChangelogToggle");
        _changelogExpanded = !_changelogExpanded;
        if (pan != null) { pan.MaxHeight = _changelogExpanded ? 420 : 0; pan.Opacity = _changelogExpanded ? 1 : 0; }
        if (ico != null) ico.RenderTransform = new RotateTransform(_changelogExpanded ? 180 : 0);
        if (panToggle != null) panToggle.CornerRadius = _changelogExpanded ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        if (btnToggle != null) btnToggle.CornerRadius = _changelogExpanded ? new CornerRadius(8, 8, 0, 0) : new CornerRadius(8);
        if (_changelogExpanded && _changelogEntries == null && !_changelogLoading) LoadChangelog();
    }

    private void BtnChangelogGithub_Click(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(Services.UpdateService.ReleasePageUrl) { UseShellExecute = true })?.Dispose();
    }

    private void LoadChangelog()
        => Services.BackgroundTask.RunOnceOnUi("about.changelog", LoadChangelogAsync);

    private async Task LoadChangelogAsync()
    {
        _changelogLoading = true;
        _changelogFailed = false;
        _changelogEntries = null;
        ApplyChangelog();
        try
        {
            var window = MainWindow.Instance;
            _changelogEntries = await Services.UpdateService.GetChangelogAsync(
                default, window?.State.IsEngineRunning == true, window?.Config?.LastXrayMode);
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            _changelogFailed = true;
        }
        finally
        {
            _changelogLoading = false;
            ApplyChangelog();
        }
    }

    private void ApplyChangelog()
    {
        var panel = this.FindControl<StackPanel>("pnlChangelogEntries");
        if (panel == null) return;
        panel.Children.Clear();
        _changelogMessage = null;
        _changelogRetry = null;
        if (_changelogEntries == null)
        {
            RenderChangelogMessage(
                _changelogLoading ? Localization.AppStrings.ChangeLogsLoading : Localization.AppStrings.ChangeLogsFailed,
                !_changelogLoading);
            return;
        }
        if (_changelogEntries.Count == 0)
        {
            RenderChangelogMessage(Localization.AppStrings.ChangeLogsEmpty, true);
            return;
        }
        for (int i = 0; i < _changelogEntries.Count; i++)
        {
            if (i > 0)
                panel.Children.Add(new Border { Height = 1, Background = ChangelogSeparatorBrush });
            var entry = _changelogEntries[i];
            var block = new StackPanel { Spacing = 3 };
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var title = new TextBlock
            {
                Text = entry.Title,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = ChangelogTitleBrush,
                TextWrapping = TextWrapping.Wrap
            };
            var meta = new TextBlock
            {
                Text = FormatChangelogMeta(entry),
                FontSize = 9,
                FontWeight = FontWeight.SemiBold,
                Foreground = ChangelogMetaBrush,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(meta, 1);
            header.Children.Add(title);
            header.Children.Add(meta);
            block.Children.Add(header);
            if (entry.Body.Length > 0)
            {
                block.Children.Add(new TextBlock
                {
                    Text = FormatChangelogBody(entry.Body),
                    FontSize = 10,
                    Foreground = ChangelogTextBrush,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            panel.Children.Add(block);
        }
    }

    private void RenderChangelogMessage(string text, bool retry)
    {
        var panel = this.FindControl<StackPanel>("pnlChangelogEntries");
        if (panel == null) return;
        panel.Children.Clear();
        var box = new StackPanel { Spacing = 8 };
        _changelogMessage = new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = ChangelogTextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        box.Children.Add(_changelogMessage);
        _changelogRetry = null;
        if (retry)
        {
            var button = new Button
            {
                Content = Localization.AppStrings.ChangeLogsRetry,
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = ChangelogLinkBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            button.Click += (_, _) => LoadChangelog();
            _changelogRetry = button;
            box.Children.Add(button);
        }
        panel.Children.Add(box);
    }

    private static string FormatChangelogMeta(Services.ChangelogEntry entry)
    {
        if (entry.PublishedAt.Length == 0) return entry.Tag;
        if (entry.Tag.Length == 0 || string.Equals(entry.Tag, entry.Title, StringComparison.OrdinalIgnoreCase))
            return entry.PublishedAt;
        return entry.Tag + " · " + entry.PublishedAt;
    }

    private static string FormatChangelogBody(string body)
    {
        string[] lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var builder = new StringBuilder(body.Length);
        bool lastBlank = true;
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
            {
                if (!lastBlank) { builder.Append('\n'); lastBlank = true; }
                continue;
            }
            if (line[0] == '#')
            {
                int hashes = 0;
                while (hashes < line.Length && line[hashes] == '#') hashes++;
                if (hashes < line.Length) line = line.Substring(hashes).Trim();
            }
            else if (line.Length > 1 && (line[0] == '-' || line[0] == '*') && line[1] == ' ')
            {
                line = "• " + line.Substring(2).TrimStart();
            }
            builder.Append(CleanChangelogLine(line));
            builder.Append('\n');
            lastBlank = false;
        }
        return builder.ToString().Trim();
    }

    private static string CleanChangelogLine(string line)
    {
        line = line.Replace("**", "").Replace("__", "").Replace("`", "");
        if (line.IndexOf('[') < 0 || line.IndexOf("](", StringComparison.Ordinal) < 0) return line;
        var builder = new StringBuilder(line.Length);
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '[')
            {
                int close = line.IndexOf(']', i + 1);
                if (close > i && close + 1 < line.Length && line[close + 1] == '(')
                {
                    int end = line.IndexOf(')', close + 2);
                    if (end > close + 1)
                    {
                        builder.Append(line, i + 1, close - i - 1);
                        builder.Append(" (").Append(line, close + 2, end - close - 2).Append(')');
                        i = end;
                        continue;
                    }
                }
            }
            builder.Append(line[i]);
        }
        return builder.ToString();
    }

    // ── Language & Localization ──

    public void ApplyLanguage()
    {
        var F = new System.Func<string, Avalonia.Controls.TextBlock>(name => this.FindControl<Avalonia.Controls.TextBlock>(name));
        CrimsonX.Localization.AppStrings.Apply(F("lblOtherApps"), CrimsonX.Localization.AppStrings.OtherApps);
        CrimsonX.Localization.AppStrings.Apply(F("lblChangelog"), CrimsonX.Localization.AppStrings.ChangeLogsTitle);
        var btnChangelogGithub = this.FindControl<Button>("btnChangelogGithub");
        if (btnChangelogGithub != null) btnChangelogGithub.Content = CrimsonX.Localization.AppStrings.ChangeLogsOpen;
    }

    // ── Copy Wallet Address ──

    private async void BtnCopyAddress_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
        if (sender is Button btn && btn.Content is string address)
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(address);
                MainWindow.Instance.ShowToast(Localization.AppStrings.ToastCopiedToClipboard, kind: ToastKind.Success);
            }
        }
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
        }
    }

    // ── EULA ──

    private void BtnViewEula_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new CrimsonX.Dialogs.EulaDialog(acceptance: false);
        _ = dialog.ShowDialog(MainWindow.Instance);
    }

    // ── Update Check & Status ──

    private void BtnCheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        MainWindow.Instance.BtnCheckUpdate_Click(sender, e);
    }
    
    internal void SetUpdateStatus(string status)
    {
        var btnCheckUpdate = this.FindControl<Button>("btnCheckUpdate");
        if (btnCheckUpdate != null) btnCheckUpdate.Content = status;
    }

    // ── The pinned readout bar ──

    private Avalonia.Thickness? _aboutCardMargin;

    internal void SetReadoutInset(double barHeight)
    {
        var card = this.FindControl<Border>("aboutContentCard");
        if (card != null)
        {
            _aboutCardMargin ??= card.Margin;
            var margin = _aboutCardMargin.Value;
            card.Margin = barHeight > 0
                ? new Avalonia.Thickness(margin.Left, margin.Top + barHeight, margin.Right, margin.Bottom)
                : margin;
        }
        var scroller = this.FindControl<ScrollViewer>("Scroller");
        if (scroller != null) CrimsonX.Behaviors.ScrollScrimBehavior.SetTopInset(scroller, barHeight > 0 ? barHeight : 0);
    }

    // ── Localized Text Refresh ──

    internal void UpdateLocalization()
    {
        var Apply = new System.Action<TextBlock?, string>((tb, s) => { if (tb != null) tb.Text = s; });
        Apply(this.FindControl<TextBlock>("lblAboutVersion"), Localization.AppStrings.AboutVersion);
        Apply(this.FindControl<TextBlock>("lblAboutCreator"), Localization.AppStrings.AboutCreator);
        Apply(this.FindControl<TextBlock>("lblAboutLicense"), Localization.AppStrings.AboutLicense);
        Apply(this.FindControl<TextBlock>("lblDonations"), Localization.AppStrings.DonationsTitle);
        Apply(this.FindControl<TextBlock>("lblDonationsDesc"), Localization.AppStrings.DonationsDesc);
        Apply(this.FindControl<TextBlock>("lblDonateCard"), Localization.AppStrings.DonateCardTitle);
        Apply(this.FindControl<TextBlock>("lblWalletAddresses"), Localization.AppStrings.WalletAddressesTitle);
        Apply(this.FindControl<TextBlock>("lblChangelog"), Localization.AppStrings.ChangeLogsTitle);
        var btnChangelogGithub = this.FindControl<Button>("btnChangelogGithub");
        if (btnChangelogGithub != null) btnChangelogGithub.Content = Localization.AppStrings.ChangeLogsOpen;
        if (_changelogMessage != null)
            _changelogMessage.Text = _changelogLoading ? Localization.AppStrings.ChangeLogsLoading
                : _changelogFailed ? Localization.AppStrings.ChangeLogsFailed
                : _changelogEntries != null && _changelogEntries.Count == 0 ? Localization.AppStrings.ChangeLogsEmpty : "";
        if (_changelogRetry != null) _changelogRetry.Content = Localization.AppStrings.ChangeLogsRetry;
        var btnViewEula = this.FindControl<Button>("btnViewEula");
        if (btnViewEula != null) Localization.AppStrings.ApplyBtn(btnViewEula, Localization.AppStrings.EulaView);
        var btnCheckUpdate = this.FindControl<Button>("btnCheckUpdate");
        if (btnCheckUpdate != null) btnCheckUpdate.Content = Localization.AppStrings.CheckForUpdates;
    }
}
