using System.Globalization;

namespace Lostek;

/// <summary>
/// The filter pane's lines in the order of one of its columns, kept in order as lines come and go.
/// </summary>
/// <remarks>
/// Only the lines are kept, not what they're sorted by: that's read again from the file when a new
/// line's put in its place, which takes a look at a few lines rather than memory for every one.
/// Numbers sort as numbers, before text. Lines with nothing in the column go last, whichever way
/// it's sorted, and lines that sort the same stay in the order they're in the file.
/// </remarks>
internal sealed class SortedRows
{
    private readonly Func<FilterHit, string>? _keyOf;
    private readonly bool _descending;
    private FilterHit[] _rows;

    /// <summary>
    /// Sorts some lines.
    /// </summary>
    /// <param name="hits">The lines, in any order</param>
    /// <param name="keyOf">Gets what a line's sorted by, for lines put in their place later; null to sort by line number</param>
    /// <param name="descending">Whether the biggest come first</param>
    /// <param name="firstKeyOf">Gets what the lines given here are sorted by, when that's read another
    /// way, as on another thread with a file handle of its own; null to use <paramref name="keyOf"/></param>
    /// <param name="cancel">Stops it part way through reading the lines</param>
    /// <exception cref="OperationCanceledException">It was stopped</exception>
    public SortedRows(FilterHit[] hits, Func<FilterHit, string>? keyOf, bool descending, Func<FilterHit, string>? firstKeyOf = null, CancellationToken cancel = default)
    {
        _keyOf = keyOf;
        _descending = descending;

        // What each line's sorted by is worked out once, here, and let go of afterwards.
        SortKey[]? keys = null;
        if (keyOf is not null)
        {
            var read = firstKeyOf ?? keyOf;
            keys = new SortKey[hits.Length];
            for (int i = 0; i < hits.Length; i++)
            {
                if (i % 256 == 0) cancel.ThrowIfCancellationRequested();
                keys[i] = new SortKey(read(hits[i]));
            }
        }

        int[] order = [.. Enumerable.Range(0, hits.Length)];
        Array.Sort(order, (x, y) => Compare(keys?[x], hits[x].Line, keys?[y], hits[y].Line));

        _rows = new FilterHit[Math.Max(16, hits.Length)];
        for (int i = 0; i < order.Length; i++) _rows[i] = hits[order[i]];
        Count = hits.Length;
    }

    /// <summary>
    /// Gets how many lines there are.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Gets whether they're sorted by something read from the file, rather than by line number.
    /// </summary>
    public bool ReadsKeys => _keyOf is not null;

    public FilterHit this[int index] => _rows[index];

    /// <summary>
    /// Copies some of the lines, in order.
    /// </summary>
    /// <param name="first">The first to copy</param>
    /// <param name="into">Where to copy them</param>
    /// <returns>How many were copied</returns>
    public int Copy(int first, Span<FilterHit> into)
    {
        int count = Math.Clamp(Count - first, 0, into.Length);
        _rows.AsSpan(first, count).CopyTo(into);
        return count;
    }

    /// <summary>
    /// Gets a run of the lines, in order.
    /// </summary>
    /// <param name="first">The first</param>
    /// <param name="last">The last; past the end means up to the end</param>
    /// <returns>The lines</returns>
    public FilterHit[] Slice(long first, long last)
    {
        long from = Math.Max(0, first), to = Math.Min(last, Count - 1);
        return to < from ? [] : _rows.AsSpan((int)from, (int)(to - from + 1)).ToArray();
    }

    /// <summary>
    /// Puts new lines in their places, moving the lines already there once rather than once for
    /// each new one.
    /// </summary>
    /// <param name="hits">The lines</param>
    /// <returns>Where each went, in order: before the line that was at that place, counted as the
    /// lines were before, or at the end if it's <see cref="Count"/> as it was</returns>
    public int[] Insert(FilterHit[] hits)
    {
        var keys = new SortKey?[hits.Length];
        var places = new int[hits.Length];
        for (int i = 0; i < hits.Length; i++)
        {
            keys[i] = _keyOf is null ? null : new SortKey(_keyOf(hits[i]));

            // After any it sorts the same as, so lines that tie stay in the order they came.
            int low = 0, high = Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                var other = _rows[middle];
                if (Compare(keys[i], hits[i].Line, _keyOf is null ? null : new SortKey(_keyOf(other)), other.Line) < 0) high = middle;
                else low = middle + 1;
            }

            places[i] = low;
        }

        // New lines going to the same place go in their own order.
        int[] order = [.. Enumerable.Range(0, hits.Length)];
        Array.Sort(order, (x, y) => places[x] != places[y] ? places[x].CompareTo(places[y]) : Compare(keys[x], hits[x].Line, keys[y], hits[y].Line));

        int total = Count + hits.Length;
        if (total > _rows.Length)
        {
            var bigger = new FilterHit[Math.Max(total, _rows.Length * 2)];
            Array.Copy(_rows, bigger, Count);
            _rows = bigger;
        }

        // From the end back, so each line already there moves once, straight to where it ends up.
        int old = Count - 1, write = total - 1;
        for (int n = order.Length - 1; n >= 0; n--)
        {
            int place = places[order[n]];
            while (old >= place) _rows[write--] = _rows[old--];
            _rows[write--] = hits[order[n]];
        }

        Count = total;
        return [.. order.Select(i => places[i])];
    }

    /// <summary>
    /// Takes out every line, as when the file's been replaced and they're all to be read afresh.
    /// </summary>
    public void Clear() => Count = 0;

    /// <summary>
    /// Takes out the lines before a line number, as the filter drops its earliest lines to make room.
    /// </summary>
    /// <param name="line">The earliest line to keep</param>
    /// <returns>Where the lines taken out were, in order, counted as they were before</returns>
    public int[] RemoveBefore(long line)
    {
        var removed = new List<int>();
        int kept = 0;
        for (int i = 0; i < Count; i++)
        {
            if (_rows[i].Line < line) removed.Add(i);
            else _rows[kept++] = _rows[i];
        }

        Count = kept;
        return [.. removed];
    }

    /// <summary>
    /// Finds where a line is.
    /// </summary>
    /// <param name="offset">Where the line starts in the file</param>
    /// <returns>Where it is; -1 if it isn't here</returns>
    public int IndexOf(long offset)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_rows[i].Offset == offset) return i;
        }

        return -1;
    }

    /// <summary>
    /// Orders two lines.
    /// </summary>
    /// <returns>Below 0 if the first comes first, above 0 if it comes second</returns>
    private int Compare(SortKey? a, long lineA, SortKey? b, long lineB)
    {
        if (a is not null && b is not null)
        {
            // Nothing comes last either way round.
            bool aEmpty = a.Text.Length == 0, bEmpty = b.Text.Length == 0;
            if (aEmpty != bEmpty) return aEmpty ? 1 : -1;

            int byKey = a.CompareTo(b);
            if (byKey != 0) return _descending ? -byKey : byKey;
            return lineA.CompareTo(lineB);
        }

        return _descending ? lineB.CompareTo(lineA) : lineA.CompareTo(lineB);
    }

    /// <summary>
    /// What a line's sorted by: the start of its text, and the number it is, if it's one.
    /// </summary>
    private sealed class SortKey
    {
        // Only so much of each is kept, so sorting by long lines doesn't hold all of them at once.
        // Lines that only differ further on stay in the order they're in the file.
        private const int MostChars = 128;

        private readonly double _number;

        // Whether it's a whole number, written out in full, so two too big for a double to tell
        // apart are told apart by their digits.
        private readonly bool _whole;

        public SortKey(string text)
        {
            Text = text.Length > MostChars ? text[..MostChars] : text;
            _number = double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : double.NaN;
            _whole = !double.IsNaN(_number) && IsWhole(Text);
        }

        public string Text { get; }

        /// <summary>
        /// Orders two keys: numbers as numbers and before text, and text ignoring case.
        /// </summary>
        public int CompareTo(SortKey other)
        {
            bool isNumber = !double.IsNaN(_number), otherIsNumber = !double.IsNaN(other._number);
            if (isNumber && otherIsNumber)
            {
                int byValue = _number.CompareTo(other._number);
                if (byValue != 0) return byValue;

                // The same as far as a double goes. Whole numbers are compared digit by digit, and
                // go after any that aren't, so the order's the same whichever two are compared.
                if (_whole != other._whole) return _whole ? 1 : -1;
                return _whole ? CompareWhole(Text, other.Text) : 0;
            }

            if (isNumber != otherIsNumber) return isNumber ? -1 : 1;

            int ignoringCase = string.Compare(Text, other.Text, StringComparison.OrdinalIgnoreCase);
            return ignoringCase != 0 ? ignoringCase : string.CompareOrdinal(Text, other.Text);
        }

        /// <summary>
        /// Says whether text is a whole number: digits, perhaps signed, perhaps with spaces round them.
        /// </summary>
        private static bool IsWhole(string text)
        {
            var digits = text.AsSpan().Trim();
            if (digits.Length > 0 && digits[0] is '-' or '+') digits = digits[1..];
            return digits.Length > 0 && !digits.ContainsAnyExceptInRange('0', '9');
        }

        /// <summary>
        /// Orders two whole numbers that are the same as doubles, and so have the same sign or are both 0.
        /// </summary>
        private static int CompareWhole(string a, string b)
        {
            var x = Digits(a, out bool negative);
            var y = Digits(b, out _);
            int bySize = x.Length != y.Length ? x.Length.CompareTo(y.Length) : x.SequenceCompareTo(y);
            return negative ? -bySize : bySize;
        }

        /// <summary>
        /// Gets a whole number's digits, without its sign or any leading zeros.
        /// </summary>
        private static ReadOnlySpan<char> Digits(string text, out bool negative)
        {
            var digits = text.AsSpan().Trim();
            negative = digits.Length > 0 && digits[0] == '-';
            if (digits.Length > 0 && digits[0] is '-' or '+') digits = digits[1..];
            return digits.TrimStart('0');
        }
    }
}
