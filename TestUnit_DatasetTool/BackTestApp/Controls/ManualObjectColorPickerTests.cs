using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace TestUnit_DatasetTool.BackTestApp.Controls;

/// <summary>
/// The "Custom…" colour entry of the manual drawing menu hosts a ColorView. The
/// control is only usable when the application loads its theme; without it the
/// flyout opens empty and drawings cannot be recoloured.
/// </summary>
public sealed class ManualObjectColorPickerTests
{
    [AvaloniaFact]
    public void Application_Theme_Provides_A_Template_For_The_Custom_Colour_Picker()
    {
        var view = new ColorView { Color = Colors.Red, IsAlphaVisible = false, Width = 280 };
        var window = new Window { Content = view, Width = 400, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.NotEmpty(view.GetVisualChildren());
            Assert.NotEmpty(view.GetVisualDescendants().OfType<ColorSpectrum>());
        }
        finally
        {
            window.Close();
        }
    }
}
