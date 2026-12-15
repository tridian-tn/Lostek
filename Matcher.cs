using System.Text.RegularExpressions;

namespace Lostek;

/// <summary>
/// Finds what's being searched for within a line: plain text, or a regular expression.
/// </summary>
internal abstract class Matcher
{
    /// <summary>
    /// How long a regex gets on one line before it's taken as not matching, so a pattern that
    /// backtracks without end can't stall a search.
    /// </summary>
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Makes a matcher for what's been typed.
    /// </summary>
    /// <param name="pattern">The text or regex to look for</param>
    /// <param name="regex">Whether it's a regex</param>
    /// <param name="matchCase">Whether case has to match</param>
    /// <param name="error">Why a regex can't be used, in words; null otherwise</param>
    /// <param name="name">What to call it, such as a saved search's name; null for the pattern itself</param>
    /// <returns>The matcher, or null for an empty or broken pattern</returns>
    public static Matcher? Create(string pattern, bool regex, bool matchCase, out string? error, string? name = null)
    {
        error = null;
        if (pattern.Length == 0) return null;
        if (!regex) return new TextMatcher(pattern, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) { Pattern = pattern, Name = name ?? pattern };

        var options = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            return new RegexMatcher(new Regex(pattern, options, RegexTimeout)) { Pattern = pattern, Name = name ?? pattern };
        }
        catch (RegexParseException e)
        {
            error = Describe(e);
            return null;
        }
    }

    /// <summary>
    /// Makes a matcher that matches wherever any of several does, as for the filter pane's ticked
    /// saved searches.
    /// </summary>
    /// <param name="matchers">The matchers; one is handed back as it is</param>
    /// <returns>The matcher</returns>
    public static Matcher Any(IReadOnlyList<Matcher> matchers)
    {
        if (matchers.Count == 1) return matchers[0];

        string pattern = string.Join(" | ", matchers.Select(m => m.Pattern));
        return new AnyMatcher([.. matchers]) { Pattern = pattern, Name = pattern };
    }

    /// <summary>
    /// Says whether there's a match anywhere in a line.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <returns>Whether there's one</returns>
    public bool IsIn(ReadOnlySpan<char> line) => Next(line, 0, out _, out _);

    /// <summary>
    /// Says whether there's a match anywhere in a line, for keeping lines out. A regex that runs
    /// out of time on the line counts as matching, so a line it can't settle is kept out rather
    /// than let through.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <returns>Whether there's one, or might be</returns>
    public virtual bool KeepsOut(ReadOnlySpan<char> line) => IsIn(line);

    /// <summary>
    /// Says what's wrong with a regex, and where, in words.
    /// </summary>
    /// <param name="e">Why the regex couldn't be made</param>
    /// <returns>The error, such as "Unterminated bracket at character 5"</returns>
    public static string Describe(RegexParseException e)
    {
        // A translation can name each error as Regex<error>, such as RegexUnterminatedBracket;
        // otherwise its name is split into words, which is English.
        string what = Strings.ResourceManager.GetString("Regex" + e.Error, Strings.Culture) ?? Words(e.Error.ToString());
        return string.Format(Strings.RegexErrorAt, what, e.Offset);
    }

    /// <summary>
    /// Gets what was typed to make it.
    /// </summary>
    public string Pattern { get; private init; } = "";

    /// <summary>
    /// Gets what it's called: a saved search's name, or what was typed.
    /// </summary>
    public string Name { get; private init; } = "";

    /// <summary>
    /// Gets its regular expression; null for plain text, or for several matchers together.
    /// </summary>
    public virtual Regex? Regex => null;

    /// <summary>
    /// Gets the matchers it's made of, in order: itself, unless it's several together.
    /// </summary>
    public virtual IEnumerable<Matcher> Parts => [this];

    /// <summary>
    /// Finds the first match that starts at or after <paramref name="from"/>. Matches of nothing,
    /// which a regex like ^ or a* can make, are skipped: there'd be nothing to select, and a next
    /// match could never move past them.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <param name="from">Where to start looking</param>
    /// <param name="start">Where the match starts</param>
    /// <param name="length">How long it is</param>
    /// <returns>Whether there was one</returns>
    public abstract bool Next(ReadOnlySpan<char> line, int from, out int start, out int length);

    /// <summary>
    /// Says whether a chunk of the file's raw bytes could hold a match, so a search can skip
    /// decoding chunks that can't. It may say yes when there's none, but never no when there is one.
    /// </summary>
    /// <param name="bytes">Some whole lines of the file, as they are on disk</param>
    /// <param name="encoding">The file's encoding</param>
    /// <returns>False only if there's certainly no match in it</returns>
    public virtual bool MightMatch(ReadOnlySpan<byte> bytes, TextEncoding encoding) => true;

    /// <summary>
    /// Finds the last match that starts before <paramref name="before"/>.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <param name="before">Where the match has to start before</param>
    /// <param name="start">Where the match starts</param>
    /// <param name="length">How long it is</param>
    /// <returns>Whether there was one</returns>
    public bool Previous(ReadOnlySpan<char> line, int before, out int start, out int length)
    {
        start = length = 0;
        bool found = false;
        int from = 0;
        while (from < before && Next(line, from, out int s, out int l) && s < before)
        {
            // On past the whole match, as Next goes, so a regex doesn't stop inside one.
            (start, length, found) = (s, l, true);
            from = s + Math.Max(l, 1);
        }

        return found;
    }

    /// <summary>
    /// Turns a regex error's name, such as UnterminatedBracket, into words.
    /// </summary>
    private static string Words(string name)
    {
        var words = new System.Text.StringBuilder();
        foreach (char c in name)
        {
            if (char.IsUpper(c) && words.Length > 0) words.Append(' ').Append(char.ToLowerInvariant(c));
            else words.Append(c);
        }

        return words.ToString();
    }

    /// <summary>
    /// Matches wherever any of several matchers does: the earliest match, and the longest of
    /// those that start there.
    /// </summary>
    private sealed class AnyMatcher(Matcher[] matchers) : Matcher
    {
        public override IEnumerable<Matcher> Parts => matchers;

        public override bool MightMatch(ReadOnlySpan<byte> bytes, TextEncoding encoding)
        {
            foreach (var matcher in matchers)
            {
                if (matcher.MightMatch(bytes, encoding)) return true;
            }

            return false;
        }

        public override bool Next(ReadOnlySpan<char> line, int from, out int start, out int length)
        {
            start = length = 0;
            bool found = false;
            foreach (var matcher in matchers)
            {
                if (!matcher.Next(line, from, out int s, out int l)) continue;
                if (found && (s > start || (s == start && l <= length))) continue;
                (start, length, found) = (s, l, true);
            }

            return found;
        }

        public override bool KeepsOut(ReadOnlySpan<char> line)
        {
            foreach (var matcher in matchers)
            {
                if (matcher.KeepsOut(line)) return true;
            }

            return false;
        }
    }

    private sealed class TextMatcher(string text, StringComparison comparison) : Matcher
    {
        // The text as bytes, when it's plain ASCII: in a UTF-8 or ANSI file those are the bytes
        // it's stored as, so a raw byte search can rule a chunk out without decoding it.
        private readonly byte[]? _ascii = System.Text.Ascii.IsValid(text) ? System.Text.Encoding.ASCII.GetBytes(text) : null;

        public override bool MightMatch(ReadOnlySpan<byte> bytes, TextEncoding encoding)
        {
            if (_ascii is null || encoding != TextEncoding.Utf8) return true;
            if (comparison == StringComparison.Ordinal) return bytes.IndexOf(_ascii) >= 0;

            // Ignoring case: find each place the first letter appears, in either case, and compare from there.
            byte first = _ascii[0];
            byte lower = (byte)char.ToLowerInvariant((char)first), upper = (byte)char.ToUpperInvariant((char)first);
            int at = 0;
            while (at <= bytes.Length - _ascii.Length)
            {
                int found = bytes[at..].IndexOfAny(lower, upper);
                if (found < 0) return false;

                at += found;
                if (at + _ascii.Length <= bytes.Length && System.Text.Ascii.EqualsIgnoreCase(bytes.Slice(at, _ascii.Length), _ascii)) return true;
                at++;
            }

            return false;
        }

        public override bool Next(ReadOnlySpan<char> line, int from, out int start, out int length)
        {
            length = text.Length;
            start = from > line.Length ? -1 : line[from..].IndexOf(text, comparison);
            if (start < 0) return false;

            start += from;
            return true;
        }
    }

    private sealed class RegexMatcher(Regex regex) : Matcher
    {
        public override Regex? Regex => regex;

        public override bool Next(ReadOnlySpan<char> line, int from, out int start, out int length)
        {
            try
            {
                return Find(line, from, out start, out length);
            }
            catch (RegexMatchTimeoutException)
            {
                // Taken as no match on this line; the search carries on with the next.
                start = length = 0;
                return false;
            }
        }

        public override bool KeepsOut(ReadOnlySpan<char> line)
        {
            try
            {
                return Find(line, 0, out _, out _);
            }
            catch (RegexMatchTimeoutException)
            {
                return true;
            }
        }

        /// <summary>
        /// Finds the first match, of something rather than nothing, at or after a point.
        /// </summary>
        /// <exception cref="RegexMatchTimeoutException">The regex ran out of time on the line</exception>
        private bool Find(ReadOnlySpan<char> line, int from, out int start, out int length)
        {
            start = length = 0;
            if (from > line.Length) return false;

            foreach (var match in regex.EnumerateMatches(line, from))
            {
                if (match.Length == 0) continue;
                (start, length) = (match.Index, match.Length);
                return true;
            }

            return false;
        }
    }
}
