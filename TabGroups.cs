namespace Lostek;

/// <summary>
/// One thing the tab strip shows: a group's heading, or a tab.
/// </summary>
/// <param name="Tab">The tab's index, or -1 for a heading</param>
/// <param name="Group">The group the heading or tab is in; null for a tab in none</param>
internal readonly record struct StripItem(int Tab, string? Group)
{
    public bool IsHeading => Tab < 0;
}

/// <summary>
/// Named groups of tabs. A tab's in one group at most, and a group's tabs always sit next to each
/// other, so the strip can show them under one heading. Kept apart from the window so it can be
/// tested alone.
/// </summary>
internal static class TabGroups
{
    /// <summary>
    /// Gets whether two group names are the same group. Case doesn't count, so typing "myproject"
    /// adds a tab to MyProject rather than starting another.
    /// </summary>
    public static readonly StringComparer Names = StringComparer.CurrentCultureIgnoreCase;

    /// <summary>
    /// Lists the groups, in the order they're in along the strip.
    /// </summary>
    /// <param name="groups">Each tab's group, null for none</param>
    /// <returns>Each group once</returns>
    public static List<string> Distinct(IEnumerable<string?> groups) => groups.OfType<string>().Distinct(Names).ToList();

    /// <summary>
    /// Works out where a tab goes when it joins a group or leaves one, so every group's tabs stay
    /// together. Joining a group that has tabs puts it after them. Otherwise it stays where it is,
    /// unless that's in among the group it's leaving, in which case it goes after that group.
    /// </summary>
    /// <param name="groups">Each tab's group before the change, null for none</param>
    /// <param name="index">The tab that's changing</param>
    /// <param name="group">The group it's joining; null to leave its group</param>
    /// <returns>The tab's index once it's moved</returns>
    public static int Destination(IReadOnlyList<string?> groups, int index, string? group)
    {
        // Worked out in the list as it is without the tab, which is where it's inserted.
        var others = groups.Where((_, i) => i != index).ToList();
        if (group is not null && LastOf(others, group) is int last and >= 0) return last + 1;

        if (groups[index] is { } leaving)
        {
            int after = LastOf(others, leaving);
            if (after >= index) return after + 1;
        }

        return index;
    }

    /// <summary>
    /// Puts each group's tabs together, at the place of its first tab, keeping everything else in
    /// order. A session that's been edited by hand may have them apart.
    /// </summary>
    /// <param name="groups">Each tab's group, null for none</param>
    /// <returns>The tabs' indexes in their new order</returns>
    public static List<int> Gather(IReadOnlyList<string?> groups)
    {
        var order = new List<int>(groups.Count);
        var placed = new HashSet<string>(Names);
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i] is not { } group)
            {
                order.Add(i);
                continue;
            }

            if (!placed.Add(group)) continue;
            for (int j = i; j < groups.Count; j++)
            {
                if (groups[j] is { } other && Names.Equals(other, group)) order.Add(j);
            }
        }

        return order;
    }

    /// <summary>
    /// Lists what the strip shows: each group's heading before its tabs, and the tabs of a
    /// collapsed group left out.
    /// </summary>
    /// <param name="groups">Each tab's group, null for none, with each group's tabs together</param>
    /// <param name="collapsed">The groups that are collapsed</param>
    /// <returns>The headings and tabs, in order</returns>
    public static List<StripItem> Items(IReadOnlyList<string?> groups, IReadOnlySet<string> collapsed)
    {
        var items = new List<StripItem>(groups.Count);
        string? current = null;
        for (int i = 0; i < groups.Count; i++)
        {
            string? group = groups[i];
            if (group is not null && (current is null || !Names.Equals(current, group))) items.Add(new StripItem(-1, group));
            current = group;
            if (group is null || !collapsed.Contains(group)) items.Add(new StripItem(i, group));
        }

        return items;
    }

    /// <summary>
    /// Finds the tab to show once the one on show's closed: the nearest that isn't hidden in a
    /// collapsed group, searching outward from where the closed tab was, and the one after it
    /// where two are as near.
    /// </summary>
    /// <param name="hidden">Whether each tab left is hidden</param>
    /// <param name="removed">Where the closed tab was, which is the index of the tab that was after it</param>
    /// <returns>The tab; the nearest one at all if every tab's hidden, or -1 if there are none</returns>
    public static int NearestShown(IReadOnlyList<bool> hidden, int removed)
    {
        int count = hidden.Count;
        if (count == 0) return -1;

        for (int distance = 0; distance < count; distance++)
        {
            int after = removed + distance, before = removed - 1 - distance;
            if (after < count && !hidden[after]) return after;
            if (before >= 0 && before < count && !hidden[before]) return before;
        }

        return Math.Clamp(removed, 0, count - 1);
    }

    /// <summary>
    /// Puts a tab in a group, or takes it out of the one it's in, moving it so every group's tabs
    /// stay together. A group that's there already is joined by its name as it's written.
    /// </summary>
    /// <param name="tabs">The tabs, with each group's together, which this reorders</param>
    /// <param name="tab">The tab</param>
    /// <param name="group">The group, which is started if there isn't one by that name; null for none</param>
    /// <param name="groupOf">Gets a tab's group</param>
    /// <param name="setGroup">Sets a tab's group</param>
    /// <returns>Whether anything changed: false if the tab isn't in the list, or is in the group already</returns>
    public static bool Join<T>(List<T> tabs, T tab, string? group, Func<T, string?> groupOf, Action<T, string?> setGroup)
    {
        int index = tabs.IndexOf(tab);
        if (index < 0) return false;

        if (group is not null) group = Distinct(tabs.Select(groupOf)).Find(name => Names.Equals(name, group)) ?? group;
        if (groupOf(tab) == group) return false;

        int destination = Destination(tabs.Select(groupOf).ToList(), index, group);
        tabs.RemoveAt(index);
        tabs.Insert(destination, tab);
        setGroup(tab, group);
        return true;
    }

    /// <summary>
    /// Moves every tab in one group into another, after the other's own tabs and in the order they were in.
    /// </summary>
    /// <param name="tabs">The tabs, with each group's together, which this reorders</param>
    /// <param name="from">The group whose tabs move</param>
    /// <param name="into">The group they join</param>
    /// <param name="groupOf">Gets a tab's group</param>
    /// <param name="setGroup">Sets a tab's group</param>
    public static void Merge<T>(List<T> tabs, string from, string into, Func<T, string?> groupOf, Action<T, string?> setGroup)
    {
        var moving = tabs.Where(tab => groupOf(tab) is { } g && Names.Equals(g, from)).ToList();
        foreach (var tab in moving) Join(tabs, tab, into, groupOf, setGroup);
    }

    private static int LastOf(List<string?> groups, string group) => groups.FindLastIndex(g => g is not null && Names.Equals(g, group));
}
