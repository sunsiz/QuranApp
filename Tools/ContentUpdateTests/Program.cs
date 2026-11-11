using QuranBlazor.Data;
using SQLite;
using QuranBlazor.Services;

if (args.Length != 1)
    throw new ArgumentException("Pass the path to the clean bundled database.");

var directory = Path.Combine(Path.GetTempPath(), $"quran-content-tests-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
var targetPath = Path.Combine(directory, "target.db");
var sourcePath = Path.Combine(directory, "source.db");
try
{
    File.Copy(args[0], targetPath);
    File.Copy(args[0], sourcePath);
    using (var source = new SQLiteConnection(sourcePath))
    {
        source.Execute("UPDATE Aya SET Text = 'updated translation', Comment = 'updated comment' WHERE SuraId = 1 AND AyaId = 1");
        source.Execute("UPDATE Sura SET Name = 'updated name' WHERE Id = 1");
    }

    using (var target = new SQLiteConnection(targetPath))
    {
        target.Execute("UPDATE Aya SET Text = 'old translation', IsFavorite = 1, HasNote = 1 WHERE SuraId = 1 AND AyaId = 1");
        target.Execute("INSERT INTO Note (SuraId, AyaId, Title, Content) VALUES (1, 1, 'title', 'private note')");
        target.Execute("INSERT INTO BookmarkCollection (Id, Name) VALUES (987, 'private collection')");
        target.Execute("INSERT INTO AyaBookmarkCollection (AyaId, CollectionId) VALUES ((SELECT Id FROM Aya WHERE SuraId = 1 AND AyaId = 1), 987)");
    }

    var connection = new SQLiteAsyncConnection(targetPath);
    await DatabaseContentUpdater.GetVersionAsync(connection);
    Check(await DatabaseContentUpdater.ApplyAsync(connection, sourcePath, "2026.11.11", 114, 6236), "update applied");
    var aya = await connection.Table<Aya>().FirstAsync(a => a.SuraId == 1 && a.AyaId == 1);
    Check(aya.Text == "updated translation" && aya.Comment == "updated comment", "translation updated");
    Check(aya.IsFavorite && aya.HasNote, "user flags preserved");
    Check((await connection.Table<Sura>().FirstAsync(s => s.Id == 1)).Name == "updated name", "sura updated");
    Check(await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Note WHERE Content = 'private note'") == 1, "note preserved");
    Check(await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM AyaBookmarkCollection WHERE CollectionId = 987") == 1, "collection membership preserved");
    var counts = await CollectionCountQueries.GetCountsAsync(connection);
    Check(counts.TryGetValue(987, out var count) && count == 1 && !counts.ContainsKey(988), "grouped counts include memberships and omit empty collections");
    await connection.ExecuteAsync("INSERT INTO AyaBookmarkCollection (AyaId, CollectionId) VALUES ((SELECT Id FROM Aya WHERE SuraId = 1 AND AyaId = 2), 987)");
    counts = await CollectionCountQueries.GetCountsAsync(connection);
    Check(counts[987] == 2, "grouped counts reflect membership changes");
    Check(await DatabaseContentUpdater.GetVersionAsync(connection) == "2026.11.11", "version persisted");
    Check(!await DatabaseContentUpdater.ApplyAsync(connection, sourcePath, "2025.1.1", 114, 6236), "older update skipped");

    try
    {
        await DatabaseContentUpdater.ApplyAsync(connection, sourcePath, "2027.1.1", 114, 6235);
        throw new Exception("Expected invalid update rejection.");
    }
    catch (InvalidDataException)
    {
        Check(await DatabaseContentUpdater.GetVersionAsync(connection) == "2026.11.11", "invalid update rejected without advancing version");
    }

    Preferences.Script = "Latin";
    TransliterationService.NotifyScriptChanged();
    var error = TransliterationService.ToLatinIfSelected("Янгиланиш файлини юклаб бўлмади (HTTP 404). Интернет алоқасини текширинг.");
    Check(!error.Any(c => c >= '\u0400' && c <= '\u04ff') && error.Contains("HTTP 404"), "Latin error preserves HTTP details");
    Preferences.Script = "Cyrillic";
    TransliterationService.NotifyScriptChanged();
    Check(TransliterationService.ToLatinIfSelected("Хатолик") == "Хатолик", "Cyrillic error preserved");

    using (var source = new SQLiteConnection(sourcePath))
        source.Execute("UPDATE Sura SET Name = 'should roll back' WHERE Id = 1");
    await connection.ExecuteAsync("CREATE TRIGGER reject_update BEFORE UPDATE ON Aya BEGIN SELECT RAISE(ABORT, 'test failure'); END");
    try
    {
        await DatabaseContentUpdater.ApplyAsync(connection, sourcePath, "2027.1.1", 114, 6236);
        throw new Exception("Expected transaction failure.");
    }
    catch (SQLiteException)
    {
        Check(await DatabaseContentUpdater.GetVersionAsync(connection) == "2026.11.11", "failed update rolled back");
        Check((await connection.Table<Sura>().FirstAsync(s => s.Id == 1)).Name == "updated name", "sura rollback preserved");
    }
    await connection.CloseAsync();
    Console.WriteLine("All content update checks passed.");
}
finally
{
    File.Delete(targetPath);
    File.Delete(sourcePath);
    Directory.Delete(directory);
}

static void Check(bool condition, string description)
{
    if (!condition) throw new Exception($"Failed: {description}");
    Console.WriteLine($"PASS: {description}");
}

static class Preferences
{
    public static string Script = "Cyrillic";
    public static string Get(string key, string defaultValue) => Script;
}
