using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What happens to an error nothing else caught. One that escaped a window procedure would end the
/// app there and then, losing every tab, so each procedure hands it here instead: it's reported
/// once, and the message gets the default handling, so a paint that failed doesn't come round
/// again and again.
/// </summary>
internal static unsafe class Unexpected
{
    private static bool _reported;

    /// <summary>
    /// Tells the user, the first time, that something went wrong and Lostek has carried on.
    /// </summary>
    /// <param name="error">What went wrong</param>
    public static void Report(Exception error)
    {
        if (_reported) return;
        _reported = true;

        string text = string.Format(Strings.ErrorUnexpected, error.GetType().Name, error.HResult);
        fixed (char* p = text)
        fixed (char* caption = "Lostek")
        {
            MessageBoxW(0, p, caption, MB_ICONERROR);
        }
    }
}
