/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CrimsonX.Controls
{
    public partial class AnimatedBackground : UserControl
    {
        public static AnimatedBackground? Instance { get; private set; }
        internal static void ClearInstance() => Instance = null;

        private const int DotWidth = 690;
        private const int DotHeight = 550;
        private const int DotSpacing = 22;
        private const int LegacyRngWidth = 2560;
        private int _dotPixelWidth = DotWidth;
        private int _dotPixelHeight = DotHeight;
        private int _dotGeneration;
        private DispatcherTimer? _dotResizeTimer;

                        private DispatcherTimer? _bgTimer;
        private bool _isPaused = false;
        private bool _isDisabled = false;
        private bool _isWindowFocused = true;

        private const double GlowFps = 18.0;

    // ── Glow State Control (Pause / Disable / Focus) ──

        public void ApplySettings(bool pauseGlows, bool disableGlows)
        {
            _isPaused = pauseGlows;
            _isDisabled = disableGlows;
            this.IsVisible = !_isDisabled;
            EvaluateTimer();
        }

        public void SetFocusState(bool isFocused)
        {
            _isWindowFocused = isFocused;
            EvaluateTimer();
        }

        private static TimeSpan IntervalFor(double fps) => TimeSpan.FromMilliseconds(1000.0 / fps);

                private void EvaluateTimer()
        {
            if (_bgTimer == null) return;
            bool shouldRun = !_isDisabled && !_isPaused && _isWindowFocused && this.IsEffectivelyVisible;
            if (shouldRun && !_bgTimer.IsEnabled)
            {
                if (_pauseStartTime.HasValue)
                {
                    _startTime += (DateTime.UtcNow - _pauseStartTime.Value);
                    _pauseStartTime = null;
                }
                _bgTimer.Start();
            }
            else if (!shouldRun && _bgTimer.IsEnabled)
            {
                _pauseStartTime = DateTime.UtcNow;
                _bgTimer.Stop();
            }
        }

        private DateTime _startTime;
        private DateTime? _pauseStartTime;

        private TranslateTransform? _b1Trans, _b2Trans, _b3Trans;
        private ScaleTransform?    _e1Scale, _e2Scale, _e3Scale;
        private Image?             _e1, _e2, _e3;
        private Color _glow1Color = Color.Parse("#2B6CB0");
        private Color _glow2Color = Color.Parse("#805AD5");
        private Color _glow3Color = Color.Parse("#E53E3E");

        private const double GlowDurationScale = 1.1;

        private const double D1 = 20.0 * GlowDurationScale;
        private static readonly (double x, double y)[] BKf1 = { (-150, 10), (50, -120), (-60, 120) };
        private static readonly (double sx, double sy, double op)[] EKf1 = { (1.4, 0.7, 0.6), (0.8, 1.2, 0.9), (1.2, 0.9, 0.7) };

        private const double D2 = 25.0 * GlowDurationScale;
        private static readonly (double x, double y)[] BKf2 = { (20, -150), (-120, 80), (140, -40) };
        private static readonly (double sx, double sy, double op)[] EKf2 = { (0.7, 1.4, 0.7), (1.3, 0.8, 1.0), (0.9, 1.1, 0.6) };

        private const double D3 = 18.0 * GlowDurationScale;
        private static readonly (double x, double y)[] BKf3 = { (150, 60), (-80, 130), (40, -130) };
        private static readonly (double sx, double sy, double op)[] EKf3 = { (1.3, 0.8, 0.6), (0.8, 1.3, 0.8), (1.2, 0.9, 0.7) };

        public AnimatedBackground()
        {
            Instance = this;
            InitializeComponent();
            GenerateDotMatrixOverlay(DotWidth, DotHeight);
            this.SizeChanged += DotOverlay_SizeChanged;
            _e1 = this.FindControl<Image>("e1");
            _e2 = this.FindControl<Image>("e2");
            _e3 = this.FindControl<Image>("e3");
            ApplyGlowBitmaps();
        }

        protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (this.FindControl<Border>("b1") is { } b1 &&
                b1.RenderTransform is TranslateTransform bt1) _b1Trans = bt1;
            if (this.FindControl<Border>("b2") is { } b2 &&
                b2.RenderTransform is TranslateTransform bt2) _b2Trans = bt2;
            if (this.FindControl<Border>("b3") is { } b3 &&
                b3.RenderTransform is TranslateTransform bt3) _b3Trans = bt3;
            if (_e1?.RenderTransform is ScaleTransform st1) _e1Scale = st1;
            if (_e2?.RenderTransform is ScaleTransform st2) _e2Scale = st2;
            if (_e3?.RenderTransform is ScaleTransform st3) _e3Scale = st3;
            _startTime = DateTime.UtcNow;
            _pauseStartTime = DateTime.UtcNow;
            if (_bgTimer != null)
            {
                _bgTimer.Stop();
                _bgTimer.Tick -= BgTimer_Tick;
                _bgTimer = null;
            }
            _bgTimer = new DispatcherTimer { Interval = IntervalFor(GlowFps) };
            _bgTimer.Tick += BgTimer_Tick;
                        EvaluateTimer();
        }

        protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _bgTimer?.Stop();
            _bgTimer = null;
            _dotResizeTimer?.Stop();
            _dotGeneration++;
        }

        private void ApplyGlowBitmaps()
        {
            SetGlowBitmap(_e1, _glow1Color);
            SetGlowBitmap(_e2, _glow2Color);
            SetGlowBitmap(_e3, _glow3Color);
        }

        private static void SetGlowBitmap(Image? image, Color color)
        {
            if (image == null) return;
            SwapBitmap(image, BuildGlowBitmap(color));
        }

        private static void SwapBitmap(Image? image, IImage? replacement)
        {
            if (image == null) return;
            var previous = image.Source;
            image.Source = replacement;
            if (!ReferenceEquals(previous, replacement) && previous is IDisposable disposable)
                Dispatcher.UIThread.Post(disposable.Dispose, DispatcherPriority.Background);
        }

        private static WriteableBitmap BuildGlowBitmap(Color color)
        {
            const int size = 512;
            var bitmap = new WriteableBitmap(
                new Avalonia.PixelSize(size, size),
                new Avalonia.Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            var pixels = new byte[size * size * 4];
            double radius = size / 2.0;
            for (int y = 0; y < size; y++)
            {
                double dy = y + 0.5 - radius;
                for (int x = 0; x < size; x++)
                {
                    double dx = x + 0.5 - radius;
                    double distance = Math.Sqrt(dx * dx + dy * dy) / radius;
                    if (distance >= 1.0) continue;
                    int alpha = (int)Math.Round((1.0 - distance) * color.A);
                    if (alpha <= 0) continue;
                    int offset = (y * size + x) * 4;
                    pixels[offset] = (byte)(color.B * alpha / 255);
                    pixels[offset + 1] = (byte)(color.G * alpha / 255);
                    pixels[offset + 2] = (byte)(color.R * alpha / 255);
                    pixels[offset + 3] = (byte)alpha;
                }
            }
            using (var framebuffer = bitmap.Lock())
            {
                int stride = size * 4;
                for (int y = 0; y < size; y++)
                    Marshal.Copy(pixels, y * stride, IntPtr.Add(framebuffer.Address, y * framebuffer.RowBytes), stride);
            }
            return bitmap;
        }

    // ── Glow Blob Animation ──

        private void BgTimer_Tick(object? sender, EventArgs e)
        {
            double elapsed = (DateTime.UtcNow - _startTime).TotalSeconds;
            if (_b1Trans != null && _e1Scale != null && _e1 != null)
                ApplyBlob(_b1Trans, _e1Scale, _e1, elapsed, D1, BKf1, EKf1);
            if (_b2Trans != null && _e2Scale != null && _e2 != null)
                ApplyBlob(_b2Trans, _e2Scale, _e2, elapsed, D2, BKf2, EKf2);
            if (_b3Trans != null && _e3Scale != null && _e3 != null)
                ApplyBlob(_b3Trans, _e3Scale, _e3, elapsed, D3, BKf3, EKf3);
        }

        private static void ApplyBlob(
            TranslateTransform trans, ScaleTransform scale, Image ellipse,
            double elapsed, double duration,
            (double x, double y)[] bKf,
            (double sx, double sy, double op)[] eKf)
        {
            double cycle = elapsed % (2.0 * duration);
            double t = cycle < duration ? cycle / duration : 1.0 - (cycle - duration) / duration;
            double tx, ty, sx, sy, op;
            if (t <= 0.5)
            {
                double tt = t / 0.5;
                tx = Lerp(bKf[0].x, bKf[1].x, tt);
                ty = Lerp(bKf[0].y, bKf[1].y, tt);
                sx = Lerp(eKf[0].sx, eKf[1].sx, tt);
                sy = Lerp(eKf[0].sy, eKf[1].sy, tt);
                op = Lerp(eKf[0].op, eKf[1].op, tt);
            }
            else
            {
                double tt = (t - 0.5) / 0.5;
                tx = Lerp(bKf[1].x, bKf[2].x, tt);
                ty = Lerp(bKf[1].y, bKf[2].y, tt);
                sx = Lerp(eKf[1].sx, eKf[2].sx, tt);
                sy = Lerp(eKf[1].sy, eKf[2].sy, tt);
                op = Lerp(eKf[1].op, eKf[2].op, tt);
            }
            trans.X         = tx;
            trans.Y         = ty;
            scale.ScaleX    = sx;
            scale.ScaleY    = sy;
            ellipse.Opacity = op;
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    // ── Theme Colour Update ──

        public void UpdateTheme(Color c1, Color c2, Color c3)
        {
            _glow1Color = c1;
            _glow2Color = c2;
            _glow3Color = c3;
            ApplyGlowBitmaps();
        }

    // ── Dot-Matrix Background Overlay ──

        private void DotOverlay_SizeChanged(object? sender, SizeChangedEventArgs e)
        {
            var size = Bounds.Size;
            if (size.Width <= 0 || size.Height <= 0) return;
            int width  = Math.Clamp((int)Math.Ceiling(size.Width), 320, 2560);
            int height = Math.Clamp((int)Math.Ceiling(size.Height), 240, 1440);
            bool significantlyDifferent = Math.Abs(width - _dotPixelWidth) > _dotPixelWidth * 0.08
                                       || Math.Abs(height - _dotPixelHeight) > _dotPixelHeight * 0.08;
            if (!significantlyDifferent) return;
            _dotPixelWidth  = width;
            _dotPixelHeight = height;
            if (_dotResizeTimer == null)
            {
                _dotResizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _dotResizeTimer.Tick += (s2, e2) =>
                {
                    _dotResizeTimer?.Stop();
                    GenerateDotMatrixOverlay(_dotPixelWidth, _dotPixelHeight);
                };
            }
            _dotResizeTimer.Stop();
            _dotResizeTimer.Start();
        }

        private void GenerateDotMatrixOverlay(int width, int height)
        {
            int generation = ++_dotGeneration;
            _ = Task.Run(() =>
            {
                var pixels = BuildDotPixels(width, height);
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _dotGeneration) return;
                    var bitmap = new WriteableBitmap(
                        new Avalonia.PixelSize(width, height),
                        new Avalonia.Vector(96, 96),
                        PixelFormat.Bgra8888,
                        AlphaFormat.Premul);
                    using (var fb = bitmap.Lock())
                    {
                        int stride = width * 4;
                        for (int y = 0; y < height; y++)
                        {
                            Marshal.Copy(pixels, y * stride, IntPtr.Add(fb.Address, y * fb.RowBytes), stride);
                        }
                    }
                    SwapBitmap(imgDotOverlay, bitmap);
                });
            });
        }

        private static byte[] BuildDotPixels(int width, int height)
        {
            var pixels = new byte[width * height * 4];
            var rnd = new Random();
            for (int y = 0; y < height; y += DotSpacing)
            {
                for (int x = 0; x < LegacyRngWidth; x += DotSpacing)
                {
                    if (rnd.NextDouble() < 0.20) continue;
                    byte alphaByte = (byte)((0.1 + rnd.NextDouble() * 0.5) * 255);
                    if (x + 2 >= width) continue;
                    for (int dy = 0; dy < 3; dy++)
                    {
                        int py = y + dy;
                        if (py >= height) continue;
                        int row = py * width * 4;
                        for (int dx = 0; dx < 3; dx++)
                        {
                            int px = x + dx;
                            if (px >= width) continue;
                            int offset = row + px * 4;
                            pixels[offset + 0] = 0;
                            pixels[offset + 1] = 0;
                            pixels[offset + 2] = 0;
                            pixels[offset + 3] = alphaByte;
                        }
                    }
                }
            }
            return pixels;
        }
    }
}
