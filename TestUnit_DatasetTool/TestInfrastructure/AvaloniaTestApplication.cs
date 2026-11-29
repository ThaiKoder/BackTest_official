using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BacktestApp;

[assembly: AvaloniaTestApplication(
    typeof(DatasetToolTest.TestInfrastructure.AvaloniaTestApplication))]

namespace DatasetToolTest.TestInfrastructure;

public static class AvaloniaTestApplication
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
