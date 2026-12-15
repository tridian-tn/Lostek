using System.Globalization;

namespace Lostek;

/// <summary>
/// Writes the filter pane's lines to a file: either the lines as they are, or a tab-separated
/// table of line number, arrival time, what any capture groups caught and line, for a spreadsheet.
/// </summary>
internal static class FilterExport
{
    /// <summary>
    /// Writes lines, one after another, with Windows line endings.
    /// </summary>
    /// <param name="writer">Where to write them</param>
    /// <param name="hits">The lines, as the filter found them</param>
    /// <param name="lineText">Gets a line's text from where it starts</param>
    /// <param name="table">Write a header and a row per line, with its number, arrival time and capture
    /// groups' values, rather than just the lines</param>
    /// <param name="columns">The capture groups, for a table; null if there are none</param>
    /// <returns>How many lines were written</returns>
    public static int Write(TextWriter writer, IEnumerable<FilterHit> hits, Func<long, string> lineText, bool table, CaptureColumns? columns = null)
    {
        writer.NewLine = "\r\n";
        if (table)
        {
            writer.Write("Line\tArrived\t");
            foreach (string name in columns?.Names ?? []) writer.Write(name + "\t");
            writer.WriteLine("Text");
        }

        int count = 0;
        foreach (var hit in hits)
        {
            string text = lineText(hit.Offset);
            if (table)
            {
                writer.Write((hit.Line + 1).ToString(CultureInfo.InvariantCulture));
                writer.Write('\t');
                if (hit.Arrived != 0) writer.Write(new DateTime(hit.Arrived).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                writer.Write('\t');

                // A tab or line break in a value would start another cell or row.
                foreach (string value in columns?.ValuesIn(text) ?? []) writer.Write(value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\t");
            }

            writer.WriteLine(text);
            count++;
        }

        return count;
    }

    /// <summary>
    /// Suggests a file name for an export: the log's name and what was looked for, with anything
    /// that can't go in a file name taken out.
    /// </summary>
    /// <param name="logName">The log's file name</param>
    /// <param name="pattern">What was looked for</param>
    /// <param name="exclude">Whether the lines are the ones that don't match</param>
    /// <returns>The name, without an extension</returns>
    public static string SuggestedName(string logName, string pattern, bool exclude)
    {
        const int MostPatternChars = 40;
        var invalid = Path.GetInvalidFileNameChars();
        string safe = new string(pattern.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (safe.Length > MostPatternChars) safe = safe[..MostPatternChars].TrimEnd(' ', '.');
        return string.Format(exclude ? Strings.ExportNameExcluded : Strings.ExportName, Path.GetFileNameWithoutExtension(logName), safe);
    }
}
