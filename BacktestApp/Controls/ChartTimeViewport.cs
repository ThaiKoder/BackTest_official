using System;

namespace BacktestApp.Controls;

/// <summary>
/// Shared horizontal viewport used by aligned market-data charts.
/// </summary>
public sealed class ChartTimeViewport
{
    private double _centerTimeSec;
    private double _secondsPerPixel = 0.5;
    private TimeZoneInfo _timeZone = TimeZoneInfo.Utc;

    public event EventHandler? Changed;

    public double CenterTimeSec => _centerTimeSec;
    public double SecondsPerPixel => _secondsPerPixel;

    /// <summary>
    /// Zone in which the aligned charts show dates and hours. Market data stays in UTC: this only
    /// changes the display. UTC by default, the time of the data.
    /// </summary>
    public TimeZoneInfo TimeZone => _timeZone;

    public void SetTimeZone(TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (string.Equals(_timeZone.Id, timeZone.Id, StringComparison.Ordinal))
            return;
        _timeZone = timeZone;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Set(double centerTimeSec, double secondsPerPixel)
    {
        if (!double.IsFinite(centerTimeSec))
            throw new ArgumentOutOfRangeException(nameof(centerTimeSec));
        if (!double.IsFinite(secondsPerPixel) || secondsPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(secondsPerPixel));
        if (_centerTimeSec == centerTimeSec && _secondsPerPixel == secondsPerPixel)
            return;

        _centerTimeSec = centerTimeSec;
        _secondsPerPixel = secondsPerPixel;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetCenter(double centerTimeSec) =>
        Set(centerTimeSec, _secondsPerPixel);

    public void SetScale(double secondsPerPixel) =>
        Set(_centerTimeSec, secondsPerPixel);

    public void PanPixels(double horizontalPixels)
    {
        if (!double.IsFinite(horizontalPixels))
            throw new ArgumentOutOfRangeException(nameof(horizontalPixels));
        SetCenter(_centerTimeSec - horizontalPixels * _secondsPerPixel);
    }

    public void ZoomAt(
        double anchorX,
        double plotLeft,
        double plotWidth,
        double newSecondsPerPixel)
    {
        if (plotWidth <= 0 || !double.IsFinite(plotWidth))
            throw new ArgumentOutOfRangeException(nameof(plotWidth));
        if (!double.IsFinite(newSecondsPerPixel) || newSecondsPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(newSecondsPerPixel));

        double anchorOffset = anchorX - (plotLeft + plotWidth / 2);
        double anchorTime = _centerTimeSec + anchorOffset * _secondsPerPixel;
        double newCenter = anchorTime - anchorOffset * newSecondsPerPixel;
        Set(newCenter, newSecondsPerPixel);
    }
}
