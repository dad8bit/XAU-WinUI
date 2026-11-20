using XAU.Util.Logging;

namespace XAU.WinUI.Services;

/// <summary>A game from the signed-in account's title history.</summary>
public sealed record GameChoice(string Name, string TitleId)
{
    public override string ToString() => Name;
}

/// <summary>
/// The signed-in account's played titles, fetched once per account and shared by every page
/// that offers a game picker.
/// </summary>
public sealed class GameLibrary
{
    public static GameLibrary Current { get; } = new();

    private List<GameChoice> _games = new();
    private string _loadedForXuid = string.Empty;
    private Task? _loading;

    private GameLibrary()
    {
    }

    public IReadOnlyList<GameChoice> Games => _games;

    /// <summary>Loads the list if the signed-in account changed since the last load.</summary>
    public Task EnsureLoadedAsync()
    {
        var session = Session.Current;
        if (!session.IsSignedIn)
            return Task.CompletedTask;
        if (_loadedForXuid == session.Xuid)
            return _loading ?? Task.CompletedTask;

        _loadedForXuid = session.Xuid;
        _loading = LoadAsync(session.Xuid);
        return _loading;
    }

    public IReadOnlyList<GameChoice> Filter(string query, int max = 12) =>
        string.IsNullOrWhiteSpace(query)
            ? Array.Empty<GameChoice>()
            : _games.Where(g => g.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                || g.TitleId.StartsWith(query, StringComparison.Ordinal))
                    .Take(max)
                    .ToList();

    public string? NameOf(string titleId) => _games.FirstOrDefault(g => g.TitleId == titleId)?.Name;

    private async Task LoadAsync(string xuid)
    {
        try
        {
            var list = await Session.Current.Api.GetGamesListAsync(xuid);
            if (xuid != _loadedForXuid)
                return; // account changed while loading
            _games = list?.Titles
                .Where(t => !string.IsNullOrWhiteSpace(t.TitleId) && !string.IsNullOrWhiteSpace(t.Name))
                .Select(t => new GameChoice(t.Name!, t.TitleId!))
                .DistinctBy(g => g.TitleId)
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList() ?? new List<GameChoice>();
        }
        catch (Exception ex)
        {
            if (xuid == _loadedForXuid)
                _loadedForXuid = string.Empty; // allow a retry next time
            DiagLog.Write($"[WINUI] games list failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
