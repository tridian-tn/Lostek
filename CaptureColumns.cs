using System.Globalization;
using System.Text.RegularExpressions;

namespace Lostek;

/// <summary>
/// The filter pane's capture-group columns: one for each group in the regular expressions a line
/// has to match, headed with the group's name, or its number when it hasn't got one. Groups with
/// the same name in several ticked searches share a column; groups without one don't, and are
/// headed with their search's name as well when there's more than one search with groups.
/// </summary>
/// <remarks>
/// Nothing's kept: a line's values are worked out from its text when they're wanted, so the
/// columns cost no memory however many lines the filter holds.
/// </remarks>
internal sealed class CaptureColumns
{
    /// <summary>
    /// Each regex with groups, in order, with its group numbers and the column each one goes in.
    /// </summary>
    private readonly (Regex Regex, int[] Groups, int[] Columns)[] _searches;

    private CaptureColumns(string[] names, (Regex, int[], int[])[] searches)
    {
        Names = names;
        _searches = searches;
    }

    /// <summary>
    /// Gets the columns' headings, in order.
    /// </summary>
    public string[] Names { get; }

    /// <summary>
    /// Works out the columns for what lines have to match.
    /// </summary>
    /// <param name="include">What a line has to match; null when nothing has to be</param>
    /// <returns>The columns; null if there are no groups to show</returns>
    public static CaptureColumns? For(Matcher? include)
    {
        if (include is null) return null;

        var withGroups = include.Parts.Where(part => part.Regex is { } regex && regex.GetGroupNumbers().Length > 1).ToArray();
        var names = new List<string>();
        var searches = new List<(Regex, int[], int[])>();
        foreach (var part in withGroups)
        {
            var regex = part.Regex!;
            int[] groups = [.. regex.GetGroupNumbers().Where(number => number != 0)];
            var columns = new int[groups.Length];
            for (int i = 0; i < groups.Length; i++)
            {
                string name = regex.GroupNameFromNumber(groups[i]);
                bool named = name != groups[i].ToString(CultureInfo.InvariantCulture);

                // A number means nothing outside its own search, so it isn't shared.
                int column = named ? names.IndexOf(name) : -1;
                if (column < 0)
                {
                    column = names.Count;
                    names.Add(named || withGroups.Length == 1 ? name : $"{part.Name} {name}");
                }

                columns[i] = column;
            }

            searches.Add((regex, groups, columns));
        }

        return names.Count == 0 ? null : new CaptureColumns([.. names], [.. searches]);
    }

    /// <summary>
    /// Gets a line's values: what each group caught in the first search with groups that matches
    /// it. A group that caught nothing, or isn't in that search, is empty.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <returns>A value for each column, in order</returns>
    public string[] ValuesIn(string line)
    {
        var values = new string[Names.Length];
        Array.Fill(values, "");
        foreach (var (regex, groups, columns) in _searches)
        {
            if (FirstMatch(regex, line) is not { } match) continue;

            for (int i = 0; i < groups.Length; i++)
            {
                var group = match.Groups[groups[i]];
                if (group.Success) values[columns[i]] = group.Value;
            }

            break;
        }

        return values;
    }

    /// <summary>
    /// Fits a value into a column: tabs and line breaks as spaces, and cut short with an ellipsis
    /// past the most it shows, without splitting a character made of two.
    /// </summary>
    /// <param name="value">What a group caught</param>
    /// <param name="most">The most characters to show, the ellipsis included</param>
    /// <returns>The value as it's shown</returns>
    public static string Fit(string value, int most)
    {
        value = value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        if (value.Length <= most) return value;

        int keep = Math.Max(0, most - 1);
        if (keep > 0 && char.IsHighSurrogate(value[keep - 1])) keep--;
        return string.Concat(value.AsSpan(0, keep), "\u2026");
    }

    /// <summary>
    /// Finds the first match in a line that isn't of nothing, as the filter itself does.
    /// </summary>
    /// <returns>The match; null if there's none, or the regex ran out of time</returns>
    private static Match? FirstMatch(Regex regex, string line)
    {
        try
        {
            var match = regex.Match(line);
            while (match.Success && match.Length == 0) match = match.NextMatch();
            return match.Success ? match : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }
}
