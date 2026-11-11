using Microsoft.Maui.ApplicationModel;
using QuranBlazor.Data;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace QuranBlazor.Services
{
    /// <summary>
    /// Service for exporting and backing up user data.
    /// </summary>
    public class ExportService
    {
        private const int MaxBackupBytes = 10 * 1024 * 1024;
        private readonly DbContext _dbContext;

        public ExportService(DbContext dbContext)
        {
            _dbContext = dbContext;
        }

        /// <summary>
        /// Exports all user data to JSON string
        /// </summary>
        public async Task<string> ExportToJsonAsync()
        {
            try
            {
                var notes = await _dbContext.GetNotesAsync();
                var favorites = await _dbContext.GetFavoritesAsync();
                var collections = await _dbContext.GetBookmarkCollectionsForBackupAsync();

                var exportData = new BackupData
                {
                    Notes = notes.Select(n => new NoteBackup
                    {
                        SuraId = n.SuraId,
                        AyaId = n.AyaId,
                        Title = n.Title,
                        Content = n.Content
                    }).ToList(),
                    Favorites = favorites.Select(f => new FavoriteBackup
                    {
                        SuraId = f.SuraId,
                        AyaId = f.AyaId,
                        SuraName = f.SuraName,
                        Text = f.Text
                    }).ToList(),
                    Collections = collections,
                    Bookmark = Preferences.ContainsKey(PreferenceKeys.Bookmark)
                        ? Preferences.Get(PreferenceKeys.Bookmark, string.Empty)
                        : null,
                    ExportDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    AppVersion = "2.3"
                };

                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };

                var json = JsonSerializer.Serialize(exportData, options);
                if (Encoding.UTF8.GetByteCount(json) + Encoding.UTF8.GetPreamble().Length > MaxBackupBytes)
                    throw new InvalidDataException("The backup exceeds the 10 MB import limit.");
                return json;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error exporting data: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Exports data to a file
        /// </summary>
        public async Task<string> ExportToFileAsync()
        {
            try
            {
                var json = await ExportToJsonAsync();
                var fileName = $"QuranApp_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.json";
                var filePath = Path.Combine(FileSystem.AppDataDirectory, fileName);

                await File.WriteAllTextAsync(filePath, json, Encoding.UTF8);

                return filePath;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error exporting to file: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Shares the export file using the platform share dialog
        /// </summary>
        public async Task ShareBackupAsync()
        {
            try
            {
                var filePath = await ExportToFileAsync();
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    await Share.Default.RequestAsync(new ShareFileRequest
                    {
                        Title = TransliterationService.GetDisplayText("Қурон иловаси маълумотларини заҳиралаш"),
                        File = new ShareFile(filePath)
                    });
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error sharing backup: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Gets statistics about user data
        /// </summary>
        public async Task<(int NotesCount, int FavoritesCount, int CollectionsCount, bool HasBookmark)> GetDataStatisticsAsync()
        {
            var notes = await _dbContext.GetNotesAsync();
            var favorites = await _dbContext.GetFavoritesAsync();
            var collections = await _dbContext.GetBookmarkCollectionsAsync();
            return (notes.Count, favorites.Count, collections.Count, Preferences.ContainsKey(PreferenceKeys.Bookmark));
        }

        /// <summary>
        /// Imports user data from JSON string
        /// </summary>
        public async Task<(int NotesImported, int FavoritesImported, int CollectionsImported, bool BookmarkImported, string Error)> ImportFromJsonAsync(string jsonContent)
        {
            try
            {
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };

                var importData = JsonSerializer.Deserialize<BackupData>(jsonContent, options);
                
                if (importData == null)
                {
                    return (0, 0, 0, false, "JSON формати нотўғри");
                }

                if (importData.Notes == null && importData.Favorites == null && importData.Collections == null && importData.Bookmark == null)
                {
                    return (0, 0, 0, false, "JSON формати нотўғри");
                }

                if (importData.Bookmark != null)
                {
                    var parts = importData.Bookmark.Split(':');
                    if (parts.Length != 2 || !int.TryParse(parts[0], out int suraId)
                        || !int.TryParse(parts[1], out int ayaId)
                        || await _dbContext.GetAyaAsync(suraId, ayaId) == null)
                    {
                        return (0, 0, 0, false, "Белгиланган ўқиш жойи нотўғри");
                    }
                    importData.Bookmark = $"{suraId}:{ayaId}";
                }

                var (notesImported, favoritesImported, collectionsImported) = await _dbContext.RestoreBackupAsync(importData);
                if (importData.Bookmark != null)
                {
                    try
                    {
                        Preferences.Set(PreferenceKeys.Bookmark, importData.Bookmark);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Backup data restored, but the reading position could not be saved: {ex}");
                        return (notesImported, favoritesImported, collectionsImported, false,
                            "Маълумотлар импорт қилинди, лекин ўқиш жойини сақлаб бўлмади");
                    }
                }

                return (notesImported, favoritesImported, collectionsImported, importData.Bookmark != null, null);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error importing data: {ex.Message}");
                return (0, 0, 0, false, "Маълумотларни импорт қилишда хатолик юз берди");
            }
        }

        /// <summary>
        /// Picks a file and imports data from it
        /// </summary>
        public async Task<(int NotesImported, int FavoritesImported, int CollectionsImported, bool BookmarkImported, string Error)> ImportFromFileAsync()
        {
            try
            {
                var customFileType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.iOS, new[] { "public.json" } },
                    { DevicePlatform.Android, new[] { "application/json" } },
                    { DevicePlatform.WinUI, new[] { ".json" } },
                    { DevicePlatform.MacCatalyst, new[] { "json" } },
                });

                var result = await FilePicker.Default.PickAsync(new PickOptions
                {
                    FileTypes = customFileType,
                    PickerTitle = TransliterationService.GetDisplayText("Заҳира файлини танланг")
                });

                if (result == null)
                {
                    return (0, 0, 0, false, "No file selected");
                }

                using var stream = await result.OpenReadAsync();
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int bytesRead;
                while ((bytesRead = await stream.ReadAsync(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffer.Length + bytesRead > MaxBackupBytes)
                        return (0, 0, 0, false, "Танланган файл ҳажми жуда катта");
                    buffer.Write(chunk, 0, bytesRead);
                }

                buffer.Position = 0;
                using var reader = new StreamReader(buffer);
                var jsonContent = await reader.ReadToEndAsync();
                return await ImportFromJsonAsync(jsonContent);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error importing from file: {ex.Message}");
                return (0, 0, 0, false, "Маълумотларни импорт қилишда хатолик юз берди");
            }
        }
    }
}
