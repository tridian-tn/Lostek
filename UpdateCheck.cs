using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What a check for a newer release found.
/// </summary>
/// <param name="Latest">The newest version published, or null when there's none or it couldn't be found out</param>
/// <param name="ReleaseUrl">The release's page, or null</param>
/// <param name="Reached">Whether GitHub answered at all, so "no releases yet" can be told apart from being offline</param>
internal sealed record UpdateResult(Version? Latest, string? ReleaseUrl, bool Reached)
{
    /// <summary>
    /// Nothing was learned: offline, timed out, or an answer that couldn't be read.
    /// </summary>
    public static readonly UpdateResult Unknown = new(null, null, false);

    /// <summary>
    /// GitHub answered, but there's no published release to compare with.
    /// </summary>
    public static readonly UpdateResult NoReleases = new(null, null, true);

    /// <summary>
    /// Works out what to tell the user, and what to open if they say yes.
    /// </summary>
    /// <param name="running">The version that's running</param>
    /// <returns>The message, and the page to offer (null when there's nothing to offer)</returns>
    public UpdateAdvice Advise(Version running)
    {
        if (!Reached) return new($"Couldn't reach the update check. Lostek {Tag(running)} is what's running.", null);
        if (Latest is not { } latest) return new($"There are no Lostek releases yet. Lostek {Tag(running)} is what's running.", null);
        if (latest <= ThreeParts(running)) return new($"Lostek {Tag(running)} is the latest.", null);

        return new($"Lostek {Tag(latest)} is available. You have {Tag(running)}.\n\nOpen the release page?", ReleaseUrl ?? UpdateCheck.ReleasesPage);
    }

    /// <summary>
    /// Cuts a version to three parts, reading a missing one as zero. <see cref="Version"/> stores a
    /// missing part as -1, which sorts below a real zero, so without this v1.0.0.0 would count as
    /// newer than 1.0.0.
    /// </summary>
    /// <param name="version">The version to cut</param>
    /// <returns>The version with exactly three parts</returns>
    public static Version ThreeParts(Version version) => new(version.Major, Math.Max(version.Minor, 0), Math.Max(version.Build, 0));

    /// <summary>
    /// Writes a version the way a release tag is written: the number with a leading v.
    /// </summary>
    /// <param name="version">The version to write</param>
    /// <returns>The tag, such as v1.2.0</returns>
    public static string Tag(Version version) => "v" + ThreeParts(version).ToString(3);
}

/// <summary>
/// What to say about an update, and what to open if the user wants it.
/// </summary>
/// <param name="Message">The text to show</param>
/// <param name="OpenUrl">The page to offer, or null when there's nothing to offer</param>
internal sealed record UpdateAdvice(string Message, string? OpenUrl);

/// <summary>
/// Asks GitHub whether a newer Lostek has been published.
/// </summary>
/// <remarks>
/// Only when the user asks, and it sends nothing about them: a HEAD request for the project's
/// "latest release" page, which GitHub answers by redirecting to that release's tag. Reading the
/// redirect rather than the JSON API means no JSON parser and no HTTP stack in the exe, just
/// WinHTTP, which is already part of Windows.
/// </remarks>
internal static unsafe class UpdateCheck
{
    /// <summary>
    /// The project, as owner/name. Written once, because a rename that misses one copy leaves the
    /// check quietly failing, which reads as being offline.
    /// </summary>
    public const string Repository = "tridian-tn/Lostek";

    public const string ReleasesPage = $"https://github.com/{Repository}/releases";

    private const string LatestPath = $"/{Repository}/releases/latest";
    private const int TimeoutMilliseconds = 15_000;

    /// <summary>
    /// Gets the version this build was stamped with: the release tag for a release build, and the
    /// 0.0.0 placeholder for anything else.
    /// </summary>
    public static Version Running => UpdateResult.ThreeParts(typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>
    /// Asks GitHub for the latest release. Blocks, so it's for a background thread.
    /// </summary>
    /// <returns>What was found; never throws</returns>
    public static UpdateResult Fetch()
    {
        nint session = 0, connect = 0, request = 0;
        try
        {
            fixed (char* agent = "Lostek")
            fixed (char* host = "github.com")
            fixed (char* verb = "HEAD")
            fixed (char* path = LatestPath)
            {
                session = WinHttpOpen(agent, WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, null, null, 0);
                if (session == 0) return UpdateResult.Unknown;
                WinHttpSetTimeouts(session, TimeoutMilliseconds, TimeoutMilliseconds, TimeoutMilliseconds, TimeoutMilliseconds);

                connect = WinHttpConnect(session, host, 443, 0);
                if (connect == 0) return UpdateResult.Unknown;

                request = WinHttpOpenRequest(connect, verb, path, null, null, null, WINHTTP_FLAG_SECURE);
                if (request == 0) return UpdateResult.Unknown;

                // The redirect is the answer, so it mustn't be followed.
                uint disable = WINHTTP_DISABLE_REDIRECTS;
                WinHttpSetOption(request, WINHTTP_OPTION_DISABLE_FEATURE, &disable, sizeof(uint));

                if (WinHttpSendRequest(request, null, 0, null, 0, 0, 0) == 0) return UpdateResult.Unknown;
                if (WinHttpReceiveResponse(request, null) == 0) return UpdateResult.Unknown;
            }

            uint status = 0, length = sizeof(uint);
            if (WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, null, &status, &length, null) == 0)
            {
                return UpdateResult.Unknown;
            }

            const int capacity = 2048;
            char* location = stackalloc char[capacity];
            length = capacity * sizeof(char);
            string? redirect = WinHttpQueryHeaders(request, WINHTTP_QUERY_LOCATION, null, location, &length, null) != 0
                ? new string(location, 0, (int)(length / sizeof(char)))
                : null;

            return Interpret((int)status, redirect);
        }
        finally
        {
            if (request != 0) WinHttpCloseHandle(request);
            if (connect != 0) WinHttpCloseHandle(connect);
            if (session != 0) WinHttpCloseHandle(session);
        }
    }

    /// <summary>
    /// Reads GitHub's answer to a request for the latest release. A redirect to a tag's page names
    /// the release; a redirect to the releases list means there isn't one yet. Anything else,
    /// including a redirect anywhere outside this project (which is never opened), is unknown.
    /// </summary>
    /// <param name="status">The HTTP status code</param>
    /// <param name="location">The Location header, if there was one</param>
    /// <returns>What the answer says</returns>
    public static UpdateResult Interpret(int status, string? location)
    {
        if (status is not (301 or 302 or 303 or 307 or 308)) return UpdateResult.Unknown;
        if (!Uri.TryCreate(location, UriKind.Absolute, out var uri)) return UpdateResult.Unknown;
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" || !string.IsNullOrEmpty(uri.UserInfo)) return UpdateResult.Unknown;

        string path = uri.AbsolutePath.TrimEnd('/');
        string releases = $"/{Repository}/releases";
        if (path.Equals(releases, StringComparison.OrdinalIgnoreCase)) return UpdateResult.NoReleases;

        string tagPrefix = releases + "/tag/";
        if (!path.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase)) return UpdateResult.Unknown;

        var version = ParseVersion(Uri.UnescapeDataString(path[tagPrefix.Length..]));
        return version is null ? UpdateResult.Unknown : new UpdateResult(version, uri.AbsoluteUri, true);
    }

    /// <summary>
    /// Reads a release tag as a version. The leading v isn't part of the number, and a pre-release
    /// suffix (1.2.0-beta.1) is refused, because a build that can't be ordered against the running
    /// one shouldn't be recommended.
    /// </summary>
    /// <param name="tag">The tag, such as v1.2.0</param>
    /// <returns>The version, or null if the tag isn't a plain version</returns>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;

        string trimmed = tag.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V')) trimmed = trimmed[1..];
        if (trimmed.Contains('-') || !Version.TryParse(trimmed, out var version)) return null;

        return UpdateResult.ThreeParts(version);
    }
}
