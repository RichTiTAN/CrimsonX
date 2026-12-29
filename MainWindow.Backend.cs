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

public enum ToastKind
{
    Info,

    Success,

    Error,
}

public partial class MainWindow
{
    private bool _isInitializingSettings = false;
    private bool _isModeHotSwapping = false;
    private global::Avalonia.Threading.DispatcherTimer? _saveDebounceTimer;
    private global::Avalonia.Threading.DispatcherTimer? _xrayRestartTimer;
    private global::Avalonia.Threading.DispatcherTimer? _toastTimer;

    private System.Collections.Generic.List<int> _staggerQueue = new();

    private readonly CrimsonX.Services.NetworkDiagnosticsService _netDiag =
        new CrimsonX.Services.NetworkDiagnosticsService();

    // ── Session clock 
    private readonly CrimsonX.Services.SessionManager _session =
        new CrimsonX.Services.SessionManager();

    // ── Toast palette ──

    private static readonly Color ToastSuccessColour = Color.FromRgb(104, 211, 145);

    private static readonly Color ToastErrorColour = Color.FromRgb(245, 101, 101);

    private static readonly Color ToastInfoColour = Color.FromRgb(226, 232, 240);

    public static Color ToastColour(ToastKind kind) => kind switch
    {
        ToastKind.Success => ToastSuccessColour,
        ToastKind.Error => ToastErrorColour,
        _ => ToastInfoColour,
    };

    public static IBrush ToastBrush(ToastKind kind) => new SolidColorBrush(ToastColour(kind));

    public static string AsToastText(string message) => (message ?? "").ToUpperInvariant();
    private static readonly SolidColorBrush BrWhite = new SolidColorBrush(Color.FromRgb(226, 232, 240)); // #E2E8F0

    private System.Windows.Forms.NotifyIcon? _trayIcon;

    private global::Avalonia.Controls.WindowState _restoreState = global::Avalonia.Controls.WindowState.Normal;

    // ── Config Persistence ──

    internal void RequestConfigSave()
    {
        if (_saveDebounceTimer == null)
        {
            _saveDebounceTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _saveDebounceTimer.Tick += (s, e) => { _saveDebounceTimer.Stop(); SaveConfig(); };
        }
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    public void SaveConfig()
    {
        CrimsonX.Services.ConnectionProfileService.OnConfigSaved(_cfg);
        ConfigService.Save(_cfg, _state, _cfg.CfgFile);
    }

    public string GetAppPath(string relPath)
    {
        return Path.Combine(_cfg.BaseDir, relPath);
    }

    private static void TryDeleteFile(string path)

    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
    }

    // ── Engine Process Output Capture ──

    private int? StartDebugProcess(string exePath, string args, string workingDir, string label, bool warnOnly = true)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName         = exePath,
                Arguments        = args,
                WorkingDirectory = workingDir,
                UseShellExecute  = false,
                CreateNoWindow   = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
            };
            var proc = new Process { StartInfo = psi };
            proc.Start();
            try { CrimsonX.Services.JobManager.AddProcess(proc); } catch { }
            int pid = proc.Id;
            _ = Task.Run(async () =>
            {
                try
                {
                    var outTask = Task.Run(async () =>
                    {
                        try
                        {
                            string? line;
                            while ((line = await proc.StandardOutput.ReadLineAsync()) != null)
                                if (!string.IsNullOrWhiteSpace(line) && ShouldLog(line, warnOnly))
                                    CrimsonX.Services.SimpleLogger.Log($"[{label}] {line}");
                        }
                        catch { }
                    });
                    var errTask = Task.Run(async () =>
                    {
                        try
                        {
                            string? line;
                            while ((line = await proc.StandardError.ReadLineAsync()) != null)
                                if (!string.IsNullOrWhiteSpace(line) && ShouldLog(line, warnOnly))
                                    CrimsonX.Services.SimpleLogger.Log($"[{label}] {line}");
                        }
                        catch { }
                    });
                    await Task.WhenAll(outTask, errTask);
                }
                catch { }
                finally { try { proc.Dispose(); } catch { } }
            });
            return pid;
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            return null;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _seenLogs = new();

    private static bool ShouldLog(string line, bool warnOnly)
    {
        if (!warnOnly) return true;
        if (line.IndexOf("is relative and will resolve to", StringComparison.OrdinalIgnoreCase) >= 0)
            return false;
        bool isWarn = line.IndexOf("warn",  StringComparison.OrdinalIgnoreCase) >= 0
            || line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0
            || line.IndexOf("fatal", StringComparison.OrdinalIgnoreCase) >= 0
            || line.IndexOf("alert", StringComparison.OrdinalIgnoreCase) >= 0
            || line.IndexOf("emerg", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!isWarn) return false;
        string payload = line;
        string[] tags = { "[warn]", "[warning]", "[error]", "[err]", "[fatal]", "[alert]", "[emerg]" };
        foreach (var tag in tags)
        {
            int idx = line.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                payload = line.Substring(idx + tag.Length).Trim();
                break;
            }
        }
        if (_seenLogs.Count > 2000) _seenLogs.Clear();
        if (payload.Length > 0 && !_seenLogs.TryAdd(payload, 1))
        {
            return false;
        }
        return true;
    }

    // ── LAN IP / Port Display ──

    private async Task UpdateLanIpAsync()
    {
        try
        {
            var ip = await Task.Run(() => 
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(ni => ni.OperationalStatus == OperationalStatus.Up
                              && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(ni => ni.GetIPProperties().UnicastAddresses)
                    .Where(ua => ua.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    .Select(ua => ua.Address.ToString())
                    .Where(ipStr => !ipStr.StartsWith("127.") && !ipStr.StartsWith("169.254."))
                    .FirstOrDefault();
            });
            _state.LanIp = ip ?? "Unknown";
        }
        catch { _state.LanIp = "Unknown"; }
    }

    private void ApplySystemProxyForMode()
    {
        ProxyService.SetSystemProxy(_cfg.LastXrayMode == "Proxy Mode",
            CrimsonX.Services.ExitNodeChain.ActivePort);
    }

    private void UpdateLocalPortUI()
    {
        if (lblLocalIp == null) return;
        lblLocalIp.ClearValue(global::Avalonia.Controls.TextBlock.ForegroundProperty);
        if (_state.IsConnected || _state.IsEngineRunning)
        {
            lblLocalIp.Text = "127.0.0.1:" + CrimsonX.Services.ExitNodeChain.ActivePort;
        }
        else
        {
            lblLocalIp.Text = CrimsonX.Localization.AppStrings.StatusDisconnected;
        }
    }

    internal void UpdateLanPortUI()
    {
        var lblLanIp = this.FindControl<global::Avalonia.Controls.TextBlock>("lblLanIp");
        if (lblLanIp == null) return;
        lblLanIp.ClearValue(global::Avalonia.Controls.TextBlock.ForegroundProperty);
        if (!_cfg.AllowLanConnections)
        {
            lblLanIp.Text = CrimsonX.Localization.AppStrings.LanPortDisabled;
        }
        else
        {
            if (_state.IsConnected || _state.IsEngineRunning)
            {
                string displayIp = (_cfg.EnableAdapterBinding && !string.IsNullOrWhiteSpace(_cfg.SelectedAdapterIp)) ? _cfg.SelectedAdapterIp : (_state.LanIp ?? "Unknown");
                    lblLanIp.Text = displayIp + ":" + CrimsonX.Services.ExitNodeChain.ActivePort;
            }
            else
            {
                lblLanIp.Text = CrimsonX.Localization.AppStrings.StatusDisconnected;
            }
        }
    }

    // ── Toast Notifications ──

    private const double ToastDefaultBottom = 25;
    private const double ToastAppsGamesLift = 45;
    private const double ToastQuickSettingsGap = 10;

    internal static double ToastBottomForView(bool onHome, bool onAppsGames, double hostHeight, double quickSettingsTop)
    {
        if (onAppsGames) return ToastDefaultBottom + ToastAppsGamesLift;
        if (!onHome || hostHeight <= 0 || quickSettingsTop <= 0 || quickSettingsTop >= hostHeight)
            return ToastDefaultBottom;
        return Math.Max(ToastDefaultBottom, hostHeight - quickSettingsTop + ToastQuickSettingsGap);
    }

    private void PositionToast(Border toast)
    {
        bool onHome = _previousNav == "Home";
        bool onAppsGames = _previousNav == "AppsGames" || _previousNav == "Profiles";
        double hostHeight = 0, quickSettingsTop = 0;
        var quickSettings = this.FindControl<Control>("quickSettings");
        if (onHome && quickSettings != null && toast.Parent is Visual host)
        {
            hostHeight = host.Bounds.Height;
            var point = quickSettings.TranslatePoint(new Point(0, 0), host);
            if (point.HasValue) quickSettingsTop = point.Value.Y;
        }
        double bottom = ToastBottomForView(onHome, onAppsGames, hostHeight, quickSettingsTop);
        if (_previousNav == "Settings" && (_cfg?.PinTopBar ?? false))
            bottom = Math.Max(bottom, ReadoutBarHeight() + ToastQuickSettingsGap);
        toast.Margin = new Thickness(0, 0, 0, bottom);
    }

    private void RepositionVisibleToast()
    {
        var toast = this.FindControl<Border>("ToastBorder");
        if (toast is { IsVisible: true }) PositionToast(toast);
    }

    public void ShowToast(string message, ToastKind kind = ToastKind.Info)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var toast = this.FindControl<Border>("ToastBorder");
            var toastText = this.FindControl<TextBlock>("ToastText");
            if (toast == null || toastText == null) return;
            PositionToast(toast);
            _toastTimer?.Stop();
            bool isFa = CrimsonX.Localization.AppStrings.IsPersian;
            toastText.Text = AsToastText(message);
            toastText.FontFamily = isFa
                ? new global::Avalonia.Media.FontFamily("Segoe UI")
                : global::Avalonia.Media.FontFamily.Default;
            toastText.FlowDirection = isFa
                ? global::Avalonia.Media.FlowDirection.RightToLeft
                : global::Avalonia.Media.FlowDirection.LeftToRight;
            toastText.FontWeight = global::Avalonia.Media.FontWeight.Bold;
            toastText.LetterSpacing = 0.5;
            toastText.Foreground = ToastBrush(kind);
            toast.Opacity = 0;
            toast.IsVisible = true;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => PositionToast(toast), global::Avalonia.Threading.DispatcherPriority.Loaded);
            global::Avalonia.Threading.DispatcherTimer.RunOnce(() => { toast.Opacity = 1; }, TimeSpan.FromMilliseconds(20));
            if (_toastTimer == null)
            {
                _toastTimer = new global::Avalonia.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(3)
                };
                _toastTimer.Tick += (s, e) =>
                {
                    _toastTimer?.Stop();
                    if (toast != null)
                    {
                        toast.Opacity = 0;
                        global::Avalonia.Threading.DispatcherTimer.RunOnce(() => { toast.IsVisible = false; }, TimeSpan.FromMilliseconds(300));
                    }
                };
            }
            _toastTimer.Start();
        });
    }

    // ── Connect Progress ──

    private global::Avalonia.Threading.DispatcherTimer? _fillAnimTimer;
    private double _currentFillPct = 0;
    private double _targetFillPct = -1;

    private global::Avalonia.Controls.TextBlock? _connectText;
    private global::Avalonia.Controls.TextBlock? _connectConnectedText;
    private global::Avalonia.Controls.Border? _connectBox;
    private global::Avalonia.Controls.Border? _connectPress;
    private global::Avalonia.Controls.Border? _connectBreathControl;
    private readonly CrimsonX.Services.ConnectBreath _connectBreath = new CrimsonX.Services.ConnectBreath();

    private void EnsureConnectBoxResources()
    {
        _connectText ??= this.FindControl<global::Avalonia.Controls.TextBlock>("txtConnectBtn");
        _connectConnectedText ??= this.FindControl<global::Avalonia.Controls.TextBlock>("txtConnectedBtn");
        _connectBox ??= this.FindControl<global::Avalonia.Controls.Border>("panConnectBox");
        _connectPress ??= this.FindControl<global::Avalonia.Controls.Border>("panConnectPress");
        _connectBreathControl ??= this.FindControl<global::Avalonia.Controls.Border>("panConnectBreath");
    }

    private void ApplyConnectBreath(bool comingUp)
    {
        EnsureConnectBoxResources();
        if (_connectBreathControl == null) return;
        _connectBreathControl.Opacity = CrimsonX.Helpers.MotionService.IsPaused
            ? (comingUp ? CrimsonX.Services.ConnectBreath.PeakOpacity : 0)
            : _connectBreath.Next(DateTime.UtcNow, comingUp);
    }

    // ── Connect box press feedback ──

    private void HomeConnectBoxPress(object? sender, global::Avalonia.Input.PointerPressedEventArgs e)
        => SetHomeConnectBoxPressed(true);

    private void HomeConnectBoxRelease(object? sender, global::Avalonia.Input.PointerReleasedEventArgs e)
        => SetHomeConnectBoxPressed(false);

    private void HomeConnectBoxCaptureLost(object? sender, global::Avalonia.Input.PointerCaptureLostEventArgs e)
        => SetHomeConnectBoxPressed(false);

    private void SetHomeConnectBoxPressed(bool pressed)
    {
        EnsureConnectBoxResources();
        var inner = this.FindControl<global::Avalonia.Controls.Panel>("panConnectBoxInner");
        if (inner != null)
        {
            double s = pressed ? 0.97 : 1.0;
            inner.RenderTransform = new global::Avalonia.Media.ScaleTransform(s, s);
        }
        if (_connectPress != null) _connectPress.Opacity = pressed ? 1.0 : 0.0;
    }

    private void ResetConnectProgressBaseline()
    {
        _targetFillPct = -1;
        _currentFillPct = 0;
    }

    private void SetConnectButtonProgress(int percent)
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("connect progress");
        EnsureConnectBoxResources();
        if (percent < 0)
        {
            CrimsonX.Services.UiEventBus.Instance.PublishConnectionProgress(-1);
            _targetFillPct = -1;
            _currentFillPct = 0;
            _fillAnimTimer?.Stop();
            _connectBox?.Classes.Remove("connected");
            ApplyConnectBreath(false);
            if (_connectText != null)
            {
                _connectText.Text = CrimsonX.Localization.AppStrings.StatusConnect;
                _connectText.Opacity = 1;
            }
            if (_connectConnectedText != null) _connectConnectedText.Opacity = 0;
            return;
        }
        if (!_state.IsEngineRunning && !_state.IsConnected) return;
        if (_state.IsConnected && !_state.IsReconnecting && percent < ConnectProgress.Connected) return;
        int current = _targetFillPct >= 0
            ? (int)System.Math.Round(_targetFillPct * 100.0)
            : 0;
        int effective = System.Math.Max(current, System.Math.Clamp(percent, 0, 100));
        CrimsonX.Services.UiEventBus.Instance.PublishConnectionProgress(effective);
        double target = System.Math.Clamp(effective / 100.0, 0.0, 1.0);
        if (_targetFillPct >= 0 && target <= _targetFillPct) return; 
        _targetFillPct = target;
        if (_fillAnimTimer == null)
        {
            _fillAnimTimer = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _fillAnimTimer.Tick += (s, e) => {
                using var _busy = CrimsonX.Services.UiBusy.Scope("connect fill tick");
                if (_targetFillPct < 0) return;
                bool paused = CrimsonX.Helpers.MotionService.IsPaused;
                if (paused) _currentFillPct = _targetFillPct;
                if (_state.IsConnected && !_state.IsReconnecting) _targetFillPct = 1.0;
                double diff = _targetFillPct - _currentFillPct;
                if (System.Math.Abs(diff) < 0.005) _currentFillPct = _targetFillPct;
                else _currentFillPct += diff * 0.74;
                EnsureConnectBoxResources();
                bool comingUp = CrimsonX.Services.ConnectPhaseUi.IsComingUp(_state.IsConnected, _state.IsEngineRunning, _state.IsReconnecting);
                if (!_state.IsConnected)
                {
                    if (_connectText != null && _connectText.Opacity < 1) _connectText.Opacity = 1;
                    if (_connectConnectedText != null && _connectConnectedText.Opacity > 0) _connectConnectedText.Opacity = 0;
                }
                ApplyConnectBreath(comingUp);
                if (_currentFillPct >= 0.999 && _targetFillPct >= 1.0 && _state.IsConnected)
                {
                    ApplyConnectBreath(false);
                    if (_connectBox != null && !_connectBox.Classes.Contains("connected")) _connectBox.Classes.Add("connected");
                    SetSparklinesVisible(true);
                    SetReadoutTilesGrown(true);
                    if (_connectText != null) _connectText.Opacity = 0;
                    if (_connectConnectedText != null)
                    {
                        _connectConnectedText.Text = CrimsonX.Localization.AppStrings.StatusConnected;
                        _connectConnectedText.Opacity = 1;
                    }
                    _targetFillPct = -1;
                    _fillAnimTimer.Stop();
                }
                if (paused) _fillAnimTimer.Stop();
            };
        }
        if (!_fillAnimTimer.IsEnabled)
            _fillAnimTimer.Start();
    }

    // ── Stop Engines / Disconnect Cleanup ──

    private void StopAllEngines(bool isClosing = false)
    {
        using var _busy = CrimsonX.Services.UiBusy.Scope("disconnect cleanup");
        try { _reapplyCts?.Cancel(); } catch { }
        CrimsonX.Services.ExitNodeChain.SetChainActive(false);
        _lastEngineChangeUtc = DateTime.UtcNow;
        lock (_pipelineCtsLock) { try { _pipelineCts?.Cancel(); } catch { } }
        CrimsonX.Services.BackgroundTask.Run("stop engine", () => Task.Run(() => CrimsonX.Services.XrayPipelineManager.StopXray()));
        _state.AbortBoot       = true;
        _state.IsEngineRunning = false;
        lock (_staggerQueue) { _staggerQueue.Clear(); }
        _session.Stop();
        _netDiag.StopStatsPolling();
        _netDiag.StopGeoTrace();
        CrimsonX.Services.TunnelTrafficWatch.Reset();
        _logClearTimer?.Stop();
        ProxyService.SetSystemProxy(false);
        SetConnectButtonProgress(-1);
        EnsureConnectBoxResources();
        _connectBox?.Classes.Remove("connected");
        int? xrayDebugPid = _xrayDebugPid; _xrayDebugPid = null;
        int? sbDebugPid = _sbDebugPid; _sbDebugPid = null;
        int? sbPid = _sbPid; _sbPid = null;
        StopTunnelWatch();
        var killTask = Task.Run(() => {
            CrimsonX.Services.IpsecTunnelEngine.KillNow();
            CrimsonX.Services.ProcessService.KillVpnProcess(xrayDebugPid);
            CrimsonX.Services.ProcessService.KillVpnProcess(sbDebugPid);
            CrimsonX.Services.ProcessService.KillVpnProcess(sbPid);
            CrimsonX.Services.DummyXrayServer.Stop();
            CrimsonX.Services.TunnelEngine.Stop();
            CrimsonX.Services.IpsecTunnelEngine.StopAll();
            CrimsonX.Services.WarpService.StopAll();
            CrimsonX.Services.XrayPipelineManager.StopXray();
            CrimsonX.Services.TunAdapterCleanup.RemoveOrphans();
            CrimsonX.Services.GeneratedArtifacts.Cleanup();
        });
        if (isClosing)
        {
            killTask.Wait(3000);
            CrimsonX.Services.ProcessService.KillOrphanEngines();
            CrimsonX.Services.JobManager.Shutdown();
        }
        else
        {
            CrimsonX.Services.BackgroundTask.Run("dns restore", () => CrimsonX.Services.SystemDnsService.RestoreAsync());
        }
        CrimsonX.Services.ConfigTester.ResetBackgroundFlowStats();
        CrimsonX.Services.SimpleLogger.Log($"[Disconnect] Mode={_pollMode}, isClosing={isClosing}");
        DummyXrayActive         = false;
        _state.IsConnected      = false;
        _state.IsReconnecting   = false;
        _state.LastTotalBytes   = 0;
        _state.SessionDataBytes = 0;
        _state.SessionStartTime = null;
        _state.SpeedSamples     = _state.SpeedSamples ?? new double[5]; Array.Clear(_state.SpeedSamples, 0, _state.SpeedSamples.Length);
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => {
            var graphUpload = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphUpload");
        var graphDownload = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphDownload");
        var graphUploadFill = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphUploadFill");
        var graphDownloadFill = this.FindControl<global::Avalonia.Controls.Shapes.Path>("graphDownloadFill");
        if (graphUpload != null) graphUpload.Data = null;
        if (graphDownload != null) graphDownload.Data = null;
        if (graphUploadFill != null) graphUploadFill.Data = null;
        if (graphDownloadFill != null) graphDownloadFill.Data = null;
        SetSparklinesVisible(false);
        SetReadoutTilesGrown(false);
        var panTimerContent = this.FindControl<global::Avalonia.Controls.StackPanel>("panTimerContent");
            if (panTimerContent != null) panTimerContent.IsVisible = false;
            var lblDisconnected = this.FindControl<TextBlock>("lblDisconnected");
            if (lblDisconnected != null) lblDisconnected.IsVisible = true;
            var lblPing = this.FindControl<TextBlock>("lblPing");
            if (lblPing != null) lblPing.Text = "0 ms";
            UpdateLocalPortUI();
            UpdateLanPortUI();
            var lblTimer = this.FindControl<TextBlock>("lblTimer");
            if (lblTimer != null) lblTimer.Text = "00:00:00";
            var lblCountryName = this.FindControl<TextBlock>("lblCountryName");
            if (lblCountryName != null) lblCountryName.Text = CrimsonX.Localization.AppStrings.StatusDisconnected;
            var lblPublicIp = this.FindControl<TextBlock>("lblPublicIp");
            if (lblPublicIp != null) lblPublicIp.Text = CrimsonX.Localization.AppStrings.StatusDisconnected;
            _exitIpFull = "";
            SetPublicIpTip("");
            UpdateStatusText();
            CrimsonX.Pages.SettingsPage.Instance?.RefreshDummyXrayButton();
        });
        if (!isClosing)
        {
            Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (txtConnectBtn != null)
                {
                    txtConnectBtn.Text = CrimsonX.Localization.AppStrings.StatusConnect;
                    txtConnectBtn.Foreground = BrWhite;
                }
                var lblTot = this.FindControl<TextBlock>("lblTotalData");
                if (lblTot != null) lblTot.Text = "0 MB";
                var lblDn = this.FindControl<TextBlock>("lblDownloadSpeed");
                if (lblDn != null) lblDn.Text = "0 KB/s";
                var lblUp = this.FindControl<TextBlock>("lblUploadSpeed");
                if (lblUp != null) lblUp.Text = "0 KB/s";
                var lblPing = this.FindControl<TextBlock>("lblPing");
                if (lblPing != null) lblPing.Text = "0 ms";
            });
        }
    }

    // ── Port Display, Copy & Ping Refresh ──

    private void LocalPort_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var lbl = this.FindControl<TextBlock>("lblLocalIp");
        if (lbl != null) DoCopyIp(lbl.Text);
    }
    
    private void LanPort_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var lbl = this.FindControl<TextBlock>("lblLanIp");
        if (lbl != null) DoCopyIp(lbl.Text);
    }

    private void PublicIp_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        var lbl = this.FindControl<TextBlock>("lblPublicIp");
        if (lbl != null) DoCopyPublicIp(_exitIpFull.Length > 0 ? _exitIpFull : lbl.Text);
    }

    private void DoCopyPublicIp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string value = text.Trim();
        if (value == CrimsonX.Localization.AppStrings.StatusDisconnected
            || value == CrimsonX.Localization.AppStrings.Disabled
            || value == CrimsonX.Localization.AppStrings.GeoTracing
            || value == CrimsonX.Localization.AppStrings.GeoTimeout) return;
        if (!System.Net.IPAddress.TryParse(value, out _)) return;
        var clipboard = global::Avalonia.Controls.TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null) _ = clipboard.SetTextAsync(value);
        ShowToast(CrimsonX.Localization.AppStrings.ToastCopiedToClipboard, kind: ToastKind.Success);
    }

    private void DoCopyIp(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text) && text.Contains(":") && text != CrimsonX.Localization.AppStrings.StatusDisconnected && text != CrimsonX.Localization.AppStrings.Disabled)
        {
            var clipboard = global::Avalonia.Controls.TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null) _ = clipboard.SetTextAsync(text);
            string msg = CrimsonX.Localization.AppStrings.ToastCopiedToClipboard;
            ShowToast(msg, kind: ToastKind.Success);
        }
    }

    private void RefreshPing_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_state.IsConnected && !_state.IsGeoTracing)
        {
            StartGeoPing();
        }
    }

    private void WarpToggle_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        _cfg.EnableWarp = !_cfg.EnableWarp;
        ApplyWarpUI();
        RequestConfigSave();
        if (_state.IsEngineRunning)
            ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges, ToastKind.Info);
    }

    internal void ApplyWarpUI()
    {
        bool on = _cfg.EnableWarp;
        var state = this.FindControl<TextBlock>("lblWarpState");
        if (state != null)
        {
            state.Text = on ? CrimsonX.Localization.AppStrings.ToggleOn : CrimsonX.Localization.AppStrings.ToggleOff;
            state.Foreground = new SolidColorBrush(Color.Parse(on ? "#38A169" : "#8B949E"));
        }
        var panel = this.FindControl<Border>("panStatWarp");
        if (panel != null)
        {
            panel.ClearValue(Border.BorderBrushProperty);
            panel.Classes.Remove("warpOn");
            if (on) panel.Classes.Add("warpOn");
        }
        CrimsonX.Pages.SettingsPage.Instance?.SyncWarpUI();
    }

    private DateTime _lastEngineChangeUtc = DateTime.MinValue;
    private const int ConnectSettleWindowMs = 1500;
    private const int TunStartupGraceMs = 3000;

    // ── Connect / Disconnect Trigger ──

    internal enum OfflineGuard
    {
        Ask,
        AbortIfOffline,
        Skip
    }

    private readonly record struct ConnectPreCheck(
        bool VpnAdapterInUse,
        bool AdapterMissing,
        bool DirectUdpAdapterMissing,
        bool HasUsableConnection);

    private void btnConnect_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e) =>
        CrimsonX.Services.BackgroundTask.RunOnUi("connect click", () => HandleConnectRequestAsync(OfflineGuard.Ask));

    internal void ConnectDisconnect() => CrimsonX.Services.BackgroundTask.Run("connect request", () => HandleConnectRequestAsync(OfflineGuard.Ask));
    internal void ConnectAfterCheck() => CrimsonX.Services.BackgroundTask.Run("connect after check", () => HandleConnectRequestAsync(OfflineGuard.Skip));
    internal void BeginAutoConnect()  => CrimsonX.Services.BackgroundTask.Run("auto-connect", () => HandleConnectRequestAsync(OfflineGuard.AbortIfOffline));

    private async Task HandleConnectRequestAsync(OfflineGuard guard)
    {
        try
        {
        StartUiStallWatch();
        bool busy = _state.IsConnected || _state.IsEngineRunning;
        if (busy)
        {
            if (guard != OfflineGuard.Ask)
            {
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Connect] request ignored (guard={guard}, already {(_state.IsConnected ? "connected" : "connecting")}).");
                return;
            }
            if (!_state.IsConnected && (DateTime.UtcNow - _lastEngineChangeUtc).TotalMilliseconds < ConnectSettleWindowMs)
            {
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Connect] the click landed within {ConnectSettleWindowMs} ms of a fresh connect; the start is cancelled rather than waited out.");
            }
            CrimsonX.Services.SimpleLogger.Log($"[Connect] disconnecting on request (guard={guard}).");
            StopAllEngines();
            return;
        }
        var pre = await Task.Run(() =>
        {
            string selectedName = _cfg.SelectedAdapterName ?? "";
            string directUdpName = _cfg.DirectUdpAdapterName ?? "";
            bool vpnMode = string.Equals(_cfg.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase);
            bool bindingCheck = _cfg.EnableAdapterBinding && !string.IsNullOrWhiteSpace(selectedName);
            bool perConfigCheck = CrimsonX.Services.XrayConfigWriter.UsesPerConfigAdapters(_cfg);
            bool directUdpCheck = _cfg.EnableDirectUDP && !string.IsNullOrWhiteSpace(directUdpName);
            bool wantsUsable = guard != OfflineGuard.Skip;
            if (!vpnMode && !bindingCheck && !perConfigCheck && !directUdpCheck && !wantsUsable)
                return new ConnectPreCheck(false, false, false, true);
            var adapters = CrimsonX.Services.ConnectivityService.Snapshot();
            bool vpnInUse = vpnMode && CrimsonX.Services.VpnAdapterGuard.IsInUse(adapters);
            bool adapterMissing = false;
            if (bindingCheck)
                adapterMissing = !adapters.Any(a => a.IsUp && string.Equals(a.Name, selectedName, StringComparison.Ordinal));
            if (!adapterMissing && perConfigCheck)
            {
                for (int slot = 1; slot <= 2; slot++)
                {
                    var (pickedName, pickedIp) = CrimsonX.Services.XrayConfigWriter.CustomConfigAdapter(_cfg, slot);
                    if (pickedIp.Length == 0) continue;
                    if (!adapters.Any(a => a.IsUp && string.Equals(a.Name, pickedName, StringComparison.Ordinal)))
                    {
                        adapterMissing = true;
                        break;
                    }
                }
            }
            bool directUdpMissing = directUdpCheck
                && !adapters.Any(a => a.IsUp && string.Equals(a.Name, directUdpName, StringComparison.Ordinal));
            bool usable = !wantsUsable || CrimsonX.Services.ConnectivityService.HasUsableConnection(adapters);
            return new ConnectPreCheck(vpnInUse, adapterMissing, directUdpMissing, usable);
        });
        using (CrimsonX.Services.UiBusy.Scope("connect checks"))
        {
            if (pre.VpnAdapterInUse)
            {
                ShowToast(CrimsonX.Localization.AppStrings.ToastVpnInUse, ToastKind.Error);
                return;
            }
            if (pre.AdapterMissing)
            {
                ShowToast(CrimsonX.Localization.AppStrings.ToastAdapterNotAvailable, ToastKind.Error);
                return;
            }
            if (pre.DirectUdpAdapterMissing)
            {
                ShowToast(CrimsonX.Localization.AppStrings.ToastDirectUdpAdapterFallback);
                _cfg.DirectUdpAdapterName = "";
                _cfg.DirectUdpAdapterIp = "";
                RequestConfigSave();
            }
        }
        if (guard != OfflineGuard.Skip && !pre.HasUsableConnection)
        {
            if (guard == OfflineGuard.AbortIfOffline)
            {
                CrimsonX.Services.SimpleLogger.Log("[Connect] No usable internet connection detected; auto-connect skipped.");
                if (IsVisible && WindowState != WindowState.Minimized)
                    ShowToast(CrimsonX.Localization.AppStrings.NoInternetTitle, ToastKind.Error);
                return;
            }
            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }
            var noNetDialog = new CrimsonX.Dialogs.ConfirmDialog(
                CrimsonX.Localization.AppStrings.NoInternetTitle,
                CrimsonX.Localization.AppStrings.NoInternetMessage,
                CrimsonX.Localization.AppStrings.Yes,
                CrimsonX.Localization.AppStrings.No);
            string? noNetResult = await noNetDialog.ShowDialog<string>(this);
            if (noNetResult != "Yes") return;
        }
        StartEnginesAsync();
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
        }
    }

    // ── VPN Adapter Check & Mode Hot-Swap ──

    private bool IsVpnAdapterInUse()
    {
        try
        {
            return CrimsonX.Services.VpnAdapterGuard.IsInUse(CrimsonX.Services.ConnectivityService.Snapshot());
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            return false;
        }
    }

    private Task<bool> HotSwapConnectionModeAsync(string oldMode, string newMode)
    {
        try
        {
            ApplySystemProxyForMode();
            CrimsonX.Services.SimpleLogger.Log($"[ModeHotSwap] {oldMode} -> {newMode} (system proxy only)");
            Dispatcher.UIThread.Post(() =>
            {
                UpdateLocalPortUI();
                UpdateLanPortUI();
            });
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            ShowToast(CrimsonX.Localization.AppStrings.ToastModeSwitchFailed, ToastKind.Error);
            return Task.FromResult(false);
        }
    }

    // ── Engine Start & Restart ──

    private async void StartEnginesAsync()
    {
        try
        {
        await RunDynamicPipelineAsyncCore();
        }
        catch (OperationCanceledException)
        {
            StopAllEngines();
        }
        catch (NoFlowingConfigException)
        {
            ShowToast(CrimsonX.Localization.AppStrings.ToastNoFlowingConfig, ToastKind.Error);
            StopAllEngines();
        }
        catch (Exception ex) when (IsUserAbort(ex))
        {
            CrimsonX.Services.SimpleLogger.Log("[Connect] the connect was cancelled before it finished; no error is shown.");
            StopAllEngines();
        }
        catch (CrimsonX.Services.TunnelStartException ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            CrimsonX.Services.SimpleLogger.Log("[Connect] the tunnel start failed: " + ex.Detail);
            ShowToast(ex.Message, ToastKind.Error);
            StopAllEngines();
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            ShowToast(CrimsonX.Localization.AppStrings.ToastEngineStartFailedPrefix + ex.Message, ToastKind.Error);
            StopAllEngines();
        }
    }

    private bool IsUserAbort(Exception ex)
        => ex is OperationCanceledException or TaskCanceledException
           || (_pipelineCts?.IsCancellationRequested ?? false);

    private const int RestartExitNodeTimeoutSeconds = 20;

    private bool _exitNodeDroppedOnRestart;

    internal bool ExitNodeDroppedOnLastRestart => _exitNodeDroppedOnRestart;

    private readonly System.Threading.SemaphoreSlim _singBoxRestartLock = new System.Threading.SemaphoreSlim(1, 1);

    private CancellationTokenSource? _reapplyCts;

    private CancellationTokenSource? _tunnelWatchCts;

    private readonly System.Threading.SemaphoreSlim _tunnelRecoveryLock = new System.Threading.SemaphoreSlim(1, 1);

    private bool _tunnelRecovering;

    private void StartTunnelWatch()
    {
        _ = CrimsonX.Services.Proton.ProtonAutoSync.AfterConnectAsync(_cfg);
        StopTunnelWatch();
        var cts = new CancellationTokenSource();
        _tunnelWatchCts = cts;
        var token = cts.Token;
        _ = Task.Run(() => CrimsonX.Services.TunnelHealthMonitor.RunAsync(
            () => _state.IsConnected,
            () => CrimsonX.Services.TunnelEngine.IsRebuilding || _tunnelRecovering,
            () => CrimsonX.Services.TunnelTrafficWatch.SawActivityWithin(
                CrimsonX.Services.TunnelHealthMonitor.TrafficVetoWindowMs),
            () => CrimsonX.Services.TunnelTrafficWatch.BytesPerSec,
            hop => OnTunnelHopSuspect(hop),
            hop => _ = OnTunnelHopLostAsync(hop, token),
            () => OnTunnelsAnswered(),
            token));
    }

    private void StopTunnelWatch()
    {
        try { _tunnelWatchCts?.Cancel(); } catch { }
        _tunnelWatchCts?.Dispose();
        _tunnelWatchCts = null;
    }

    private const int IpsecGraceSeconds = 5;

    private void OnTunnelHopSuspect(CrimsonX.Services.TunnelHealthMonitor.Hop hop)
    {
        if (hop == null || !_state.IsConnected) return;
        if (!string.Equals(hop.Group, CrimsonX.Services.TunnelEngine.GroupCustom, StringComparison.OrdinalIgnoreCase)) return;
        _state.IsReconnecting = true;
        SetConnectVisualState(true);
    }

    private async Task OnTunnelHopLostAsync(CrimsonX.Services.TunnelHealthMonitor.Hop hop, CancellationToken token)
    {
        if (hop == null || token.IsCancellationRequested || !_state.IsConnected) return;
        if (hop.Kind == CrimsonX.Services.TunnelHealthMonitor.HopKind.Ipsec)
        {
            await RecoverIpsecGroupAsync(hop.Group, token).ConfigureAwait(false);
            return;
        }
        bool awg = hop.Kind == CrimsonX.Services.TunnelHealthMonitor.HopKind.Awg;
        if (CrimsonX.Services.TunnelEngine.IsAlive(hop.Group, awg))
        {
            CrimsonX.Services.SimpleLogger.Log(
                $"[Tunnel] ({hop.Group}) '{hop.Label}' is silent but its engine is alive; the client redials on its own, so it is left running.");
            return;
        }
        await RestartTunnelEngineAsync(hop, token).ConfigureAwait(false);
    }

    private void OnTunnelsAnswered()
    {
        if (!_state.IsConnected) return;
        _state.IsReconnecting = false;
        CrimsonX.Services.SimpleLogger.Log("[Tunnel] every hop answers again; the session is back to connected.");
        Dispatcher.UIThread.Post(() => SetConnectVisualState(false));
    }

    private async Task RecoverIpsecGroupAsync(string group, CancellationToken token)
    {
        if (!await _tunnelRecoveryLock.WaitAsync(0).ConfigureAwait(false)) return;
        _tunnelRecovering = true;
        try
        {
            var targets = CrimsonX.Services.TunnelEngine.PlannedTargets(group)
                .Where(t => t != null && t.Parsed != null && t.Parsed.RequiresIpsec).ToList();
            if (targets.Count == 0) return;
            CrimsonX.Services.SimpleLogger.Log(
                $"[Tunnel] ({group}) restarting {targets.Count} IKEv2 tunnel(s) on their next address.");
            int delaySeconds = 10;
            for (int attempt = 1; !token.IsCancellationRequested && _state.IsConnected; attempt++)
            {
                string engineState = CrimsonX.Services.IpsecTunnelEngine.EngineStateOf(group);
                bool engineClaimsUp = CrimsonX.Services.IpsecTunnelEngine.IsRunning(group)
                    && (engineState == "up" || engineState == "starting");
                if (engineClaimsUp)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(IpsecGraceSeconds), token).ConfigureAwait(false); }
                    catch { break; }
                    if (await AwaitGroupHopsAsync(targets, token).ConfigureAwait(false))
                    {
                        CrimsonX.Services.SimpleLogger.Log(
                            $"[Tunnel] ({group}) the running IKEv2 engine answered on attempt {attempt} " +
                            $"(state: {engineState}); no restart was needed.");
                        return;
                    }
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Tunnel] ({group}) the IKEv2 engine reported {engineState} but stayed silent; " +
                        "one more probe decides.");
                }
                if (CrimsonX.Services.TunnelTrafficWatch.SawActivityWithin(
                        CrimsonX.Services.TunnelHealthMonitor.TrafficVetoWindowMs)
                    || await AwaitGroupHopsAsync(targets, token, 6000, firstTargetOnly: true).ConfigureAwait(false))
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Tunnel] ({group}) traffic moved through the tunnel while the probes were silent; " +
                        "the IKEv2 engine is left running.");
                    OnTunnelsAnswered();
                    return;
                }
                CrimsonX.Services.IpsecTunnelEngine.Stop(group);
                CrimsonX.Services.IpsecTunnelEngine.RotateToNextAddress(targets);
                string startError = "";
                bool started = await Task.Run(() => CrimsonX.Services.IpsecTunnelEngine.EnsureStarted(
                    _cfg, _cfg.SbDir, group, targets, token, out startError), token).ConfigureAwait(false);
                if (!started)
                    CrimsonX.Services.SimpleLogger.Log($"[Tunnel] ({group}) ikev2 recovery attempt {attempt} failed: {startError}");
                else if (await AwaitGroupHopsAsync(targets, token).ConfigureAwait(false))
                {
                    CrimsonX.Services.SimpleLogger.Log(
                        $"[Tunnel] ({group}) ikev2 recovered on attempt {attempt} from a new address.");
                    return;
                }
                if (token.IsCancellationRequested || !_state.IsConnected) break;
                try { await Task.Delay(TimeSpan.FromSeconds(delaySeconds), token).ConfigureAwait(false); }
                catch { break; }
                delaySeconds = Math.Min(30, delaySeconds + 10);
            }
        }
        finally
        {
            _tunnelRecovering = false;
            _tunnelRecoveryLock.Release();
        }
    }

    private async Task RestartTunnelEngineAsync(CrimsonX.Services.TunnelHealthMonitor.Hop hop, CancellationToken token)
    {
        if (!await _tunnelRecoveryLock.WaitAsync(0).ConfigureAwait(false)) return;
        _tunnelRecovering = true;
        try
        {
            bool awg = hop.Kind == CrimsonX.Services.TunnelHealthMonitor.HopKind.Awg;
            var targets = CrimsonX.Services.TunnelEngine.PlannedTargets(hop.Group)
                .Where(t => t != null && t.Parsed?.RequiresIpsec != true && (t.Parsed?.RequiresAwg == true) == awg)
                .ToList();
            if (targets.Count == 0) return;
            CrimsonX.Services.SimpleLogger.Log(
                $"[Tunnel] ({hop.Group}) the tunnel engine exited; starting it again with the same config.");
            string startError = "";
            bool started = await Task.Run(() => CrimsonX.Services.TunnelEngine.EnsureTargetsStarted(
                _cfg, hop.Group, targets, "", "", token, out startError), token).ConfigureAwait(false);
            if (!started)
                CrimsonX.Services.SimpleLogger.Log($"[Tunnel] ({hop.Group}) the tunnel engine could not be started again: {startError}");
        }
        finally
        {
            _tunnelRecovering = false;
            _tunnelRecoveryLock.Release();
        }
    }

    private async Task<bool> AwaitGroupHopsAsync(IReadOnlyList<CrimsonX.Services.TunnelTarget> targets, CancellationToken token,
        int timeoutMs = 2500, bool firstTargetOnly = false)
    {
        var started = DateTime.UtcNow;
        while (!token.IsCancellationRequested && _state.IsConnected)
        {
            var pending = targets.Where(target => target != null && target.Port > 0).ToList();
            if (pending.Count == 0) return false;
            foreach (var target in pending)
            {
                var probe = await CrimsonX.Services.TunnelHopProbe
                    .ProbeAsync(target.Port, timeoutMs, token, firstTargetOnly: firstTargetOnly).ConfigureAwait(false);
                if (!probe.Ok) return false;
                CrimsonX.Services.SimpleLogger.Log(
                    $"[Tunnel] hop '{target.Parsed?.Label}' answers again through 127.0.0.1:{target.Port} after " +
                    $"{(int)(DateTime.UtcNow - started).TotalMilliseconds} ms");
            }
            return true;
        }
        return false;
    }

    internal void SetConnectVisualState(bool connecting)
    {
        Dispatcher.UIThread.Post(() =>
        {
            EnsureConnectBoxResources();
            CrimsonX.Pages.SettingsPage.Instance?.RefreshDummyXrayButton();
            if (connecting)
            {
                if (_connectText != null)
                {
                    _connectText.Text = CrimsonX.Localization.AppStrings.StatusConnecting;
                    _connectText.Opacity = 1;
                }
                if (_connectConnectedText != null) _connectConnectedText.Opacity = 0;
                _connectBox?.Classes.Remove("connected");
                SetSparklinesVisible(false);
                SetReadoutTilesGrown(false);
                SetConnectButtonProgress(ConnectProgress.Discovery);
                return;
            }
            if (_state.IsConnected)
            {
                if (_connectText != null) _connectText.Text = CrimsonX.Localization.AppStrings.StatusConnected;
                if (_connectConnectedText != null) _connectConnectedText.Text = CrimsonX.Localization.AppStrings.StatusConnected;
                if (_connectBox != null && !_connectBox.Classes.Contains("connected")) _connectBox.Classes.Add("connected");
                SetSparklinesVisible(true);
                SetReadoutTilesGrown(true);
            }
            SetConnectButtonProgress(ConnectProgress.Connected);
        });
    }

    private static bool ControllerIsListening(string controller, int timeoutMs, global::System.Diagnostics.Process? process = null)
    {
        if (string.IsNullOrWhiteSpace(controller)) return false;
        int colon = controller.LastIndexOf(':');
        if (colon < 0 || !int.TryParse(controller[(colon + 1)..], out int port) || port <= 0) return false;
        int deadline = Environment.TickCount + timeoutMs;
        while (Environment.TickCount < deadline)
        {
            if (process != null && HasExited(process)) return false;
            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                var connect = client.BeginConnect(System.Net.IPAddress.Loopback, port, null, null);
                if (connect.AsyncWaitHandle.WaitOne(200))
                {
                    client.EndConnect(connect);
                    return true;
                }
            }
            catch { }
            System.Threading.Thread.Sleep(100);
        }
        return false;
    }

    internal async Task<bool> StartOrRestartSingBoxVerifiedAsync(bool killRunning, int timeoutSeconds, CancellationToken ct = default, CrimsonX.Models.AppConfig? runtimeConfig = null)
    {
        try { await _singBoxRestartLock.WaitAsync(ct); }
        catch (OperationCanceledException) { return false; }
        var cfg = runtimeConfig ?? _cfg;
        bool chained = CrimsonX.Services.ExitNodeChain.ShouldChain(cfg);
        bool showConnecting = chained && killRunning;
        int? spawnedPid = null;
        try
        {
            _exitNodeDroppedOnRestart = false;
            CrimsonX.Services.ExitNodeChain.SetChainActive(false);
            int? previous = _sbPid;
            _sbPid = null;
            await CrimsonX.Services.ProcessService.KillVpnProcessAsync(previous);
            if (chained) await CrimsonX.Services.ExitNodeChain.WaitForProxyPortFreeAsync(2000);
            if (showConnecting) SetConnectVisualState(true);
            var ruleTunnels = await Task.Run(() =>
            {
                bool ok = CrimsonX.Services.AppRulesSingboxBuilder.EnsureRuleTunnels(cfg, ct, out string error);
                return (ok, error);
            }, ct);
            string ruleTunnelError = ruleTunnels.error;
            if (!ruleTunnels.ok)
            {
                CrimsonX.Services.SimpleLogger.Log($"[SingBox] Rule tunnels: {ruleTunnelError}");
                Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Services.TunnelFailureText.Friendly(ruleTunnelError), ToastKind.Error));
            }
            else
            {
                string rulesLayout = $"[Tunnel] engines: rules({CrimsonX.Services.TunnelEngine.Describe(CrimsonX.Services.TunnelEngine.GroupRules)})";
                CrimsonX.Services.SimpleLogger.LogFirst(rulesLayout, rulesLayout);
            }
            string controller = CrimsonX.Services.SingboxClashApi.ReallocateController();
            CrimsonX.Services.SimpleLogger.Log($"[SingBox] clash controller on {controller}.");
            bool tunInbound = string.Equals(cfg.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase);
            if (!chained)
            {
                const int maxTunAttempts = 3;
                for (int attempt = 1; attempt <= maxTunAttempts; attempt++)
                {
                    var outcome = await StartSingBoxTunInstanceAsync(cfg, ct);
                    if (outcome == TunAttemptResult.Started) return true;
                    if (outcome != TunAttemptResult.NameConflict || !tunInbound || attempt >= maxTunAttempts) return false;
                    CrimsonX.Services.TunProfile.NextInterfaceName();
                    CrimsonX.Services.SimpleLogger.Log($"[SingBox] retrying with TUN adapter name '{CrimsonX.Services.TunProfile.InterfaceName}'.");
                }
                return false;
            }
            await Task.Run(() => CrimsonX.Services.TunAdapterCleanup.RemoveOrphans(), ct);
            if (!await Task.Run(() => CrimsonX.Services.SingboxConfigWriter.Write(cfg, cfg.SbDir), ct)) return false;
            var process = await Task.Run(() => ProcessService.StartProcessDirect(GetAppPath(@"Data\sing_box\sing-box.exe"), "run -c config.json", cfg.SbDir), ct);
            if (process == null) return false;
            _sbPid = process.Id;
            spawnedPid = process.Id;
            try { await Task.Delay(350, ct); }
            catch (OperationCanceledException)
            {
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
                _sbPid = null;
                spawnedPid = null;
                return false;
            }
            if (await AwaitExitNodeEstablishedAsync(process, ct, timeoutSeconds))
            {
                CrimsonX.Services.ExitNodeChain.SetChainActive(true);
                if (tunInbound) WatchTunEngineExit(process);
                return true;
            }
            if (ct.IsCancellationRequested)
            {
                CrimsonX.Services.SimpleLogger.Log("[SingBox] The start was cancelled; the half-started instance is being killed.");
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
                _sbPid = null;
                spawnedPid = null;
                return false;
            }
            if (CrimsonX.Services.Proton.ProtonExitSource.IsSelected(cfg))
            {
                CrimsonX.Services.SimpleLogger.Log("[Proton] the exit chain did not come up; refreshing the guest profile and retrying once.");
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
                _sbPid = null;
                spawnedPid = null;
                await CrimsonX.Services.ExitNodeChain.WaitForProxyPortFreeAsync(2000);
                if (await CrimsonX.Services.Proton.ProtonExitSource.RecoverGuestAsync(cfg, ct).ConfigureAwait(false)
                    && await RetryProtonExitChainAsync(cfg, timeoutSeconds, ct).ConfigureAwait(false))
                {
                    CrimsonX.Services.ExitNodeChain.SetChainActive(true);
                    return true;
                }
                if (ct.IsCancellationRequested) return false;
            }
            if (!string.Equals(cfg.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase))
            {
                CrimsonX.Services.SimpleLogger.Log("[ExitNode] The chain did not come up; the proxy stays on xray.");
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
                _sbPid = null;
                spawnedPid = null;
                CrimsonX.Services.ExitNodeChain.SetChainActive(false);
                Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastExitNodeFailed, ToastKind.Error));
                return false;
            }
            CrimsonX.Services.SimpleLogger.Log("[ExitNode] Falling back to the entry nodes only.");
            try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
            _sbPid = null;
            spawnedPid = null;
            if (chained) await CrimsonX.Services.ExitNodeChain.WaitForProxyPortFreeAsync(2000);
            CrimsonX.Services.SingboxClashApi.ReallocateController();
            await Task.Run(() => CrimsonX.Services.TunAdapterCleanup.RemoveOrphans(), ct);
            if (!await Task.Run(() => CrimsonX.Services.SingboxConfigWriter.Write(cfg, cfg.SbDir, skipExitNode: true))) return false;
            var retry = await Task.Run(() => ProcessService.StartProcessDirect(GetAppPath(@"Data\sing_box\sing-box.exe"), "run -c config.json", cfg.SbDir));
            if (retry == null) return false;
            _sbPid = retry.Id;
            spawnedPid = retry.Id;
            try { await Task.Delay(350, ct); }
            catch (OperationCanceledException)
            {
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(retry.Id); } catch { }
                _sbPid = null;
                spawnedPid = null;
                return false;
            }
            if (HasExited(retry))
            {
                CrimsonX.Services.SimpleLogger.Log(
                    $"[ExitNode] the entry-only instance exited right after start (code {ExitCodeOf(retry)}); see the [sing-box.exe] lines above.");
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(retry.Id); } catch { }
                _sbPid = null;
                spawnedPid = null;
                return false;
            }
            bool retryControllerReady = await Task.Run(() =>
                ControllerIsListening(CrimsonX.Services.SingboxClashApi.Controller, 12000, retry), ct);
            if (!retryControllerReady && HasExited(retry))
            {
                CrimsonX.Services.SimpleLogger.Log(
                    $"[ExitNode] the entry-only instance exited before its clash controller answered (code {ExitCodeOf(retry)}); see the [sing-box.exe] lines above.");
                _sbPid = null;
                spawnedPid = null;
                return false;
            }
            _exitNodeDroppedOnRestart = true;
            CrimsonX.Services.SimpleLogger.Log(
                $"[ExitNode] The exit node was dropped; proxied traffic is back on xray 127.0.0.1:{CrimsonX.Services.ExitNodeChain.ActivePort}.");
            Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastExitNodeFailed, ToastKind.Error));
            if (tunInbound) WatchTunEngineExit(retry);
            return true;
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
            int? orphan = spawnedPid ?? _sbPid;
            if (orphan != null)
            {
                try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(orphan); } catch { }
                _sbPid = null;
            }
            return false;
        }
        finally
        {
            try { _singBoxRestartLock.Release(); } catch { }
            if (showConnecting && _state.IsConnected) SetConnectVisualState(false);
            Dispatcher.UIThread.Post(() =>
            {
                UpdateLocalPortUI();
                UpdateLanPortUI();
            });
        }
    }

    private enum TunAttemptResult
    {
        Started,
        Failed,
        NameConflict
    }

    private async Task<TunAttemptResult> StartSingBoxTunInstanceAsync(CrimsonX.Models.AppConfig cfg, CancellationToken ct)
    {
        var capture = new EngineErrorCapture();
        await Task.Run(() => CrimsonX.Services.TunAdapterCleanup.RemoveOrphans(), ct);
        if (!await Task.Run(() => CrimsonX.Services.SingboxConfigWriter.Write(cfg, cfg.SbDir), ct)) return TunAttemptResult.Failed;
        var process = await Task.Run(() => ProcessService.StartProcessDirect(
            GetAppPath(@"Data\sing_box\sing-box.exe"), "run -c config.json", cfg.SbDir, true, capture.Feed), ct);
        if (process == null) return TunAttemptResult.Failed;
        _sbPid = process.Id;
        try { await Task.Delay(350, ct); }
        catch (OperationCanceledException)
        {
            try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
            _sbPid = null;
            return TunAttemptResult.Failed;
        }
        if (HasExited(process))
            return await FailTunAttemptAsync(process, capture, "[SingBox] the instance exited right after start", ct);
        bool controllerReady = await Task.Run(() =>
            ControllerIsListening(CrimsonX.Services.SingboxClashApi.Controller, 12000, process), ct);
        bool tunInbound = string.Equals(cfg.LastXrayMode, "VPN Mode", StringComparison.OrdinalIgnoreCase);
        if (!controllerReady)
        {
            if (HasExited(process))
                return await FailTunAttemptAsync(process, capture, "[SingBox] the instance exited before its clash controller answered", ct);
            if (tunInbound && await ExitsWithinAsync(ct, process, TunStartupGraceMs))
                return await FailTunAttemptAsync(process, capture, "[SingBox] the instance exited while its TUN was still coming up", ct);
            CrimsonX.Services.SimpleLogger.Log(
                "[SingBox] the clash controller never answered, but sing-box is still running; keeping the instance and continuing without live statistics.");
        }
        CrimsonX.Services.SimpleLogger.Log($"[SingBox] started (pid={_sbPid}).");
        if (tunInbound) WatchTunEngineExit(process);
        return TunAttemptResult.Started;
    }

    private async Task<TunAttemptResult> FailTunAttemptAsync(global::System.Diagnostics.Process process, EngineErrorCapture capture, string reason, CancellationToken ct)
    {
        bool conflict = await WaitForTunNameConflictAsync(capture, ct);
        CrimsonX.Services.SimpleLogger.Log(conflict
            ? $"[SingBox] the TUN adapter name '{CrimsonX.Services.TunProfile.InterfaceName}' is held by a leftover adapter; the instance exited (code {ExitCodeOf(process)})."
            : $"{reason} (code {ExitCodeOf(process)}); see the [sing-box.exe] lines above.");
        try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
        _sbPid = null;
        return conflict ? TunAttemptResult.NameConflict : TunAttemptResult.Failed;
    }

    // ── Sing-box TUN Watch ──

    private sealed class EngineErrorCapture
    {
        private int _tunConflict;

        public void Feed(string line)
        {
            if (CrimsonX.Services.TunAdapterCleanup.IsTunNameConflict(line))
                System.Threading.Interlocked.Exchange(ref _tunConflict, 1);
        }

        public bool HasTunConflict => System.Threading.Volatile.Read(ref _tunConflict) != 0;
    }

    private static async Task<bool> WaitForTunNameConflictAsync(EngineErrorCapture capture, CancellationToken ct)
    {
        for (int i = 0; i < 6 && !capture.HasTunConflict; i++)
        {
            try { await Task.Delay(40, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        return capture.HasTunConflict;
    }

    private void WatchTunEngineExit(global::System.Diagnostics.Process process)
    {
        try
        {
            int pid = process.Id;
            process.EnableRaisingEvents = true;
            process.Exited += (s, e) =>
            {
                int code = ExitCodeOf(process);
                try { process.Dispose(); } catch { }
                if (_sbPid != pid) return;
                if (!_state.IsConnected && !_state.IsEngineRunning) return;
                CrimsonX.Services.SimpleLogger.Log($"[SingBox] the TUN engine exited (code {code}); the tunnel is down.");
                CrimsonX.Services.BackgroundTask.Run("sing-box exit", () =>
                {
                    StopAllEngines();
                    Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastTunEngineExited, ToastKind.Error));
                    return Task.CompletedTask;
                });
            };
        }
        catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
    }

    private async Task<bool> RetryProtonExitChainAsync(CrimsonX.Models.AppConfig cfg, int timeoutSeconds, CancellationToken ct)
    {
        await Task.Run(() => CrimsonX.Services.TunAdapterCleanup.RemoveOrphans(), ct);
        if (!await Task.Run(() => CrimsonX.Services.SingboxConfigWriter.Write(cfg, cfg.SbDir), ct)) return false;
        var process = await Task.Run(() => ProcessService.StartProcessDirect(GetAppPath(@"Data\sing_box\sing-box.exe"), "run -c config.json", cfg.SbDir), ct);
        if (process == null) return false;
        _sbPid = process.Id;
        try { await Task.Delay(350, ct); }
        catch (OperationCanceledException)
        {
            try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
            _sbPid = null;
            return false;
        }
        try
        {
            if (await AwaitExitNodeEstablishedAsync(process, ct, timeoutSeconds)) return true;
        }
        catch
        {
            try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
            _sbPid = null;
            return false;
        }
        try { await CrimsonX.Services.ProcessService.KillVpnProcessAsync(process.Id); } catch { }
        _sbPid = null;
        return false;
    }

    private async Task AwaitRuleTunnelsEstablishedAsync(CancellationToken ct)
    {
        var targets = await Task.Run(
            () => CrimsonX.Services.AppRulesSingboxBuilder.CollectTunnelTargets(_cfg), ct).ConfigureAwait(false);
        if (targets.Count == 0) return;
        var pending = new List<CrimsonX.Services.TunnelTarget>(targets);
        var missingSince = new Dictionary<CrimsonX.Services.TunnelTarget, DateTime>();
        var started = DateTime.UtcNow;
        var lastToast = started;
        bool reportedMissing = false;
        while (pending.Count > 0 && !ct.IsCancellationRequested)
        {
            foreach (var target in pending.ToList())
            {
                int? port = CrimsonX.Services.AppRulesSingboxBuilder.RuleTunnelPort(target);
                if (port == null)
                {
                    if (!missingSince.TryGetValue(target, out var since)) missingSince[target] = DateTime.UtcNow;
                    else if ((DateTime.UtcNow - since).TotalSeconds >= 8)
                    {
                        CrimsonX.Services.SimpleLogger.Log(
                            $"[AppRules] '{target.Parsed?.Label}' has no socks port; the rule tunnel is not running, so the apply stops waiting for it.");
                        if (!reportedMissing)
                        {
                            reportedMissing = true;
                            Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastRulesApplyFailed, ToastKind.Error));
                        }
                        pending.Remove(target);
                    }
                    continue;
                }
                missingSince.Remove(target);
                var probe = await CrimsonX.Services.TunnelHopProbe.ProbeAsync(port.Value, 4000, ct).ConfigureAwait(false);
                if (!probe.Ok) continue;
                CrimsonX.Services.SimpleLogger.Log(
                    $"[AppRules] established '{target.Parsed?.Label}' via 127.0.0.1:{port.Value} using {probe.Target} after " +
                    $"{(int)(DateTime.UtcNow - started).TotalMilliseconds} ms (hop reply in {probe.Ms} ms)");
                pending.Remove(target);
            }
            if (pending.Count == 0) break;
            if ((DateTime.UtcNow - lastToast).TotalSeconds >= 15)
            {
                lastToast = DateTime.UtcNow;
                Dispatcher.UIThread.Post(() => ShowToast(CrimsonX.Localization.AppStrings.ToastStillConnecting));
            }
            try { await Task.Delay(750, ct).ConfigureAwait(false); }
            catch { break; }
        }
    }

    internal async Task<bool> RestartSingBoxOnlyAsync()
    {
        if (_cfg.LastXrayMode != "VPN Mode" || !_state.IsConnected || _state.IsReconnecting) return false;
        _reapplyCts?.Dispose();
        _reapplyCts = new CancellationTokenSource();
        var ct = _reapplyCts.Token;
        _state.IsReconnecting = true;
        SetConnectVisualState(true);
        SetConnectButtonProgress(ConnectProgress.Discovery);
        try
        {
            if (!DummyXrayActive && CrimsonX.Services.ExitNodeChain.ShouldChain(_cfg))
                await PrepareExitNodeCredentialsAsync();
            var runtimeConfig = DummyXrayActive ? _cfg.CreateDummyRuntimeConfig() : null;
            bool ok = await StartOrRestartSingBoxVerifiedAsync(
                killRunning: true, RestartExitNodeTimeoutSeconds, ct, runtimeConfig);
            if (ok)
            {
                SetConnectButtonProgress(ConnectProgress.EngineStart);
                await AwaitRuleTunnelsEstablishedAsync(ct);
                if (ct.IsCancellationRequested) return false;
                CrimsonX.Services.SimpleLogger.Log($"[SingBox] Restarted with updated app rules (pid={_sbPid}).");
                CrimsonX.Services.UiEventBus.Instance.PublishRulesApplied();
            }
            else if (ct.IsCancellationRequested)
            {
                CrimsonX.Services.SimpleLogger.Log(
                    "[AppRules] The apply was interrupted by a disconnect; the rule changes stay pending.");
            }
            return ok;
        }
        finally
        {
            _state.IsReconnecting = false;
            if (_state.IsConnected) SetConnectVisualState(false);
        }
    }

    public void SmartRestartXray()
    {
        if (_cfg.LastXrayMode == "VPN Mode")
        {
            if (_state.IsConnected)
                ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
            else if (_state.IsEngineRunning)
                ShowToast(CrimsonX.Localization.AppStrings.ToastReconnectChanges);
            return;
        }
        if (_state.IsEngineRunning || _state.IsConnected)
        {
            DoRestartXray();
        }
    }

    private void DoRestartXray()
    {
        if (_xrayRestartTimer == null)
        {
            _xrayRestartTimer = new global::Avalonia.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _xrayRestartTimer.Tick += OnXrayRestartTick;
        }
        _xrayRestartTimer.Stop();
        _xrayRestartTimer.Start();
    }

    private async void OnXrayRestartTick(object? sender, EventArgs e)
    {
        try
        {
        _xrayRestartTimer?.Stop();
        if (_cfg.LastXrayMode != "VPN Mode")
            await RestartExitSingBoxForXrayAsync();
        await CrimsonX.Services.XrayPipelineManager.SwapOutboundsAsync(
            CrimsonX.Services.XrayPipelineManager.ActiveOutbounds, 
            _cfg, 
            _cfg.XrayDir,
            true);
        ApplySystemProxyForMode();
        if (_state.IsConnected)
        {
            await UpdateLanIpAsync();
            UpdateLanPortUI();
            UpdateLocalPortUI();
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                    if (_state.IsConnected)
                        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => StartGeoPing(warmUp: true));
                }
                catch { }
            });
        }
        }
        catch (Exception ex)
        {
            CrimsonX.Services.SimpleLogger.Log(ex);
        }
    }

    private async Task RestartExitSingBoxForXrayAsync()
    {
        if (CrimsonX.Services.Proton.ProtonExitSource.IsSelected(_cfg))
        {
            try { await CrimsonX.Services.Proton.ProtonExitSource.EnsureExitAsync(_cfg, System.Threading.CancellationToken.None); }
            catch (Exception ex) { CrimsonX.Services.SimpleLogger.Log(ex); }
        }
        if (CrimsonX.Services.ExitNodeChain.ShouldChain(_cfg))
        {
            await StartOrRestartSingBoxVerifiedAsync(
                killRunning: false,
                RestartExitNodeTimeoutSeconds);
            return;
        }
        int? previous = _sbPid;
        if (previous == null) return;
        _sbPid = null;
        await CrimsonX.Services.ProcessService.KillVpnProcessAsync(previous);
        CrimsonX.Services.ExitNodeChain.SetChainActive(false);
    }

    private CrimsonX.Dialogs.TrayWidget? _trayWidget;

    // ── System Tray Icon ──

    internal void InitTrayIcon()
    {
        using var iconStream = global::Avalonia.Platform.AssetLoader.Open(new Uri("avares://CrimsonX/Assets/CrimsonX.ico"));
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "CrimsonX",
            Icon = new System.Drawing.Icon(iconStream),
            Visible = true
        };
        _trayIcon.MouseClick += (s, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                Dispatcher.UIThread.InvokeAsync(() =>
                {
                    using var _busy = CrimsonX.Services.UiBusy.Scope("tray: restore window");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    WindowState = _restoreState;
                    Show();
                    Activate();
                    CrimsonX.Controls.AnimatedBackground.Instance?.SetFocusState(true);
                    SetGraphAnimationPaused(false);
                    sw.Stop();
                    if (sw.ElapsedMilliseconds > 150)
                        CrimsonX.Services.SimpleLogger.Log($"[UI] restoring the window from the tray took {sw.ElapsedMilliseconds} ms (state {_restoreState})");
                });
            }
            else if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_trayWidget != null)
                    {
                        _trayWidget.Close();
                        _trayWidget = null;
                    }
                    else
                    {
                        _trayWidget = new CrimsonX.Dialogs.TrayWidget(this);
                        var pt = System.Windows.Forms.Cursor.Position;
                        int width = 220;
                        int height = 195;
                        _trayWidget.Position = new global::Avalonia.PixelPoint(pt.X - (width / 2), pt.Y - height - 10);
                        _trayWidget.Closed += (ws, we) => { _trayWidget = null; };
                        _trayWidget.Show();
                        _trayWidget.Activate();
                    }
                });
            }
        };
    }

    internal void DisposeTrayIcon()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Icon?.Dispose();
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
