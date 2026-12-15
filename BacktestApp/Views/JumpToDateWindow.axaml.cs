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
        TimeOnly selectedTime)
    {
        if (lastDate < firstDate)
            throw new ArgumentOutOfRangeException(nameof(lastDate));
        if (selectedDate < firstDate || selectedDate > lastDate)
            selectedDate = firstDate;

        InitializeComponent();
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
        CloseWith(date.ToDateTime(time, DateTimeKind.Utc));
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
        => Close();
}
