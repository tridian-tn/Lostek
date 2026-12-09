namespace Lostek.Tests;

internal static class TestPaths
{
    /// <summary>
    /// Finds the repository root by walking up from the test output to the folder holding the solution.
    /// </summary>
    /// <returns>The repository root</returns>
    public static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Lostek.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Couldn't find the repository root above the test output.");
    }
}
