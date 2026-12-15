using Avalonia.Controls;
using BacktestApp.Windowing;
using DatasetTool;
using System.IO;

namespace BacktestApp.Views;

public partial class TimeframeConversionWindow : PopupWindow
{
    public TimeframeConversionWindow()
        : this(Path.Combine("data", "bin"), "1m", CandleIntervalSpec.Create(60))
    {
    }

    internal TimeframeConversionWindow(
        string sourceDirectory,
        string activeTimeframeSlug = "1m",
        CandleIntervalSpec? sourceInterval = null)
    {
        InitializeComponent();
        TimeframeManager.Configure(
            sourceDirectory,
            activeTimeframeSlug,
            sourceInterval);
        TimeframeManager.CloseRequested += (_, _) => Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!TimeframeManager.TryCloseOrCancel())
            e.Cancel = true;

        base.OnClosing(e);
    }
}
