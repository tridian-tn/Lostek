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
        FileNotFoundException => "It isn't there.",
        DirectoryNotFoundException => "Its folder isn't there.",
        UnauthorizedAccessException => "Access is denied.",
        PathTooLongException => "The path is too long.",
        ArgumentException or NotSupportedException => "That isn't a valid path.",
        IOException { HResult: SharingViolation or LockViolation } => "Another program has it open and won't share it.",
        IOException { HResult: DiskFull } => "The disk is full.",
        IOException { HResult: BadNetworkPath or NetworkNameDeleted } => "The network location can't be reached.",
        _ => $"Windows error 0x{error.HResult:X8}.",
    };
}
