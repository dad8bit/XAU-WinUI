using XAU.WinUI.Services;
using Xunit;

namespace XAU.WinUI.Tests;

public class AchievementSortTests
{
    private static readonly DateTime Jan = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Xbox order: A, B, C, D, E
    private static readonly AchievementSortKey[] Rows =
    {
        new("Bravo", 40.0, 10, true, Jan.AddDays(5)),
        new("alpha", 2.5, 50, false, null),
        new("Charlie", double.NaN, 5, false, null),
        new("Delta", 12.0, 10, true, Jan),
        new("Echo", 2.5, 100, false, null),
    };

    private static string[] Names(AchievementSortColumn column, bool descending) =>
        AchievementSort.Order(Rows, r => r, column, descending).Select(r => r.Name).ToArray();

    [Fact]
    public void None_keeps_xbox_order() =>
        Assert.Equal(new[] { "Bravo", "alpha", "Charlie", "Delta", "Echo" }, Names(AchievementSortColumn.None, false));

    [Fact]
    public void Title_is_case_insensitive() =>
        Assert.Equal(new[] { "alpha", "Bravo", "Charlie", "Delta", "Echo" }, Names(AchievementSortColumn.Title, false));

    [Fact]
    public void Rarity_ascending_is_rarest_first_ties_stable_missing_last() =>
        Assert.Equal(new[] { "alpha", "Echo", "Delta", "Bravo", "Charlie" }, Names(AchievementSortColumn.Rarity, false));

    [Fact]
    public void Rarity_descending_is_most_common_first_missing_still_last() =>
        Assert.Equal(new[] { "Bravo", "Delta", "alpha", "Echo", "Charlie" }, Names(AchievementSortColumn.Rarity, true));

    [Fact]
    public void Points_descending_ties_keep_xbox_order() =>
        Assert.Equal(new[] { "Echo", "alpha", "Bravo", "Delta", "Charlie" }, Names(AchievementSortColumn.Points, true));

    [Fact]
    public void Unlock_descending_is_newest_unlock_first_then_locked() =>
        Assert.Equal(new[] { "Bravo", "Delta", "alpha", "Charlie", "Echo" }, Names(AchievementSortColumn.Unlock, true));

    [Fact]
    public void Unlock_ascending_is_locked_first_then_oldest_unlock() =>
        Assert.Equal(new[] { "alpha", "Charlie", "Echo", "Delta", "Bravo" }, Names(AchievementSortColumn.Unlock, false));

    [Theory]
    [InlineData(AchievementSortColumn.Rarity, false)] // rarest first
    [InlineData(AchievementSortColumn.Title, false)]  // A -> Z
    [InlineData(AchievementSortColumn.Points, true)]  // most points first
    [InlineData(AchievementSortColumn.Unlock, true)]  // unlocked first
    public void Clicking_cycles_first_direction_then_flipped_then_off(AchievementSortColumn column, bool first)
    {
        var s1 = AchievementSort.Toggle(AchievementSortColumn.None, false, column);
        Assert.Equal((column, first), s1);
        var s2 = AchievementSort.Toggle(s1.Column, s1.Descending, column);
        Assert.Equal((column, !first), s2);
        var s3 = AchievementSort.Toggle(s2.Column, s2.Descending, column);
        Assert.Equal(AchievementSortColumn.None, s3.Column);
    }

    [Fact]
    public void Clicking_another_column_starts_it_fresh()
    {
        var s = AchievementSort.Toggle(AchievementSortColumn.Rarity, true, AchievementSortColumn.Points);
        Assert.Equal((AchievementSortColumn.Points, true), s);
    }
}
