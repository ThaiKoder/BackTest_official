namespace DatasetTool;

public readonly record struct CandleIntervalSpec(
    int Seconds,
    string Slug,
    string DisplayName)
{
    public const int MinimumSeconds = 1;
    public const int MaximumSeconds = 604_800;

    public static CandleIntervalSpec Create(int seconds)
    {
        if (seconds < MinimumSeconds || seconds > MaximumSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(seconds),
                seconds,
                $"Interval must be between {MinimumSeconds} and {MaximumSeconds} seconds.");
        }

        if (seconds % 86_400 == 0)
        {
            int days = seconds / 86_400;
            return new CandleIntervalSpec(
                seconds,
                $"{days}d",
                days == 1 ? "1 day" : $"{days} days");
        }

        if (seconds % 3_600 == 0)
        {
            int hours = seconds / 3_600;
            return new CandleIntervalSpec(
                seconds,
                $"{hours}h",
                hours == 1 ? "1 hour" : $"{hours} hours");
        }

        if (seconds % 60 == 0)
        {
            int minutes = seconds / 60;
            return new CandleIntervalSpec(
                seconds,
                $"{minutes}m",
                minutes == 1 ? "1 minute" : $"{minutes} minutes");
        }

        return new CandleIntervalSpec(
            seconds,
            $"{seconds}s",
            seconds == 1 ? "1 second" : $"{seconds} seconds");
    }

    public static bool TryParseSlug(string? slug, out CandleIntervalSpec interval)
    {
        interval = default;
        if (string.IsNullOrWhiteSpace(slug) || slug.Length < 2)
            return false;

        int multiplier = slug[^1] switch
        {
            's' => 1,
            'm' => 60,
            'h' => 3_600,
            'd' => 86_400,
            _ => 0
        };
        if (multiplier == 0 ||
            !int.TryParse(slug[..^1], out int value) ||
            value <= 0)
        {
            return false;
        }

        try
        {
            interval = Create(checked(value * multiplier));
            return string.Equals(interval.Slug, slug, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentOutOfRangeException or OverflowException)
        {
            return false;
        }
    }
}
