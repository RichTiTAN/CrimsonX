/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace CrimsonX.Controls;

public sealed class SlideFadeTransition : IPageTransition
{
    private static readonly Easing Linear = new LinearEasing();

    private TimeSpan _duration = TimeSpan.FromSeconds(0.16);
    private double _offset = 10d;
    private bool _sequential;
    private Easing? _fadeInEasing;
    private Easing? _fadeOutEasing;
    private Animation? _enter;
    private Animation? _leave;

    public TimeSpan Duration
    {
        get => _duration;
        set
        {
            _duration = value;
            _enter = null;
            _leave = null;
        }
    }

    public double Offset
    {
        get => _offset;
        set
        {
            _offset = value;
            _enter = null;
            _leave = null;
        }
    }

    public bool Sequential
    {
        get => _sequential;
        set => _sequential = value;
    }

    public TimeSpan TotalDuration => _sequential ? TimeSpan.FromTicks(_duration.Ticks * 2) : _duration;

    public Easing? FadeInEasing
    {
        get => _fadeInEasing;
        set
        {
            _fadeInEasing = value;
            _enter = null;
        }
    }

    public Easing? FadeOutEasing
    {
        get => _fadeOutEasing;
        set
        {
            _fadeOutEasing = value;
            _leave = null;
        }
    }

    public Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
        => Run(from, to, cancellationToken);

    private async Task Run(Visual? from, Visual? to, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return;
        if (to != null)
        {
            to.SetCurrentValue(Visual.OpacityProperty, 0d);
            to.IsVisible = true;
        }
        try
        {
            if (to != null) await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            if (cancellationToken.IsCancellationRequested) return;
            Task enter = Task.CompletedTask;
            if (!_sequential && to != null) enter = Enter().RunAsync(to, cancellationToken);
            if (from != null)
            {
                await Leave().RunAsync(from, cancellationToken);
                if (!cancellationToken.IsCancellationRequested) from.IsVisible = false;
            }
            if (_sequential && to != null && !cancellationToken.IsCancellationRequested)
                await Enter().RunAsync(to, cancellationToken);
            else
                await enter;
        }
        finally
        {
            to?.ClearValue(Visual.OpacityProperty);
        }
    }

    private Animation Enter() => _enter ??= Build(0d, 1d, _offset, 0d, _fadeInEasing);

    private Animation Leave() => _leave ??= Build(1d, 0d, 0d, -_offset, _fadeOutEasing);

    private Animation Build(double fromOpacity, double toOpacity, double fromY, double toY, Easing? easing) => new()
    {
        Duration = _duration,
        Easing = easing ?? Linear,
        FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame
            {
                Cue = new Cue(0d),
                Setters =
                {
                    new Setter(Visual.OpacityProperty, fromOpacity),
                    new Setter(TranslateTransform.YProperty, fromY)
                }
            },
            new KeyFrame
            {
                Cue = new Cue(1d),
                Setters =
                {
                    new Setter(Visual.OpacityProperty, toOpacity),
                    new Setter(TranslateTransform.YProperty, toY)
                }
            }
        }
    };
}
