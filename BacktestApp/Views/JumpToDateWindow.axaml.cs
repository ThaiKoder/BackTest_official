using Avalonia.Controls;
using Avalonia.Interactivity;
using BacktestApp.Windowing;
using System;

namespace BacktestApp.Views;

public partial class JumpToDateWindow : PopupWindow<DateTime?>
{
    public JumpToDateWindow()
        : this(
            DateOnly.FromDateTime(DateTime.UtcNow),
            DateOnly.FromDateTime(DateTime.UtcNow),
            DateOnly.FromDateTime(DateTime.UtcNow),
            TimeOnly.FromDateTime(DateTime.UtcNow))
    {
    }

    internal JumpToDateWindow(
        DateOnly firstDate,
        DateOnly lastDate,
        DateOnly selectedDate,
        TimeOnly selectedTime,
        string timeZoneName = "UTC")
    {
        if (lastDate < firstDate)
            throw new ArgumentOutOfRangeException(nameof(lastDate));
        if (selectedDate < firstDate || selectedDate > lastDate)
            selectedDate = firstDate;

        InitializeComponent();
        IntroText.Text = $"Choose a day and a {timeZoneName} time (the chart's time zone). " +
            "The chart moves only when data is available at or after that time.";
        TimeLabel.Text = $"TIME ({timeZoneName})";
        DateCalendar.DisplayDateStart = firstDate.ToDateTime(TimeOnly.MinValue);
        DateCalendar.DisplayDateEnd = lastDate.ToDateTime(TimeOnly.MinValue);
        DateCalendar.DisplayDate = selectedDate.ToDateTime(TimeOnly.MinValue);
        DateCalendar.SelectedDate = selectedDate.ToDateTime(TimeOnly.MinValue);
        JumpTimePicker.SelectedTime = selectedTime.ToTimeSpan();
        StatusText.Text = $"Available range: {firstDate:dd/MM/yyyy} – {lastDate:dd/MM/yyyy}";
    }

    private void Validate_Click(object? sender, RoutedEventArgs e)
    {
        if (!DateCalendar.SelectedDate.HasValue || !JumpTimePicker.SelectedTime.HasValue)
        {
            StatusText.Text = "Select a date and time before validating.";
            return;
        }

        DateOnly date = DateOnly.FromDateTime(DateCalendar.SelectedDate.Value);
        TimeOnly time = TimeOnly.FromTimeSpan(JumpTimePicker.SelectedTime.Value);
        // Wall-clock time in the chart's display zone; the caller converts it to UTC.
        CloseWith(date.ToDateTime(time, DateTimeKind.Unspecified));
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
        => Close();
}
