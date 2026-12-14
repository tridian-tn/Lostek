namespace Lostek;

/// <summary>
/// The saved searches ticked in the filter pane. It holds on to the searches themselves, and finds
/// each one again when their file's been read again, so a tick stays with its search when it's
/// edited or moved, and goes when it's deleted.
/// </summary>
internal sealed class SearchTicks
{
    // The searches as they were when the ticks were last brought up to date with them. Every
    // ticked one is among them.
    private SavedSearch[] _known = [];
    private List<SavedSearch> _ticked = [];
    private bool _waiting;

    /// <summary>
    /// Gets how many are ticked.
    /// </summary>
    public int Count => _ticked.Count;

    /// <summary>
    /// Gets the ticked searches, in the file's order.
    /// </summary>
    public IEnumerable<SavedSearch> Searches => _known.Where(Contains);

    /// <summary>
    /// Says whether a search is ticked: that very one, not another just like it.
    /// </summary>
    public bool Contains(SavedSearch search) => IsIn(_ticked, search);

    /// <summary>
    /// Unticks them all.
    /// </summary>
    public void Clear()
    {
        _ticked.Clear();
        _waiting = false;
    }

    /// <summary>
    /// Ticks a search picked from a menu, or unticks it if it was ticked. The file may have been
    /// read again while the menu was open, so it's looked for among the searches there are now.
    /// </summary>
    /// <param name="picked">The search</param>
    /// <param name="listed">The searches the menu was made from</param>
    /// <param name="now">The searches there are now</param>
    /// <returns>False if it's gone, so there's nothing to tick</returns>
    public bool Toggle(SavedSearch picked, SavedSearch[] listed, SavedSearch[] now)
    {
        if (Find(picked, listed, now) is not { } search) return false;
        if (_ticked.RemoveAll(ticked => ReferenceEquals(ticked, search)) > 0) return true;

        if (!IsIn(_known, search)) _known = _waiting ? [.. _known, search] : now;
        _ticked.Add(search);
        return true;
    }

    /// <summary>
    /// Takes in searches that have been read again. If any ticked one isn't there, every tick's
    /// left as it was until <see cref="Settle"/>: the file may be halfway through being saved.
    /// </summary>
    /// <param name="now">The searches there are now</param>
    public void Follow(SavedSearch[] now) => Follow(now, settled: false);

    /// <summary>
    /// Lets go of ticked searches that weren't there when the file was last read, now that it's
    /// stayed the same for a while.
    /// </summary>
    /// <param name="now">The searches there are now</param>
    /// <returns>True if there were any</returns>
    public bool Settle(SavedSearch[] now)
    {
        if (!_waiting) return false;
        Follow(now, settled: true);
        return true;
    }

    private void Follow(SavedSearch[] now, bool settled)
    {
        var found = new List<SavedSearch>();
        foreach (var ticked in _ticked)
        {
            if (Find(ticked, _known, now) is { } search) found.Add(search);
        }

        _waiting = !settled && found.Count < _ticked.Count;
        if (_waiting) return;

        _ticked = found;
        _known = now;
    }

    /// <summary>
    /// Finds a search again among searches that have since been read afresh. Of those with its
    /// name, it's the one that searches for the same thing, or else it's been edited: the ones
    /// with no match on either side are paired up in order.
    /// </summary>
    /// <param name="search">The search, one of <paramref name="before"/></param>
    /// <param name="before">The searches as they were</param>
    /// <param name="now">The searches as they are</param>
    /// <returns>The search as it is now; null if it's gone</returns>
    private static SavedSearch? Find(SavedSearch search, SavedSearch[] before, SavedSearch[] now)
    {
        var left = now.Where(other => other.Name == search.Name).ToList();
        int edited = 0;
        int nth = -1;
        foreach (var old in before)
        {
            if (old.Name != search.Name) continue;

            int same = left.FindIndex(old.SameSearchAs);
            if (ReferenceEquals(old, search))
            {
                if (same >= 0) return left[same];
                nth = edited;
            }

            if (same >= 0) left.RemoveAt(same);
            else edited++;
        }

        return nth >= 0 && nth < left.Count ? left[nth] : null;
    }

    private static bool IsIn(IEnumerable<SavedSearch> searches, SavedSearch search) => searches.Any(other => ReferenceEquals(other, search));
}
