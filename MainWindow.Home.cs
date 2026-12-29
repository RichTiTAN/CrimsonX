/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Input.Platform;
using CrimsonX.Services;

namespace CrimsonX;

public partial class MainWindow
{
    private global::Avalonia.Controls.TextBlock? _lblTimerCache;

    // Session Clock

    private void StartSessionClock()
    {
        var panTimerContent = this.FindControl<StackPanel>("panTimerContent");
        if (panTimerContent != null) panTimerContent.IsVisible = true;
        var lblDisconnected = this.FindControl<TextBlock>("lblDisconnected");
        if (lblDisconnected != null) lblDisconnected.IsVisible = false;
        _session.Start();
    }

    private global::Avalonia.Threading.DispatcherTimer? _logClearTimer;
    private int _isReadingLogs = 0; 

    private const int LogReadCapBytes = 64 * 1024;

    private global::Avalonia.Threading.DispatcherTimer? _uiStallTimer;
    private DateTime _uiStallLast = DateTime.UtcNow;

    private void StartUiStallWatch()
    {
        if (_uiStallTimer != null) return;
        if (!(MainWindow.Instance?.Config?.DebugMode ?? false)) return;
        _uiStallLast = DateTime.UtcNow;
        _uiStallTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _uiStallTimer.Tick += (s, e) =>
        {
            var now = DateTime.UtcNow;
            int gap = (int)(now - _uiStallLast).TotalMilliseconds;
            _uiStallLast = now;
            if (gap < 400) return;
            if (!(MainWindow.Instance?.Config?.DebugMode ?? false)) return;
            string busy = CrimsonX.Services.UiBusy.Current;
            CrimsonX.Services.SimpleLogger.Log($"[UI] the interface thread was blocked for {gap} ms while: {(busy.Length > 0 ? busy : "nothing claimed")} (gc {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}, working set {Environment.WorkingSet / (1024 * 1024)} MB)");
        };
        _uiStallTimer.Start();
    }

    internal void SyncDebugDiagnostics(bool enabled)
    {
        if (enabled)
        {
            StartUiStallWatch();
            return;
        }
        _uiStallTimer?.Stop();
        _uiStallTimer = null;
    }

    internal void InitLogClearTimer()
    {
        _logClearTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(2) };
        _logClearTimer.Tick += (s, e) =>
        {
            foreach (var lf in new[] { @"Data\Xray\access.log", @"Data\Xray\error.log" })
            {
                var fp = GetAppPath(lf);
                if (File.Exists(fp))
                    try { using var fs = new FileStream(fp, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite); } catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
            }
        };
    }

    private void chkStats_CheckedChanged(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var panStats = this.FindControl<global::Avalonia.Controls.Border>("panStats");
        var chkStats = sender as global::Avalonia.Controls.ToggleSwitch;
        if (panStats != null && chkStats != null)
        {
            if (chkStats.IsChecked ?? false)
            {
                panStats.MaxHeight       = 100;
                panStats.Opacity         = 1;
                panStats.BorderThickness = new global::Avalonia.Thickness(1);
            }
            else
            {
                panStats.MaxHeight       = 0;
                panStats.Opacity         = 0;
                panStats.BorderThickness = new global::Avalonia.Thickness(0);
            }
        }
    }

    // Network diagnostics event subscriptions 

    // Geo Ping & Network Diagnostics

    internal void InitNetDiag()
    {
        _netDiag.GeoTraceCompleted += OnGeoTraceCompleted;
        _netDiag.StatsUpdated      += OnStatsUpdated;
        CrimsonX.Services.UiEventBus.Instance.ToastRequested += evt =>
            Dispatcher.UIThread.Post(() => ShowToast(evt.Message, evt.Success ? ToastKind.Success : ToastKind.Error));
        CrimsonX.Services.UiEventBus.Instance.ConnectionProgress += percent =>
        {
            _statusTargetPercent = percent;
            UpdateStatusText();
        };
        StartUiStallWatch();
        _session.ElapsedTimeUpdated += elapsed =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_lblTimerCache == null)
                    _lblTimerCache = this.FindControl<global::Avalonia.Controls.TextBlock>("lblTimer");
                if (_lblTimerCache != null) _lblTimerCache.Text = elapsed;
            });
    }

    private void StartGeoPing(bool warmUp = false)
    {
        if (!_state.IsConnected) return;
        _state.IsGeoTracing = true;
        var lblCountry = this.FindControl<TextBlock>("lblCountryName");
        var lblPing    = this.FindControl<TextBlock>("lblPing");
        if (lblCountry != null) lblCountry.Text = CrimsonX.Localization.AppStrings.GeoTracing;
        if (lblPing    != null) lblPing.Text    = "0 ms";
        var lblPublicIp = this.FindControl<TextBlock>("lblPublicIp");
        if (lblPublicIp != null) lblPublicIp.Text = CrimsonX.Localization.AppStrings.GeoTracing;
        _exitIpFull = "";
        SetPublicIpTip("");
        _netDiag.StartGeoTrace(warmUp);
        StartGeoWatchdog();
    }

    private global::Avalonia.Threading.DispatcherTimer? _geoWatchdog;

    private void StartGeoWatchdog()
    {
        StopGeoWatchdog();
        var timer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) =>
        {
            StopGeoWatchdog();
            if (!_state.IsGeoTracing) return;
            _state.IsGeoTracing = false;
            string timeout = CrimsonX.Localization.AppStrings.GeoTimeout;
            var lblCountry  = this.FindControl<TextBlock>("lblCountryName");
            var lblPing     = this.FindControl<TextBlock>("lblPing");
            var lblPublicIp = this.FindControl<TextBlock>("lblPublicIp");
            if (lblCountry  != null) lblCountry.Text  = timeout;
            if (lblPing     != null) lblPing.Text     = "0 ms";
            if (lblPublicIp != null) lblPublicIp.Text = timeout;
            _exitIpFull = "";
            SetPublicIpTip("");
            CrimsonX.Services.SimpleLogger.Log("[Geo] the tiles were cleared by the watchdog; no trace result arrived.");
        };
        _geoWatchdog = timer;
        timer.Start();
    }

    private void StopGeoWatchdog()
    {
        var timer = _geoWatchdog;
        _geoWatchdog = null;
        if (timer == null) return;
        try { timer.Stop(); } catch { }
    }

    private string _exitIpFull = "";

    private void SetPublicIpTip(string fullIp)
    {
        var tile = this.FindControl<global::Avalonia.Controls.Button>("btnCopyPublicIp");
        if (tile == null) return;
        if (fullIp.Length == 0) tile.ClearValue(global::Avalonia.Controls.ToolTip.TipProperty);
        else                    global::Avalonia.Controls.ToolTip.SetTip(tile, fullIp);
    }

    private void OnGeoTraceCompleted(CrimsonX.Services.GeoTraceResult result)
    {
        Dispatcher.UIThread.Post(() =>
        {
            StopGeoWatchdog();
            _state.IsGeoTracing = false;
            if (!_state.IsConnected) return;
            if (result.Error.Length > 0 && result.Failure != CrimsonX.Services.GeoFailure.Cancelled)
                ShowToast(
                    result.Failure == CrimsonX.Services.GeoFailure.Timeout
                        ? CrimsonX.Localization.AppStrings.ToastPingTimedOut
                        : CrimsonX.Localization.AppStrings.ToastPingFailed,
                    ToastKind.Error);
            var lblCountry = this.FindControl<TextBlock>("lblCountryName");
            var lblPing    = this.FindControl<TextBlock>("lblPing");
            var lblPublicIp = this.FindControl<TextBlock>("lblPublicIp");
            bool isFa    = CrimsonX.Localization.AppStrings.IsPersian;
            string country = result.Country;
            if (isFa)
            {
                country = CrimsonX.Localization.GeoTranslation.GetCountryFa(result.CountryCode, country);
            }
            string timeout = CrimsonX.Localization.AppStrings.GeoTimeout;
            string displayName = string.IsNullOrWhiteSpace(country)
                ? (string.IsNullOrWhiteSpace(result.Ip)
                    ? timeout
                    : CrimsonX.Localization.AppStrings.GeoUnknown)
                : country;
            if (lblCountry != null) lblCountry.Text = displayName;
            if (lblPing    != null) lblPing.Text    = result.PingMs > 0 ? $"{result.PingMs}ms" : "0 ms";
            string ipText = string.IsNullOrWhiteSpace(result.Ip) ? timeout : result.Ip;
            _exitIpFull = System.Net.IPAddress.TryParse(ipText, out _) ? ipText : "";
            if (lblPublicIp != null) lblPublicIp.Text = CrimsonX.Services.IpDisplay.ForTile(ipText);
            SetPublicIpTip(_exitIpFull);
        });
    }

    // Status Readout

    private static readonly string[] PercentTexts = BuildPercentTexts();

    private static string[] BuildPercentTexts()
    {
        var labels = new string[101];
        for (int i = 0; i <= 100; i++) labels[i] = i + "%";
        return labels;
    }

    private static readonly IBrush TopStatusIdle = new SolidColorBrush(Color.Parse("#A0AEC0"));
    private static readonly IBrush TopStatusConnected = new SolidColorBrush(Color.Parse("#68D391"));
    private static readonly IBrush TopStatusConnecting = new SolidColorBrush(Color.Parse("#DD6B20"));
    private static readonly IBrush TopStatusTrack = new SolidColorBrush(Color.Parse("#2AFFFFFF"));
    private readonly global::Avalonia.Media.ScaleTransform _topStatusScale = new(1, 1);
    private global::Avalonia.Controls.Button? _topStatusButton;
    private CrimsonX.Controls.ProgressRing? _topStatusRing;
    private global::Avalonia.Controls.Shapes.Rectangle? _topStatusDot;
    private global::Avalonia.Controls.TextBlock? _topStatusTipText;
    private CrimsonX.Services.StatusKind _topStatusPhase = CrimsonX.Services.StatusKind.Idle;
    private double _topStatusValue = -1;
    private bool _topStatusReady;
    private bool _topStatusPressed;
    private global::Avalonia.Threading.DispatcherTimer? _statusTimer;
    private int _statusTargetPercent = -1;
    private double _statusShownPercent = -1;
    private int _statusShownInt = -1;
    private CrimsonX.Services.StatusKind _statusPhase = CrimsonX.Services.StatusKind.Idle;

    private void UpdateStatusText()
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("status readout");
        _topStatusRing ??= this.FindControl<CrimsonX.Controls.ProgressRing>("ringTopStatus");
        if (_topStatusRing == null) return;
        var phase = CrimsonX.Services.ConnectPhaseUi.Status(_state.IsConnected, _state.IsEngineRunning, _state.IsReconnecting);
        if (phase != _statusPhase)
        {
            _statusPhase = phase;
            _statusShownInt = -1;
            if (phase == CrimsonX.Services.StatusKind.ComingUp)
            {
                _statusShownPercent = 0;
                _statusShownInt = 0;
            }
        }
        switch (phase)
        {
            case CrimsonX.Services.StatusKind.ComingUp:
                StartStatusTimer();
                break;
            default:
                StopStatusTimer();
                _statusShownInt = -1;
                break;
        }
        PaintTopStatus(phase, phase == CrimsonX.Services.StatusKind.ComingUp ? _statusShownPercent : 100);
    }

    private void StartStatusTimer()
    {
        if (CrimsonX.Helpers.MotionService.IsPaused)
        {
            double target = System.Math.Clamp(_statusTargetPercent, 0, 100);
            _statusShownPercent = target;
            SetStatusPercent(target);
            return;
        }
        if (_statusTimer == null)
        {
            _statusTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _statusTimer.Tick += (s, e) => TickStatusText();
        }
        if (!_statusTimer.IsEnabled) _statusTimer.Start();
    }

    private void StopStatusTimer()
    {
        if (_statusTimer != null && _statusTimer.IsEnabled) _statusTimer.Stop();
    }

    private void TickStatusText()
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("status tick");
        double target = System.Math.Clamp(_statusTargetPercent, 0, 100);
        if (CrimsonX.Helpers.MotionService.IsPaused)
        {
            _statusShownPercent = target;
            SetStatusPercent(target);
            StopStatusTimer();
            return;
        }
        _statusShownPercent = CrimsonX.Services.ConnectPhaseUi.Approach(_statusShownPercent, target);
        SetStatusPercent(_statusShownPercent);
        if (_statusPhase != CrimsonX.Services.StatusKind.ComingUp || System.Math.Abs(_statusShownPercent - target) < 0.5)
            StopStatusTimer();
    }

    private void SetStatusPercent(double value)
    {
        int rounded = (int)System.Math.Round(System.Math.Clamp(value, 0, 100));
        if (rounded == _statusShownInt) return;
        _statusShownInt = rounded;
        PaintTopStatus(_statusPhase, rounded);
    }

    private void PaintTopStatus(CrimsonX.Services.StatusKind phase, double percent)
    {
        double fraction = phase == CrimsonX.Services.StatusKind.ComingUp ? System.Math.Clamp(percent / 100.0, 0, 1) : 1.0;
        if (_topStatusReady && phase == _topStatusPhase && System.Math.Abs(fraction - _topStatusValue) < 0.0001) return;
        _topStatusReady = true;
        _topStatusPhase = phase;
        _topStatusValue = fraction;
        _topStatusRing ??= this.FindControl<CrimsonX.Controls.ProgressRing>("ringTopStatus");
        _topStatusDot ??= this.FindControl<global::Avalonia.Controls.Shapes.Rectangle>("dotTopStatus");
        if (_topStatusRing != null && _topStatusDot != null)
        {
            IBrush state;
            switch (phase)
            {
                case CrimsonX.Services.StatusKind.Connected:
                    state = TopStatusConnected;
                    _topStatusRing.TrackBrush = null;
                    _topStatusRing.Value = 1;
                    break;
                case CrimsonX.Services.StatusKind.ComingUp:
                    state = TopStatusConnecting;
                    _topStatusRing.TrackBrush = TopStatusTrack;
                    _topStatusRing.Value = fraction;
                    break;
                default:
                    state = TopStatusIdle;
                    _topStatusRing.TrackBrush = null;
                    _topStatusRing.Value = 1;
                    break;
            }
            _topStatusRing.RingBrush = state;
            _topStatusDot.Fill = state;
        }
        UpdateTopStatusTip();
    }

    private void UpdateTopStatusTip()
    {
        _topStatusButton ??= this.FindControl<global::Avalonia.Controls.Button>("btnTopStatus");
        if (_topStatusButton == null) return;
        string tip = _topStatusPhase switch
        {
            CrimsonX.Services.StatusKind.Connected => CrimsonX.Localization.AppStrings.StatusConnected,
            CrimsonX.Services.StatusKind.ComingUp => CrimsonX.Localization.AppStrings.StatusConnecting + " " + System.Math.Max(0, _statusShownInt) + "%",
            _ => CrimsonX.Localization.AppStrings.StatusOffline.ToUpperInvariant()
        };
        if (_topStatusTipText == null)
        {
            _topStatusTipText = CrimsonX.Localization.AppStrings.ToolTipText(tip);
            global::Avalonia.Controls.ToolTip.SetTip(_topStatusButton, _topStatusTipText);
            return;
        }
        if (string.Equals(_topStatusTipText.Text, tip, System.StringComparison.Ordinal)) return;
        _topStatusTipText.Text = tip;
        CrimsonX.Localization.AppStrings.StyleToolTipText(_topStatusTipText);
    }

    private void TopStatus_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
        => ConnectDisconnect();

    private void TopStatus_Pressed(object? sender, global::Avalonia.Input.PointerPressedEventArgs e)
        => SetTopStatusPressed(true);

    private void TopStatus_Released(object? sender, global::Avalonia.Input.PointerReleasedEventArgs e)
        => SetTopStatusPressed(false);

    private void TopStatus_CaptureLost(object? sender, global::Avalonia.Input.PointerCaptureLostEventArgs e)
        => SetTopStatusPressed(false);

    private void SetTopStatusPressed(bool pressed)
    {
        if (_topStatusPressed == pressed) return;
        _topStatusPressed = pressed;
        _topStatusButton ??= this.FindControl<global::Avalonia.Controls.Button>("btnTopStatus");
        if (_topStatusButton == null) return;
        double scale = pressed ? 0.92 : 1.0;
        _topStatusScale.ScaleX = scale;
        _topStatusScale.ScaleY = scale;
        _topStatusButton.RenderTransform = pressed ? _topStatusScale : null;
        _topStatusButton.Opacity = pressed ? 0.85 : 1.0;
    }

    // Stats Polling & Live Graph

    private void StartStatsPolling()
    {
        UpdateLanPortUI();
        _logClearTimer?.Stop();
        _logClearTimer?.Start();
        StartUiStallWatch();
        _netDiag.StartStatsPolling(() => _state.IsConnected);
    }

    private CrimsonX.Services.StatsSnapshot? _lastStatsSnapshot;

    private void OnStatsUpdated(CrimsonX.Services.StatsSnapshot snap)
    {
        _state.SessionDataBytes += snap.DiffUpBytes + snap.DiffDnBytes;
        string tot = _state.SessionDataBytes >= 1_073_741_824
            ? $"{Math.Round(_state.SessionDataBytes / 1_073_741_824.0, 2)} GB"
            : _state.SessionDataBytes >= 1_048_576
                ? $"{(long)(_state.SessionDataBytes / 1_048_576.0)} MB"
                : $"{(long)(_state.SessionDataBytes / 1024.0)} KB";
        Dispatcher.UIThread.Post(() =>
        {
            _lastStatsSnapshot = snap;
            if (lblTotalData      != null) lblTotalData.Text      = tot;
            if (lblDownloadSpeed  != null) lblDownloadSpeed.Text  = snap.SpeedDn;
            if (lblUploadSpeed    != null) lblUploadSpeed.Text    = snap.SpeedUp;
            var readoutBar = this.FindControl<global::Avalonia.Controls.StackPanel>("panReadouts");
            if (WindowState != global::Avalonia.Controls.WindowState.Minimized && readoutBar?.IsEffectivelyVisible == true)
                DrawGraph(snap.UpHistory, snap.DnHistory);
        });
    }

    private global::Avalonia.Controls.Shapes.Path? _graphDownload;
    private global::Avalonia.Controls.Shapes.Path? _graphUpload;
    private global::Avalonia.Controls.Shapes.Path? _graphDownloadFill;
    private global::Avalonia.Controls.Shapes.Path? _graphUploadFill;
    private readonly System.Collections.Generic.List<global::Avalonia.Point> _ptsUpCache = new System.Collections.Generic.List<global::Avalonia.Point>(40);
    private readonly System.Collections.Generic.List<global::Avalonia.Point> _ptsDnCache = new System.Collections.Generic.List<global::Avalonia.Point>(40);
    private global::Avalonia.Threading.DispatcherTimer? _graphAnimTimer;
    private global::Avalonia.Threading.DispatcherTimer? _sparkHideTimer;
    private bool _sparkFoldWanted;
    private bool _sparkWanted;
    private bool _readoutCompact;
    private bool _graphAnimationPaused;
    private const bool GraphSlideEnabled = true;
    private const double GraphSlideFps = 18.0;
    private const int GraphSlideMs = 1500;
    private DateTime _graphAnimStartTime;
    private double _graphAnimStep;
    private global::Avalonia.Media.TranslateTransform? _graphUpTransform;
    private global::Avalonia.Media.TranslateTransform? _graphDnTransform;

    private void DrawGraph(double[] upHistory, double[] dnHistory)
    {
        if (_readoutCompact) return;
        if (_graphDownload == null)
        {
            _graphDownload     = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphDownload");
            _graphUpload       = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphUpload");
            _graphDownloadFill = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphDownloadFill");
            _graphUploadFill   = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphUploadFill");
        }
        var graphDownload     = _graphDownload;
        var graphUpload       = _graphUpload;
        var graphDownloadFill = _graphDownloadFill;
        var graphUploadFill   = _graphUploadFill;
        if (graphUpload == null || graphDownload == null || graphUploadFill == null || graphDownloadFill == null) return;
        const double width         = 51;
        const double height        = 30;
        const double topPadding    = 3;
        const double bottomPadding = 2;
        int count = Math.Min(upHistory.Length, dnHistory.Length);
        if (count < 2) return;
        double step   = width / (NetworkDiagnosticsService.HistorySamples - 1);
        double maxUp  = upHistory.Length > 0 ? upHistory.Max() : 0;
        double maxDn  = dnHistory.Length > 0 ? dnHistory.Max() : 0;
        if (maxUp < 1024) maxUp = 1024;
        if (maxDn < 1024) maxDn = 1024;
        _ptsUpCache.Clear();
        _ptsDnCache.Clear();
        int    startIdx    = NetworkDiagnosticsService.HistorySamples - count;
        double drawHeight  = height - topPadding - bottomPadding;
        for (int i = 0; i < count; i++)
        {
            double x   = (startIdx + i) * step;
            double yUp = (height - bottomPadding) - (upHistory[i] / maxUp * drawHeight);
            double yDn = (height - bottomPadding) - (dnHistory[i] / maxDn * drawHeight);
            _ptsUpCache.Add(new global::Avalonia.Point(x, yUp));
            _ptsDnCache.Add(new global::Avalonia.Point(x, yDn));
        }
        graphUpload.Data       = GenerateSmoothSpline(_ptsUpCache, false, width, height);
        graphDownload.Data     = GenerateSmoothSpline(_ptsDnCache, false, width, height);
        graphUploadFill.Data   = GenerateSmoothSpline(_ptsUpCache, true,  width, height);
        graphDownloadFill.Data = GenerateSmoothSpline(_ptsDnCache, true,  width, height);
        _graphUpTransform = (graphUpload.Parent   as global::Avalonia.Controls.Canvas)?.RenderTransform as global::Avalonia.Media.TranslateTransform;
        _graphDnTransform = (graphDownload.Parent as global::Avalonia.Controls.Canvas)?.RenderTransform as global::Avalonia.Media.TranslateTransform;
        if (_graphUpTransform != null || _graphDnTransform != null)
        {
            if (_graphAnimTimer == null)
            {
                _graphAnimTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / GraphSlideFps) };
                _graphAnimTimer.Tick += (s, e) =>
                {
                    double elapsed = (DateTime.UtcNow - _graphAnimStartTime).TotalMilliseconds;
                    bool   finished = elapsed >= GraphSlideMs;
                    double x        = finished ? -_graphAnimStep : -_graphAnimStep * (elapsed / GraphSlideMs);
                    if (_graphUpTransform != null) _graphUpTransform.X = x;
                    if (_graphDnTransform != null) _graphDnTransform.X = x;
                    if (finished) _graphAnimTimer.Stop();
                };
            }
            _graphAnimStartTime = DateTime.UtcNow;
            _graphAnimStep      = step;
            if (!GraphSlideEnabled || _graphAnimationPaused || !IsActive || WindowState == global::Avalonia.Controls.WindowState.Minimized)
            {
                if (_graphUpTransform != null) _graphUpTransform.X = -_graphAnimStep;
                if (_graphDnTransform != null) _graphDnTransform.X = -_graphAnimStep;
                _graphAnimTimer.Stop();
                return;
            }
            if (_graphUpTransform != null) _graphUpTransform.X = 0;
            if (_graphDnTransform != null) _graphDnTransform.X = 0;
            _graphAnimTimer.Start();
        }
    }

    internal void SetGraphAnimationPaused(bool paused)
    {
        _graphAnimationPaused = paused;
        if (!paused) return;
        _graphAnimTimer?.Stop();
        double x = -_graphAnimStep;
        if (_graphUpTransform != null) _graphUpTransform.X = x;
        if (_graphDnTransform != null) _graphDnTransform.X = x;
    }

    internal void RedrawLastGraph()
    {
        var snap = _lastStatsSnapshot;
        if (snap == null) return;
        if (WindowState == global::Avalonia.Controls.WindowState.Minimized) return;
        if (!_cfg.PauseAllAnimations) SetGraphAnimationPaused(false);
        DrawGraph(snap.UpHistory, snap.DnHistory);
    }

    internal void SetSparklinesVisible(bool show)
    {
        _sparkWanted = show;
        ApplySparkFold();
    }

    private void ApplySparkFold()
    {
        var dn = this.FindControl<global::Avalonia.Controls.Button>("cellSparkDn");
        var up = this.FindControl<global::Avalonia.Controls.Button>("cellSparkUp");
        if (dn == null || up == null) return;
        bool show = _sparkWanted && !_readoutCompact;
        _sparkFoldWanted = !show;
        _sparkHideTimer?.Stop();
        if (show)
        {
            dn.IsVisible = true;
            up.IsVisible = true;
            double width = this.FindControl<global::Avalonia.Controls.Canvas>("graphDnCanvas")?.Width ?? 51;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                dn.Width = width;
                up.Width = width;
            });
            return;
        }
        dn.Width = 0;
        up.Width = 0;
        if (!dn.IsVisible && !up.IsVisible) return;
        if (CrimsonX.Helpers.MotionService.IsPaused)
        {
            OnSparkHideTick(null, EventArgs.Empty);
            return;
        }
        _sparkHideTimer ??= new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _sparkHideTimer.Tick -= OnSparkHideTick;
        _sparkHideTimer.Tick += OnSparkHideTick;
        _sparkHideTimer.Start();
    }

    private void OnSparkHideTick(object? sender, EventArgs e)
    {
        _sparkHideTimer?.Stop();
        if (!_sparkFoldWanted) return;
        var dn = this.FindControl<global::Avalonia.Controls.Button>("cellSparkDn");
        var up = this.FindControl<global::Avalonia.Controls.Button>("cellSparkUp");
        if (dn != null) dn.IsVisible = false;
        if (up != null) up.IsVisible = false;
    }

    // ── The readout bar folded down over Settings ──

    private static readonly string[] FoldTiles = { "btnTopSession", "btnTopTotal" };

    private const double SettingsReadoutTrim = 20;

    private readonly System.Collections.Generic.Dictionary<string, double> _foldTileWidth = new(StringComparer.Ordinal);
    private global::Avalonia.Threading.DispatcherTimer? _foldSettleTimer;

    internal void SetReadoutCompact(bool compact)
    {
        if (_readoutCompact == compact) return;
        _readoutCompact = compact;
        foreach (string name in FoldTiles) FoldReadoutTile(name, compact);
        ApplySparkFold();
        if (compact)
        {
            _graphAnimTimer?.Stop();
            return;
        }
        RedrawLastGraph();
    }

    private void FoldReadoutTile(string name, bool folded)
    {
        var tile = this.FindControl<global::Avalonia.Controls.Button>(name);
        if (tile == null) return;
        bool paused = CrimsonX.Helpers.MotionService.IsPaused;
        if (folded)
        {
            double width = double.IsNaN(tile.Width) ? tile.Bounds.Width : tile.Width;
            if (width <= 0) width = tile.DesiredSize.Width;
            if (width <= 0 && !_foldTileWidth.TryGetValue(name, out width)) width = 0;
            if (width > 0) _foldTileWidth[name] = width;
            if (paused)
            {
                SetFoldWidth(tile, 0);
                tile.IsVisible = false;
                return;
            }
            if (width > 0)
            {
                SetFoldWidth(tile, width);
                tile.Width = 0;
            }
            else
            {
                SetFoldWidth(tile, 0);
            }
        }
        else
        {
            if (double.IsNaN(tile.Width)) return;
            tile.IsVisible = true;
            if (paused || !_foldTileWidth.TryGetValue(name, out double width) || width <= 0)
            {
                SetFoldWidth(tile, double.NaN);
                return;
            }
            tile.Width = width;
        }
        StartFoldSettleTimer();
    }

    private static void SetFoldWidth(global::Avalonia.Controls.Button tile, double width)
    {
        var transitions = tile.Transitions;
        tile.Transitions = null;
        tile.Width = width;
        tile.Transitions = transitions;
    }

    private void StartFoldSettleTimer()
    {
        _foldSettleTimer ??= new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _foldSettleTimer.Tick -= OnFoldSettleTick;
        _foldSettleTimer.Tick += OnFoldSettleTick;
        _foldSettleTimer.Stop();
        _foldSettleTimer.Start();
    }

    private void OnFoldSettleTick(object? sender, EventArgs e)
    {
        _foldSettleTimer?.Stop();
        foreach (string name in FoldTiles)
        {
            var tile = this.FindControl<global::Avalonia.Controls.Button>(name);
            if (tile == null) continue;
            if (_readoutCompact)
            {
                if (tile.Width <= 0) tile.IsVisible = false;
                continue;
            }
            if (!double.IsNaN(tile.Width)) SetFoldWidth(tile, double.NaN);
        }
    }

    // ── The readout tile an invisible ghost holds open ──

    private readonly System.Collections.Generic.Dictionary<string, double> _readoutGhostWidth = new(StringComparer.Ordinal);

    internal void SetReadoutTilesGrown(bool grown)
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("readout fold");
        GrowReadoutGhost("lblUploadGhost", grown);
    }

    private void GrowReadoutGhost(string name, bool grown)
    {
        var ghost = this.FindControl<global::Avalonia.Controls.TextBlock>(name);
        if (ghost == null) return;
        if (!grown)
        {
            ghost.Width = 0;
            return;
        }
        if (!_readoutGhostWidth.TryGetValue(name, out double width))
        {
            ghost.Width = double.NaN;
            ghost.Measure(new global::Avalonia.Size(double.PositiveInfinity, double.PositiveInfinity));
            width = ghost.DesiredSize.Width;
            if (width <= 0) return;
            _readoutGhostWidth[name] = width;
        }
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => ghost.Width = width);
    }

    // ── The readout bar's pin ──

    private const string ReadoutHostTabs   = "panReadoutHostTabs";
    private const string ReadoutSpacer     = "panReadoutSpacer";
    private const double ReadoutHomeGap    = 10;
    private const int ReadoutFadeMs        = 160;

    private bool _readoutResizeHooked;
    private bool _readoutBarShown = true;
    private bool _readoutPlaceQueued;
    private double _readoutBarHeight;

    internal void ApplyTopBarPin(string viewName)
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("readout bar pin");
        var bar = this.FindControl<global::Avalonia.Controls.StackPanel>("panReadouts");
        if (bar == null) return;
        HookReadoutResize(bar);
        bool pinned = _cfg?.PinTopBar ?? false;
        bool settings = pinned && viewName == "Settings";
        bool onBarTab = viewName == "Home"
                        || (pinned && viewName is "SplitTunneling" or "UdpScanner" or "About" or "Settings" or "Profiles");
        PlaceReadoutBar(bar, defer: false);
        if (onBarTab)
        {
            DockReadoutBar(bar, settings);
            SetReadoutCompact(settings);
        }
        SetReadoutBarShown(bar, onBarTab);
        ApplyAboutReadoutInset(pinned && viewName == "About");
        ApplySplitReadoutInset(pinned && viewName == "SplitTunneling");
        ApplyUdpReadoutInset(pinned && viewName == "UdpScanner");
        ApplyProfilesReadoutInset(pinned && viewName == "Profiles");
        ApplySettingsReadoutInset(settings);
        if (!pinned) ClearReadoutInsetFor(viewName);
        PaintTopBarPin();
    }

    private void PlaceReadoutBar(global::Avalonia.Controls.StackPanel bar, bool defer)
    {
        var host = ReadoutHost(ReadoutHostTabs);
        if (host == null) return;
        double measured = ReadoutBarMeasuredHeight(bar);
        if (measured > 0) _readoutBarHeight = measured;
        if (_readoutBarHeight <= 0) return;
        SyncReadoutSpacer(_readoutBarHeight);
        if (ReferenceEquals(bar.Parent, host)) return;
        if (!defer)
        {
            MoveReadoutBar(bar, host);
            return;
        }
        if (_readoutPlaceQueued) return;
        _readoutPlaceQueued = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _readoutPlaceQueued = false;
            var target = ReadoutHost(ReadoutHostTabs);
            if (target == null || _readoutBarHeight <= 0) return;
            SyncReadoutSpacer(_readoutBarHeight);
            MoveReadoutBar(bar, target);
        }, global::Avalonia.Threading.DispatcherPriority.Background);
    }

    private static double ReadoutBarMeasuredHeight(global::Avalonia.Controls.StackPanel bar)
        => bar.Bounds.Height > 0 ? bar.Bounds.Height : bar.DesiredSize.Height;

    private void SyncReadoutSpacer(double barHeight)
    {
        var spacer = this.FindControl<global::Avalonia.Controls.Border>(ReadoutSpacer);
        if (spacer == null) return;
        double height = Math.Round(barHeight + ReadoutHomeGap);
        if (Math.Abs(spacer.Height - height) > 0.01) spacer.Height = height;
    }

    private void SetReadoutBarShown(global::Avalonia.Controls.StackPanel bar, bool show)
    {
        if (_readoutBarShown == show && bar.IsVisible == show) return;
        _readoutBarShown = show;
        CrimsonX.Services.BackgroundTask.RunOnUi("readout bar fade", () => FadeReadoutBarAsync(bar, show));
    }

    private async Task FadeReadoutBarAsync(global::Avalonia.Controls.StackPanel bar, bool show)
    {
        if (show)
        {
            if (!bar.IsVisible)
            {
                bar.Opacity = 0;
                bar.IsVisible = true;
                await Task.Delay(10);
            }
            if (_readoutBarShown) bar.Opacity = 1;
            return;
        }
        if (!bar.IsVisible) return;
        bar.Opacity = 0;
        await Task.Delay(ReadoutFadeMs);
        if (!_readoutBarShown) bar.IsVisible = false;
    }

    private void MoveReadoutBar(global::Avalonia.Controls.Control bar, global::Avalonia.Controls.Panel host)
    {
        if (ReferenceEquals(bar.Parent, host)) return;
        if (bar.Parent is global::Avalonia.Controls.Panel parent) parent.Children.Remove(bar);
        host.Children.Add(bar);
    }

    private void DockReadoutBar(global::Avalonia.Controls.StackPanel bar, bool bottom)
    {
        var host = ReadoutHost(ReadoutHostTabs);
        if (host != null)
        {
            var alignment = bottom
                ? global::Avalonia.Layout.VerticalAlignment.Bottom
                : global::Avalonia.Layout.VerticalAlignment.Top;
            if (host.VerticalAlignment != alignment) host.VerticalAlignment = alignment;
        }
        var margin = bottom
            ? new global::Avalonia.Thickness(0, 0, 0, 10)
            : new global::Avalonia.Thickness(0, 10, 0, 0);
        if (bar.Margin != margin) bar.Margin = margin;
    }

    private global::Avalonia.Controls.Panel? ReadoutHost(string name)
        => this.FindControl<global::Avalonia.Controls.Panel>(name);

    internal double ReadoutBarHeight()
    {
        var bar = this.FindControl<global::Avalonia.Controls.StackPanel>("panReadouts");
        if (bar == null) return 0;
        double height = bar.Bounds.Height > 0 ? bar.Bounds.Height : bar.DesiredSize.Height;
        return height > 0 ? height + bar.Margin.Top + bar.Margin.Bottom : 0;
    }

    private void ApplyAboutReadoutInset(bool on)
    {
        if (!on) return;
        var page = this.FindControl<CrimsonX.Pages.AboutPage>("pageAbout");
        page?.SetReadoutInset(ReadoutBarHeight());
    }

    private void ApplySplitReadoutInset(bool on)
    {
        if (!on) return;
        CrimsonX.Pages.SplitTunnelPage.Instance?.SetReadoutInset(ReadoutBarHeight());
    }

    private void ApplyUdpReadoutInset(bool on)
    {
        if (!on) return;
        this.FindControl<CrimsonX.Pages.UdpScannerPage>("pageUdpScanner")?.SetReadoutInset(ReadoutBarHeight());
    }

    private void ApplySettingsReadoutInset(bool on)
    {
        if (!on) return;
        double inset = Math.Max(0, ReadoutBarHeight() - SettingsReadoutTrim);
        CrimsonX.Pages.SettingsPage.Instance?.SetReadoutInset(inset);
    }

    private void ApplyProfilesReadoutInset(bool on)
    {
        if (!on) return;
        this.FindControl<CrimsonX.Pages.ProfilesPage>("pageProfiles")?.SetReadoutInset(ReadoutBarHeight());
    }

    private void ClearReadoutInsetFor(string viewName)
    {
        if (viewName == "About") this.FindControl<CrimsonX.Pages.AboutPage>("pageAbout")?.SetReadoutInset(0);
        else if (viewName == "SplitTunneling") CrimsonX.Pages.SplitTunnelPage.Instance?.SetReadoutInset(0);
        else if (viewName == "UdpScanner") this.FindControl<CrimsonX.Pages.UdpScannerPage>("pageUdpScanner")?.SetReadoutInset(0);
        else if (viewName == "Profiles") this.FindControl<CrimsonX.Pages.ProfilesPage>("pageProfiles")?.SetReadoutInset(0);
        else if (viewName == "Settings") CrimsonX.Pages.SettingsPage.Instance?.SetReadoutInset(0);
    }

    internal void ClearReadoutInsetsExcept(string viewName)
    {
        if (viewName != "About") ClearReadoutInsetFor("About");
        if (viewName != "SplitTunneling") ClearReadoutInsetFor("SplitTunneling");
        if (viewName != "UdpScanner") ClearReadoutInsetFor("UdpScanner");
        if (viewName != "Profiles") ClearReadoutInsetFor("Profiles");
        if (viewName != "Settings") ClearReadoutInsetFor("Settings");
    }

    private void ReapplyReadoutInset()
    {
        bool pinned = _cfg?.PinTopBar ?? false;
        if (_previousNav == "About") ApplyAboutReadoutInset(pinned);
        if (_previousNav == "SplitTunneling") ApplySplitReadoutInset(pinned);
        if (_previousNav == "UdpScanner") ApplyUdpReadoutInset(pinned);
        if (_previousNav == "Profiles") ApplyProfilesReadoutInset(pinned);
        if (_previousNav == "Settings") ApplySettingsReadoutInset(pinned);
    }

    private void PaintTopBarPin()
    {
        bool pinned = _cfg?.PinTopBar ?? false;
        var on  = this.FindControl<global::Avalonia.Controls.PathIcon>("icoPinTopBarOn");
        var off = this.FindControl<global::Avalonia.Controls.PathIcon>("icoPinTopBarOff");
        if (on != null) on.IsVisible = pinned;
        if (off != null) off.IsVisible = !pinned;
    }

    private void HookReadoutResize(global::Avalonia.Controls.StackPanel bar)
    {
        if (_readoutResizeHooked) return;
        bar.SizeChanged += (_, _) =>
        {
            PlaceReadoutBar(bar, defer: true);
            ReapplyReadoutInset();
        };
        bar.AttachedToVisualTree += (_, _) => ReapplyReadoutInset();
        _readoutResizeHooked = true;
    }

    private void PinTopBar_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_cfg == null) return;
        _cfg.PinTopBar = !_cfg.PinTopBar;
        RequestConfigSave();
        ApplyTopBarPin(_previousNav);
    }

    // ── The four stat tiles resize instead of snapping ──

    private bool _statResizeHooked;

    private sealed class StatTile
    {
        public StatTile(global::Avalonia.Controls.Button tile, global::Avalonia.Controls.TextBlock measurer)
        {
            Tile = tile;
            Measurer = measurer;
        }

        public global::Avalonia.Controls.Button Tile { get; }

        public global::Avalonia.Controls.TextBlock Measurer { get; }

        public System.Collections.Generic.List<global::Avalonia.Controls.TextBlock> Labels { get; } = new();

        public double LastTarget { get; set; } = double.NaN;
    }

    private readonly System.Collections.Generic.List<StatTile> _statTiles = new();

    private void HookStatTileResize()
    {
        if (!_statResizeHooked)
        {
            _statResizeHooked = true;
            HookStatTile("panStatLocation", "lblLocationLabel", "lblCountryName");
            HookStatTile("panStatIp", "lblPublicIpLabel", "lblPublicIp");
            HookStatTile("panStatLocalPort", "lblLocalPortLabel", "lblLocalIp");
            HookStatTile("panStatLanPort", "lblLanPortLabel", "lblLanIp");
        }
        RefreshStatWidths();
    }

    private void HookStatTile(string boxName, params string[] labelNames)
    {
        var box = this.FindControl<global::Avalonia.Controls.Border>(boxName);
        if (box?.Child is not global::Avalonia.Controls.Button tile) return;
        var entry = new StatTile(tile, new global::Avalonia.Controls.TextBlock
        {
            TextWrapping = global::Avalonia.Media.TextWrapping.NoWrap,
            TextTrimming = global::Avalonia.Media.TextTrimming.None
        });
        foreach (string name in labelNames)
        {
            var text = this.FindControl<global::Avalonia.Controls.TextBlock>(name);
            if (text == null) continue;
            entry.Labels.Add(text);
            text.PropertyChanged += (_, e) =>
            {
                if (e.Property != global::Avalonia.Controls.TextBlock.TextProperty) return;
                SmoothStatWidth(entry);
            };
        }
        if (entry.Labels.Count > 0) _statTiles.Add(entry);
    }

    private void RefreshStatWidths()
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("stat tiles resize");
        foreach (var tile in _statTiles) SmoothStatWidth(tile);
    }

    private static void SmoothStatWidth(StatTile tile)
    {
        double widest = 0;
        foreach (var label in tile.Labels)
        {
            var measurer = tile.Measurer;
            measurer.FontFamily = label.FontFamily;
            measurer.FontSize = label.FontSize;
            measurer.FontWeight = label.FontWeight;
            measurer.FontStyle = label.FontStyle;
            measurer.Text = label.Text;
            measurer.InvalidateMeasure();
            measurer.Measure(new global::Avalonia.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (measurer.DesiredSize.Width > widest) widest = measurer.DesiredSize.Width;
        }
        double target = Math.Ceiling(widest) + 1
                      + tile.Tile.Padding.Left + tile.Tile.Padding.Right
                      + tile.Tile.BorderThickness.Left + tile.Tile.BorderThickness.Right;
        if (target <= 1 || Math.Abs(tile.LastTarget - target) < 0.5) return;
        tile.LastTarget = target;
        if (double.IsNaN(tile.Tile.Width))
        {
            var transitions = tile.Tile.Transitions;
            tile.Tile.Transitions = null;
            tile.Tile.Width = target;
            tile.Tile.Transitions = transitions;
            return;
        }
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => tile.Tile.Width = target);
    }

    private global::Avalonia.Media.StreamGeometry GenerateSmoothSpline(System.Collections.Generic.List<global::Avalonia.Point> points, bool isFill, double width, double height)
    {
        var geom = new global::Avalonia.Media.StreamGeometry();
        using (var ctx = geom.Open())
        {
            if (points.Count == 0) return geom;
            if (isFill)
            {
                ctx.BeginFigure(new global::Avalonia.Point(points[0].X, height), true);
                ctx.LineTo(points[0]);
            }
            else
            {
                ctx.BeginFigure(points[0], false);
            }
            for (int i = 1; i < points.Count; i++)
            {
                var p0 = i >= 2 ? points[i - 2] : points[i - 1];
                var p1 = points[i - 1];
                var p2 = points[i];
                var p3 = i + 1 < points.Count ? points[i + 1] : points[i];
                double t = 0.25;
                var cp1 = new global::Avalonia.Point(p1.X + (p2.X - p0.X) * t, p1.Y + (p2.Y - p0.Y) * t);
                var cp2 = new global::Avalonia.Point(p2.X - (p3.X - p1.X) * t, p2.Y - (p3.Y - p1.Y) * t);
                ctx.CubicBezierTo(cp1, cp2, p2);
            }
            if (isFill)
            {
                ctx.LineTo(new global::Avalonia.Point(points[points.Count - 1].X, height));
            }
        }
        return geom;
    }
}
