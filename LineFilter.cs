namespace Lostek;

/// <summary>
/// What the filter pane lets through: the lines that match what's included, or every line when
/// nothing is, less those that match what's excluded.
/// </summary>
/// <param name="Include">What a line has to match; null to let any line through</param>
/// <param name="Exclude">What a line mustn't match; null to keep none out</param>
internal sealed record LineFilter(Matcher? Include, Matcher? Exclude)
{
    /// <summary>
    /// Makes a filter for one search: the lines that match it, or with <paramref name="exclude"/>,
    /// the lines that don't.
    /// </summary>
    /// <param name="matcher">The search</param>
    /// <param name="exclude">Let through the lines that don't match, rather than the ones that do</param>
    /// <returns>The filter</returns>
    public static LineFilter For(Matcher matcher, bool exclude) => exclude ? new(null, matcher) : new(matcher, null);

    /// <summary>
    /// Makes a filter from saved searches: the lines that match any that include, and none that
    /// exclude. One whose regex is broken is left out.
    /// </summary>
    /// <param name="searches">The searches</param>
    /// <returns>The filter; null if none of them can be used</returns>
    public static LineFilter? Combine(IEnumerable<SavedSearch> searches)
    {
        List<Matcher> include = [], exclude = [];
        foreach (var search in searches)
        {
            if (Matcher.Create(search.Pattern, search.Regex, search.MatchCase, out _, search.Name) is { } matcher) (search.Exclude ? exclude : include).Add(matcher);
        }

        if (include.Count == 0 && exclude.Count == 0) return null;
        return new LineFilter(include.Count == 0 ? null : Matcher.Any(include), exclude.Count == 0 ? null : Matcher.Any(exclude));
    }

    /// <summary>
    /// Says whether a chunk of whole lines, as raw bytes, certainly has none that pass, so it can be
    /// counted and skipped without decoding: true only when there's something to include and none
    /// of it can be there.
    /// </summary>
    public bool NoneCanPass(ReadOnlySpan<byte> bytes, TextEncoding encoding) => Include is { } include && !include.MightMatch(bytes, encoding);

    /// <summary>
    /// Says whether a line passes, decoding it only if its bytes can't settle it.
    /// </summary>
    /// <param name="bytes">The line's bytes, without its newline</param>
    /// <param name="encoding">The file's encoding</param>
    /// <param name="decode">Decodes the line</param>
    /// <returns>Whether it passes</returns>
    public bool Passes(ReadOnlySpan<byte> bytes, TextEncoding encoding, LineDecode decode)
    {
        if (NoneCanPass(bytes, encoding)) return false;

        bool mightBeExcluded = Exclude is { } exclude && exclude.MightMatch(bytes, encoding);
        if (Include is null && !mightBeExcluded) return true;

        var text = decode(bytes);
        return (Include is null || Include.IsIn(text)) && !(mightBeExcluded && Exclude!.KeepsOut(text));
    }

    /// <summary>
    /// Says whether a line, already decoded, passes.
    /// </summary>
    public bool Passes(ReadOnlySpan<char> line) => (Include is null || Include.IsIn(line)) && (Exclude is null || !Exclude.KeepsOut(line));
}

/// <summary>
/// Decodes a line's bytes into text.
/// </summary>
internal delegate ReadOnlySpan<char> LineDecode(ReadOnlySpan<byte> bytes);
