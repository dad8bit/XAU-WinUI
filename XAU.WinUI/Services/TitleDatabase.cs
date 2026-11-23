using System.Net.Http;
using Microsoft.Data.Sqlite;
using XAU.Util.Logging;

namespace XAU.WinUI.Services;

/// <summary>One row from the Xbox games catalog.</summary>
public sealed record CatalogGame(string Title, string TitleId, bool IsTitleBased);

/// <summary>
/// The full Xbox games catalog (Documents\XAU\TitleSearch\xbox_games.db), shared with the WPF
/// app. It's a SQLite file published on GitHub; this downloads it when missing or out of date
/// (tracked by the GitHub blob SHA in xbox_games_sha.txt) and searches it by name. Lets the game
/// pickers offer titles you've never played, not just your own history.
/// </summary>
public sealed class TitleDatabase
{
    public static TitleDatabase Current { get; } = new();

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "XAU", "TitleSearch");

    private static string DbPath => Path.Combine(Folder, "xbox_games.db");
    private static string ShaPath => Path.Combine(Folder, "xbox_games_sha.txt");

    private readonly SemaphoreSlim _updateGate = new(1, 1);
    private Task<bool>? _update;

    private TitleDatabase()
    {
    }

    public bool IsAvailable => File.Exists(DbPath);

    /// <summary>
    /// Downloads the catalog if it's missing or the published SHA changed. Runs at most once per
    /// session unless <paramref name="force"/>; returns whether a usable database now exists.
    /// </summary>
    public Task<bool> EnsureUpdatedAsync(bool force = false)
    {
        if (!force && _update is not null)
            return _update;
        _update = UpdateAsync(force);
        return _update;
    }

    private async Task<bool> UpdateAsync(bool force)
    {
        await _updateGate.WaitAsync();
        try
        {
            string? remoteSha = null;
            try
            {
                var info = await new GithubRestApi().GetXboxGamesDatabaseInfoAsync();
                if (info is not null && !string.IsNullOrWhiteSpace(info.DownloadUrl))
                {
                    remoteSha = info.Sha;
                    if (force || !IsAvailable || !SameSha(remoteSha))
                        await DownloadAsync(info.DownloadUrl, info.Sha);
                }
            }
            catch (Exception ex)
            {
                // Offline or GitHub down: fall back to whatever is already on disk.
                DiagLog.Write($"[WINUI] title db update check failed: {ex.GetType().Name}: {ex.Message}");
            }
            return IsAvailable;
        }
        finally
        {
            _updateGate.Release();
        }
    }

    private static async Task DownloadAsync(string url, string sha)
    {
        Directory.CreateDirectory(Folder);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var bytes = await http.GetByteArrayAsync(url);

        // Write to a temp file first so an interrupted download can't corrupt a working database.
        string temp = DbPath + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes);
        File.Move(temp, DbPath, overwrite: true);
        try
        {
            await File.WriteAllTextAsync(ShaPath, sha);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] title db sha write failed: {ex.GetType().Name}");
        }
        DiagLog.Write($"[WINUI] downloaded Xbox games database ({bytes.Length / 1024} KB)");
    }

    private static bool SameSha(string? remoteSha)
    {
        try
        {
            return File.Exists(ShaPath)
                   && File.ReadAllText(ShaPath).Trim().Equals(remoteSha, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Searches the catalog by name (case-insensitive substring). Empty when unavailable.</summary>
    public IReadOnlyList<CatalogGame> Search(string query, int limit = 25)
    {
        if (string.IsNullOrWhiteSpace(query) || !IsAvailable)
            return Array.Empty<CatalogGame>();

        var results = new List<CatalogGame>();
        try
        {
            using var connection = new SqliteConnection($"Data Source={DbPath};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT title, titleId, isTitleBased
                FROM games
                WHERE title LIKE @q
                ORDER BY title COLLATE NOCASE
                LIMIT @limit
                """;
            command.Parameters.AddWithValue("@q", $"%{query.Trim()}%");
            command.Parameters.AddWithValue("@limit", limit);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string title = reader.GetString(0);
                string titleId = reader.GetString(1);
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(titleId))
                    results.Add(new CatalogGame(title, titleId, reader.GetInt32(2) == 1));
            }
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] title db search failed: {ex.GetType().Name}: {ex.Message}");
        }
        return results;
    }
}
