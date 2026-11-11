using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using QuranBlazor.Data;

namespace QuranBlazor.Services
{
    public class TranslationUpdateService
    {
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromMinutes(5) };
        private readonly string _updateBaseUrl;
        private readonly DbContext _database;

        public TranslationUpdateService(string updateBaseUrl, DbContext database)
        {
            _updateBaseUrl = updateBaseUrl.TrimEnd('/');
            _database = database;
        }

        public class UpdateInfo
        {
            public string Version { get; set; } = "";
            public DateTime Date { get; set; }
            public string FileName { get; set; } = "";
            public long Size { get; set; }
            public string Sha256 { get; set; } = "";
            public int SuraCount { get; set; }
            public int AyaCount { get; set; }
            public string MinAppVersion { get; set; } = "";
        }

        public class UpdateProgress
        {
            public long BytesDownloaded { get; set; }
            public long TotalBytes { get; set; }
            public int ProgressPercentage => TotalBytes > 0 ? (int)Math.Min(100, BytesDownloaded * 100 / TotalBytes) : 0;
            public string Status { get; set; } = "";
        }

        public async Task<(bool Available, UpdateInfo Info, string Error)> CheckForUpdateAsync()
        {
            try
            {
                var currentVersion = await _database.GetContentVersionAsync().ConfigureAwait(false);
                using var response = await _httpClient.GetAsync($"{_updateBaseUrl}/quran.json").ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return (false, null, $"Янгиланиш маълумотини олиб бўлмади (HTTP {(int)response.StatusCode}).");

                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var info = JsonSerializer.Deserialize<UpdateInfo>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (info == null || string.IsNullOrWhiteSpace(info.Version) ||
                    string.IsNullOrWhiteSpace(info.FileName) || info.FileName != Path.GetFileName(info.FileName) ||
                    info.FileName.Contains('\\') || info.FileName.Contains('/') ||
                    info.Size <= 0 || info.SuraCount <= 0 || info.AyaCount <= 0 ||
                    info.Sha256 == null || info.Sha256.Length != 64 || !info.Sha256.All(Uri.IsHexDigit))
                    return (false, null, "Янгиланиш маълумоти нотўғри.");

                return (DatabaseContentUpdater.CompareVersions(info.Version, currentVersion) > 0, info, "");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error checking for updates: {ex}");
                return (false, null, "Янгиланишни текшириб бўлмади. Интернет алоқасини текширинг.");
            }
        }

        public async Task<(bool Success, string Error)> DownloadAndInstallUpdateAsync(
            UpdateInfo updateInfo, IProgress<UpdateProgress> progress = null)
        {
            var tempPath = Path.Combine(FileSystem.CacheDirectory, $"quran-update-{Guid.NewGuid():N}.db");
            try
            {
                progress?.Report(new UpdateProgress { Status = "Юкланмоқда..." });
                using var response = await _httpClient.GetAsync(
                    $"{_updateBaseUrl}/{updateInfo.FileName}", HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return (false, $"Янгиланиш файлини юклаб бўлмади (HTTP {(int)response.StatusCode}).");

                await using (var content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                await using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int count;
                    while ((count = await content.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                    {
                        total += count;
                        if (total > updateInfo.Size) throw new InvalidDataException("Downloaded file exceeds manifest size.");
                        await file.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
                        progress?.Report(new UpdateProgress { BytesDownloaded = total, TotalBytes = updateInfo.Size, Status = "Юкланмоқда..." });
                    }
                    if (total != updateInfo.Size) throw new InvalidDataException("Downloaded file size does not match manifest.");
                }

                progress?.Report(new UpdateProgress { Status = "Текширилмоқда..." });
                await using (var file = File.OpenRead(tempPath))
                {
                    var hash = Convert.ToHexString(await SHA256.HashDataAsync(file).ConfigureAwait(false));
                    if (!hash.Equals(updateInfo.Sha256, StringComparison.OrdinalIgnoreCase))
                        return (false, "Янгиланиш файли текширувдан ўтмади.");
                }

                progress?.Report(new UpdateProgress { Status = "Таржималар янгиланмоқда..." });
                await _database.ApplyContentUpdateAsync(tempPath, updateInfo.Version, updateInfo.SuraCount, updateInfo.AyaCount).ConfigureAwait(false);
                Preferences.Set(PreferenceKeys.DatabaseUpdateDate, DateTime.Now.ToString("o"));
                return (true, "");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error installing update: {ex}");
                return (false, "Янгиланишни ўрнатиб бўлмади. Интернет алоқасини текшириб, қайта уриниб кўринг.");
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch (IOException ex)
                {
                    Debug.WriteLine($"Could not remove temporary update file: {ex}");
                }
                catch (UnauthorizedAccessException ex)
                {
                    Debug.WriteLine($"Could not remove temporary update file: {ex}");
                }
            }
        }

        public string GetCurrentDatabaseVersion() => Preferences.Get(PreferenceKeys.DatabaseVersion, "2.1");

        public DateTime? GetLastUpdateCheck()
        {
            return DateTime.TryParse(Preferences.Get(PreferenceKeys.LastUpdateCheck, ""), out var date) ? date : null;
        }

        public void RecordUpdateCheck() => Preferences.Set(PreferenceKeys.LastUpdateCheck, DateTime.Now.ToString("o"));
    }
}
