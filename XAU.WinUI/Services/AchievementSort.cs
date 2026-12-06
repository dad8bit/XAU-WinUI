namespace XAU.WinUI.Services;

/// <summary>Column the achievements table is sorted by.</summary>
public enum AchievementSortColumn
{
    /// <summary>The order Xbox returned.</summary>
    None,
    Title,
    Rarity,
    Points,
    Unlock,
}

/// <summary>The values a row is sorted on.</summary>
public readonly record struct AchievementSortKey(
    string Name,
    double RarityPercent,
    int Points,
    bool IsUnlocked,
    DateTime? UnlockedAt);

/// <summary>
/// Sort rules for the achievements table. Pure logic (no WinUI types) so it can be unit tested.
/// Ties keep the order Xbox returned (LINQ ordering is stable).
/// </summary>
public static class AchievementSort
{
    /// <summary>
    /// Ascending means: title A→Z, rarest first, fewest points first, locked first
    /// (unlocked rows oldest unlock first). Descending is the reverse. Rows with no reported
    /// rarity always go last when sorting by rarity, in either direction.
    /// </summary>
    public static IEnumerable<T> Order<T>(IEnumerable<T> rows, Func<T, AchievementSortKey> key,
        AchievementSortColumn column, bool descending)
    {
        switch (column)
        {
            case AchievementSortColumn.Title:
                return descending
                    ? rows.OrderByDescending(r => key(r).Name, StringComparer.CurrentCultureIgnoreCase)
                    : rows.OrderBy(r => key(r).Name, StringComparer.CurrentCultureIgnoreCase);

            case AchievementSortColumn.Rarity:
                var withRarity = rows.OrderBy(r => double.IsNaN(key(r).RarityPercent) ? 1 : 0);
                return descending
                    ? withRarity.ThenByDescending(r => key(r).RarityPercent)
                    : withRarity.ThenBy(r => key(r).RarityPercent);

            case AchievementSortColumn.Points:
                return descending
                    ? rows.OrderByDescending(r => key(r).Points)
                    : rows.OrderBy(r => key(r).Points);

            case AchievementSortColumn.Unlock:
                // Locked = no date; unlocked rows by when they were unlocked.
                return descending
                    ? rows.OrderByDescending(r => key(r).IsUnlocked).ThenByDescending(r => key(r).UnlockedAt ?? DateTime.MinValue)
                    : rows.OrderBy(r => key(r).IsUnlocked).ThenBy(r => key(r).UnlockedAt ?? DateTime.MinValue);

            default:
                return rows;
        }
    }

    /// <summary>
    /// What a header click does: a new column starts with its natural direction
    /// (rarity: rarest first, points: most first, unlock: unlocked first, title: A→Z);
    /// clicking the same column again flips it, and a third click goes back to Xbox's order.
    /// </summary>
    public static (AchievementSortColumn Column, bool Descending) Toggle(
        AchievementSortColumn current, bool currentDescending, AchievementSortColumn clicked)
    {
        bool first = FirstDirectionIsDescending(clicked);
        if (current != clicked)
            return (clicked, first);
        if (currentDescending == first)
            return (clicked, !first);
        return (AchievementSortColumn.None, false);
    }

    private static bool FirstDirectionIsDescending(AchievementSortColumn column) =>
        column is AchievementSortColumn.Points or AchievementSortColumn.Unlock;
}
