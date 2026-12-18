using BacktestApp.Windowing;

namespace BacktestApp.Views;

/// <summary>
/// Independent, modeless window of the Strategy Builder, opened from the toolbar of the main chart.
/// It hosts the <see cref="StrategyBuilderView"/> owned by the main window, so that closing the window
/// keeps the unsaved changes, their history and a run in progress, shown again on reopening; otherwise each
/// opening starts on a new construction. The view's commands go into the title bar, which is the only bar of the window.
/// </summary>
internal sealed partial class StrategyBuilderWindow : PopupWindow
{
    public StrategyBuilderWindow() => InitializeComponent();

    internal StrategyBuilderWindow(StrategyBuilderView view) : this()
    {
        View = view;
        view.StartFresh();
        ShowMinimizeButton = true;
        StretchTitleBarContent = true;
        TitleBarContent = view.DetachTopBar();
        Content = view;
        // The view outlives the window: it is handed back before the next opening.
        OnLifetimeEnded(() =>
        {
            TitleBarContent = null;
            Content = null;
            view.AttachTopBar();
        });
    }

    internal StrategyBuilderView? View { get; }
}
