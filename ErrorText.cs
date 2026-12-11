namespace Lostek;

/// <summary>
/// Plain descriptions of the errors Lostek shows. The exe is built without .NET's own error
/// messages to keep it small (UseSystemResourceKeys), so an exception's Message is a resource key
/// like IO_FileNotFound_FileName rather than a sentence.
/// </summary>
internal static class ErrorText
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);
    private const int DiskFull = unchecked((int)0x80070070);
    private const int BadNetworkPath = unchecked((int)0x80070035);
    private const int NetworkNameDeleted = unchecked((int)0x80070040);

    /// <summary>
    /// Describes what went wrong with a file, in words.
    /// </summary>
    /// <param name="error">The exception</param>
    /// <returns>A short description, such as "It isn't there."</returns>
    public static string Describe(Exception error) => error switch
    {
        FileNotFoundException => Strings.ErrorNotThere,
        DirectoryNotFoundException => Strings.ErrorFolderNotThere,
        UnauthorizedAccessException => Strings.ErrorAccessDenied,
        PathTooLongException => Strings.ErrorPathTooLong,
        ArgumentException or NotSupportedException => Strings.ErrorInvalidPath,
        IOException { HResult: SharingViolation or LockViolation } => Strings.ErrorSharing,
        IOException { HResult: DiskFull } => Strings.ErrorDiskFull,
        IOException { HResult: BadNetworkPath or NetworkNameDeleted } => Strings.ErrorNetwork,
        _ => string.Format(Strings.ErrorWindows, error.HResult),
    };
}
