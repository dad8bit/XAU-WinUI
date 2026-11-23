using XAU.Util.Logging;

namespace XAU.WinUI.Services;

/// <summary>A game offered in a picker: from the account's history, or the full catalog.</summary>
public sealed record GameChoice(string Name, string TitleId, bool FromCatalog = false)
{
    public override string ToString() => Name;

    /// <summary>The second line in the picker: the title ID, tagged when it's a catalog hit.</summary>
    public string Hint => FromCatalog ? $"{TitleId}  ·  catalog" : TitleId;
}

/// <summary>
/// The signed-in account's played titles, fetched once per account and shared by every page
/// that offers a game picker.
/// </summary>
public sealed class GameLibrary
{
    public static GameLibrary Current { get; } = new();

    private List<GameChoice> _games = new();
    private IReadOnlyList<Title> _titles = Array.Empty<Title>();
    private string _loadedForXuid = string.Empty;
    private Task? _loading;

    private GameLibrary()
    {
    }

    public IReadOnlyList<GameChoice> Games => _games;

    /// <summary>The full title objects from the last load (image, gamerscore, progress, devices).</summary>
    public IReadOnlyList<Title> Titles => _titles;

    /// <summary>Raised on the thread that finishes a load, after <see cref="Titles"/> is updated.</summary>
    public event EventHandler? Changed;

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

    /// <summary>Re-fetches the signed-in account's games even if they're already loaded.</summary>
    public Task ReloadAsync()
    {
        var session = Session.Current;
        if (!session.IsSignedIn)
            return Task.CompletedTask;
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
            var titles = list?.Titles
                .Where(t => !string.IsNullOrWhiteSpace(t.TitleId) && !string.IsNullOrWhiteSpace(t.Name))
                .ToList() ?? new List<Title>();
            _titles = titles;
            _games = titles
                .Select(t => new GameChoice(t.Name!, t.TitleId!))
                .DistinctBy(g => g.TitleId)
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            if (xuid == _loadedForXuid)
                _loadedForXuid = string.Empty; // allow a retry next time
            DiagLog.Write($"[WINUI] games list failed: {ex.GetType().Name}: {ex.Message}");
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
