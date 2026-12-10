using System.Runtime.CompilerServices;
using static Lostek.Native;

[assembly: DisableRuntimeMarshalling]

namespace Lostek;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        return MainWindow.Run(args);
    }
}
