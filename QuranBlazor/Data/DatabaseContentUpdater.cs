using SQLite;

namespace QuranBlazor.Data
{
    internal static class DatabaseContentUpdater
    {
        internal const string BundledVersion = "2026.11.11";

        internal static int CompareVersions(string left, string right)
        {
            var a = left.Split('.').Select(int.Parse).ToArray();
            var b = right.Split('.').Select(int.Parse).ToArray();
            for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                var comparison = (i < a.Length ? a[i] : 0).CompareTo(i < b.Length ? b[i] : 0);
                if (comparison != 0) return comparison;
            }
            return 0;
        }

        internal static async Task<string> GetVersionAsync(SQLiteAsyncConnection connection)
        {
            await connection.ExecuteAsync("CREATE TABLE IF NOT EXISTS ContentVersion (Id INTEGER PRIMARY KEY, Version TEXT NOT NULL)").ConfigureAwait(false);
            return await connection.ExecuteScalarAsync<string>("SELECT Version FROM ContentVersion WHERE Id = 1").ConfigureAwait(false);
        }

        internal static async Task<bool> ApplyAsync(SQLiteAsyncConnection target, string sourcePath, string version,
            int? expectedSuras = null, int? expectedAyas = null)
        {
            using var source = new SQLiteConnection(sourcePath, SQLiteOpenFlags.ReadOnly);
            var suras = source.Table<Sura>().ToList();
            var ayas = source.Table<Aya>().ToList();
            if (suras.Count == 0 || ayas.Count == 0 ||
                (expectedSuras.HasValue && suras.Count != expectedSuras.Value) ||
                (expectedAyas.HasValue && ayas.Count != expectedAyas.Value) ||
                ayas.Any(a => string.IsNullOrWhiteSpace(a.Text)) ||
                suras.Select(s => s.Id).Distinct().Count() != suras.Count ||
                ayas.Select(a => (a.SuraId, a.AyaId)).Distinct().Count() != ayas.Count)
                throw new InvalidDataException("The update database has invalid content counts or duplicate identifiers.");

            var applied = false;
            await target.RunInTransactionAsync(db =>
            {
                var current = db.ExecuteScalar<string>("SELECT Version FROM ContentVersion WHERE Id = 1");
                if (!string.IsNullOrEmpty(current) && CompareVersions(version, current) <= 0) return;

                var targetSuras = db.Table<Sura>().ToList().Select(s => s.Id).ToHashSet();
                var targetAyas = db.Table<Aya>().ToList().Select(a => (a.SuraId, a.AyaId)).ToHashSet();
                if (!targetSuras.SetEquals(suras.Select(s => s.Id)) ||
                    !targetAyas.SetEquals(ayas.Select(a => (a.SuraId, a.AyaId))) ||
                    db.ExecuteScalar<int>("SELECT COUNT(*) FROM Sura") != targetSuras.Count ||
                    db.ExecuteScalar<int>("SELECT COUNT(*) FROM Aya") != targetAyas.Count)
                    throw new InvalidDataException("The update database does not match the installed Quran content.");

                foreach (var sura in suras)
                    db.Execute("UPDATE Sura SET Name = ?, ArabicName = ?, Meaning = ?, Description = ?, AyaCount = ?, RevealedIn = ? WHERE Id = ?",
                        sura.Name, sura.ArabicName, sura.Meaning, sura.Description, sura.AyaCount, sura.RevealedIn, sura.Id);

                foreach (var aya in ayas)
                    db.Execute("UPDATE Aya SET Text = ?, Comment = ?, DetailComment = ? WHERE SuraId = ? AND AyaId = ?",
                        aya.Text, aya.Comment, aya.DetailComment, aya.SuraId, aya.AyaId);

                db.Execute("INSERT OR REPLACE INTO ContentVersion (Id, Version) VALUES (1, ?)", version);
                applied = true;
            }).ConfigureAwait(false);
            return applied;
        }
    }
}
