# Publishing translation updates

The converter copies a **clean bundled template**, updates Aya translation and comment fields from the CSV, and writes a database and matching `quran.json` manifest. It preserves Arabic verse text and Sura metadata. The CSV must contain every existing `(SuraId, AyaId)` exactly once.

Never use a database copied from an installed app as a template. It may contain private notes, favorites or collections. The converter rejects templates with known user data, unexpected tables, or personal Aya flags, and vacuums the output. Review the output before publishing.

From the repository root:

```powershell
dotnet run --project Tools\CsvToSqlite\CsvToSqlite.csproj -- Tools\CsvToSqlite\Uzbek_Meal20261110.csv QuranBlazor\Resources\Raw\quran.db C:\publish\quran.db 2026.11.11
```

Create the destination directory beforehand. Upload `quran.db` and `quran.json` from that directory to the app's configured update endpoint. Confirm that both public URLs return HTTP 200 and that the actual database size and SHA256 match the manifest. Use an increasing numeric version. Test the released app with a disposable copy of existing user data before announcing the update.

The already-released updater merges only Aya `Text`, `Comment`, and `DetailComment`; it cannot update Sura metadata or change app code. A newer client merges Sura metadata and Aya translation fields in one transaction, preserves user data and Arabic verse text, validates matching identifiers, and prevents downgrades. The newer behavior requires an app release.

When changing the database bundled with a future app release, advance `BundledVersion` in `QuranBlazor\Data\DatabaseContentUpdater.cs` to that content's numeric version. Otherwise existing installations will not merge the new bundle. Use a version newer than the previous bundle; downloaded versions newer than it are retained.

Run the transactional merge regression checks with:

```powershell
dotnet run --project Tools\ContentUpdateTests\ContentUpdateTests.csproj -- QuranBlazor\Resources\Raw\quran.db
```
