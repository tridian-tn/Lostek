namespace Lostek;

/// <summary>
/// The saved searches ticked in the filter pane. It holds on to the searches themselves, and finds
/// each one again when their file's been read again, so a tick stays with its search when it's
/// edited or moved, and goes when it's deleted.
/// </summary>
internal sealed class SearchTicks
{
    // The searches as they were when their file last settled, and which of those are ticked. They're
    // left alone by anything read before it settles again, which may be half a save.
    private SavedSearch[] _settled = [];
    private List<SavedSearch> _chosen = [];

    // The ticked ones as they are now, in the file's order, then any that are missing from it.
    private List<SavedSearch> _ticked = [];

    /// <summary>
    /// Gets how many are ticked.
    /// </summary>
    public int Count => _ticked.Count;

    /// <summary>
    /// Gets the ticked searches, in the file's order, then any that are missing from it.
    /// </summary>
    public IEnumerable<SavedSearch> Searches => _ticked;

    /// <summary>
    /// Says whether a search is ticked: that very one, not another just like it.
    /// </summary>
    public bool Contains(SavedSearch search) => IsIn(_ticked, search);

    /// <summary>
    /// Unticks them all.
    /// </summary>
    public void Clear()
    {
        _chosen.Clear();
        _ticked.Clear();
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
        if (_chosen.Count == 0) _settled = now;

        int index = Array.FindIndex(Match(_settled, now), found => ReferenceEquals(found, search));
        if (index >= 0) search = _settled[index];
        else _settled = [.. _settled, search];

        if (_chosen.RemoveAll(chosen => ReferenceEquals(chosen, search)) == 0) _chosen.Add(search);
        Follow(now);
        return true;
    }

    /// <summary>
    /// Takes in searches that have been read again. Any ticked one that isn't there stays ticked
    /// until <see cref="Settle"/>: the file may be halfway through being saved.
    /// </summary>
    /// <param name="now">The searches there are now</param>
    public void Follow(SavedSearch[] now)
    {
        var found = Match(_settled, now);
        List<SavedSearch> present = [], missing = [];
        for (int i = 0; i < found.Length; i++)
        {
            if (!IsIn(_chosen, _settled[i])) continue;
            if (found[i] is { } search) present.Add(search);
            else missing.Add(_settled[i]);
        }

        _ticked = [.. now.Where(search => IsIn(present, search)), .. missing];
    }

    /// <summary>
    /// Says whether these are the searches that were last taken as settled.
    /// </summary>
    public bool IsSettled(SavedSearch[] now) => ReferenceEquals(_settled, now);

    /// <summary>
    /// Takes the searches there are now as settled, and lets go of ticked ones that aren't there.
    /// </summary>
    /// <param name="now">The searches there are now</param>
    /// <returns>True if there were any to let go of</returns>
    public bool Settle(SavedSearch[] now)
    {
        Follow(now);
        int lost = _ticked.RemoveAll(ticked => !IsIn(now, ticked));
        _settled = now;
        _chosen = [.. _ticked];
        return lost > 0;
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
