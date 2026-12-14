namespace Lostek;

/// <summary>
/// The saved searches ticked in the filter pane. It holds on to the searches themselves, and finds
/// each one again when their file's been read again, so a tick stays with its search when it's
/// edited or moved, and goes when it's deleted.
/// </summary>
internal sealed class SearchTicks
{
    // The searches as they were when the ticks were last brought up to date with them, and while
    // it's waiting to see if any that are missing come back, those after them. Every ticked one is
    // among them.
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
        _known = [];
        _waiting = false;
    }

    /// <summary>
    /// Ticks a search picked from a menu, or unticks it if it was ticked. The file may have been
    /// read again while the menu was open, so it's looked for among the searches there are now.
    /// </summary>
    /// <param name="picked">Which of <paramref name="listed"/> was picked</param>
    /// <param name="listed">The searches the menu was made from</param>
    /// <param name="now">The searches there are now</param>
    /// <returns>False if it's gone, so there's nothing to tick</returns>
    public bool Toggle(int picked, SavedSearch[] listed, SavedSearch[] now)
    {
        if (Match(listed, now)[picked] is not { } search) return false;
        if (_ticked.RemoveAll(ticked => ReferenceEquals(ticked, search)) > 0) return true;

        if (!IsIn(_known, search)) _known = _waiting ? [.. _known, search] : now;
        _ticked.Add(search);
        return true;
    }

    /// <summary>
    /// Takes in searches that have been read again. Any ticked one that isn't there stays ticked
    /// until <see cref="Settle"/>: the file may be halfway through being saved.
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
        var found = Match(_known, now);
        List<SavedSearch> ticked = [], missing = [];
        for (int i = 0; i < found.Length; i++)
        {
            if (found[i] is null) missing.Add(_known[i]);
            if (Contains(_known[i]) && (found[i] ?? (settled ? null : _known[i])) is { } search) ticked.Add(search);
        }

        // Unticked ones that are missing are kept too while it waits, as it takes all of those with
        // a name to tell which is which when they're back.
        _waiting = !settled && missing.Exists(Contains);
        _known = _waiting ? [.. now, .. missing] : now;
        _ticked = ticked;
    }

    /// <summary>
    /// Finds searches again among ones that have since been read afresh. Each goes with one that's
    /// just the same if there is one. The rest may have been edited, so those left over on either
    /// side with the same name are paired up in order.
    /// </summary>
    /// <param name="before">The searches as they were</param>
    /// <param name="now">The searches as they are</param>
    /// <returns>What each of <paramref name="before"/> is now; null for one that's gone</returns>
    private static SavedSearch?[] Match(SavedSearch[] before, SavedSearch[] now)
    {
        var found = new SavedSearch?[before.Length];
        var left = now.ToList();
        for (int i = 0; i < before.Length; i++) found[i] = Take(left, before[i].Equals);
        for (int i = 0; i < before.Length; i++)
        {
            string name = before[i].Name;
            found[i] ??= Take(left, search => search.Name == name);
        }

        return found;
    }

    private static SavedSearch? Take(List<SavedSearch> searches, Predicate<SavedSearch> wanted)
    {
        int index = searches.FindIndex(wanted);
        if (index < 0) return null;

        var taken = searches[index];
        searches.RemoveAt(index);
        return taken;
    }

    private static bool IsIn(IEnumerable<SavedSearch> searches, SavedSearch search) => searches.Any(other => ReferenceEquals(other, search));
}
