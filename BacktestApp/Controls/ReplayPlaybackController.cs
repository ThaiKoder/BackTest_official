using Avalonia.Threading;
using System;

namespace BacktestApp.Controls;

/// <summary>
/// Schedules repeated replay-next operations at a configurable number of
/// steps per second. It contains no market-data logic.
/// </summary>
internal sealed class ReplayPlaybackController : IDisposable
{
    private const double MinimumSpeed = 0.2;
    private const double MaximumSpeed = 100.0;

    private readonly Func<bool> _advance;
    private readonly DispatcherTimer _timer;

    public event EventHandler? StateChanged;

    public bool IsPlaying { get; private set; }
    public double Speed { get; private set; } = 1.0;
    public TimeSpan Interval => _timer.Interval;

    public ReplayPlaybackController(Func<bool> advance)
    {
        _advance = advance ?? throw new ArgumentNullException(nameof(advance));
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += Timer_Tick;
    }

    public void SetSpeed(double speed)
    {
        if (!double.IsFinite(speed) || speed < MinimumSpeed || speed > MaximumSpeed)
            throw new ArgumentOutOfRangeException(nameof(speed));

        Speed = speed;
        _timer.Interval = TimeSpan.FromSeconds(1.0 / speed);
    }

    public void Start()
    {
        if (IsPlaying)
            return;

        IsPlaying = true;
        _timer.Start();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        if (!IsPlaying)
            return;

        _timer.Stop();
        IsPlaying = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void AdvanceOnce()
    {
        if (!IsPlaying)
            return;

        if (!_advance())
            Pause();
    }

    private void Timer_Tick(object? sender, EventArgs e)
        => AdvanceOnce();

    public void Dispose()
    {
        Pause();
        _timer.Tick -= Timer_Tick;
    }
}
