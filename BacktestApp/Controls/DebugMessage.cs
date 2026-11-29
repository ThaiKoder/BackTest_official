using System.Diagnostics;



namespace BacktestApp.Controls;

internal static class DebugMessage
{
#if DEBUG
    private static bool _show = true;
#endif

    public static void Write(string message)
    {
#if DEBUG
        if (_show) Debug.WriteLine(">>>>>>>>>> " + message);
#endif
    }
}
