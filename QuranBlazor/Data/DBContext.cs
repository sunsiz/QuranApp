using SQLite;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using QuranBlazor.Services;

namespace QuranBlazor.Data
{
    public class DbContext
    {
        private readonly string _dbPath;
        private SQLiteAsyncConnection _conn;
        private readonly SemaphoreSlim _initLock = new(1, 1);
        private volatile bool _initialized = false;

        public DbContext(string dbPath)
        {
            _dbPath = dbPath;
            // Don't block here - initialize lazily on first use
        }

        private async Task EnsureInitializedAsync()
        {
            if (_initialized) return;

            await _initLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!_initialized)
                {
                    await InitializeAsync().ConfigureAwait(false);
                    _initialized = true;
                }
            }
            finally
            {
                _initLock.Release();
            }
        }

        private async Task InitializeAsync()
        {
            // Create database and Tables
            var isNewDatabase = !File.Exists(_dbPath);
            if (isNewDatabase) await CopyFileToAppDataDirectory();
            _conn = new SQLiteAsyncConnection(_dbPath,
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache);

            var version = await DatabaseContentUpdater.GetVersionAsync(_conn).ConfigureAwait(false);
            if (string.IsNullOrEmpty(version))
            {
                version = isNewDatabase ? DatabaseContentUpdater.BundledVersion :
                    Preferences.Get(PreferenceKeys.DatabaseVersion, "2.1");
                await _conn.ExecuteAsync("INSERT INTO ContentVersion (Id, Version) VALUES (1, ?)", version).ConfigureAwait(false);
            }

            if (DatabaseContentUpdater.CompareVersions(DatabaseContentUpdater.BundledVersion, version) > 0)
            {
                var bundledPath = Path.Combine(FileSystem.CacheDirectory, $"quran-bundled-{Guid.NewGuid():N}.db");
                try
                {
                    using var source = await OpenBundledDatabaseAsync().ConfigureAwait(false);
                    using (var destination = File.Create(bundledPath))
                        await source.CopyToAsync(destination).ConfigureAwait(false);
                    await DatabaseContentUpdater.ApplyAsync(_conn, bundledPath, DatabaseContentUpdater.BundledVersion).ConfigureAwait(false);
                    version = await DatabaseContentUpdater.GetVersionAsync(_conn).ConfigureAwait(false);
                }
                finally
                {
                    if (File.Exists(bundledPath)) File.Delete(bundledPath);
                }
            }
            Preferences.Set(PreferenceKeys.DatabaseVersion, version);

            try
            {
                // Create bookmark collection tables if they don't exist
                await _conn.CreateTableAsync<BookmarkCollection>();
                await _conn.CreateTableAsync<AyaBookmarkCollection>();
                
                // Create indexes for performance optimization
                await CreateDatabaseIndexesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error creating tables: {ex.Message}");
                // Tables might already exist, continue anyway
            }

#if DEBUG
            _conn.Tracer = new Action<string>(q => Debug.WriteLine(q));
            _conn.Trace = true;
#endif
        }

        /// <summary>
        /// Creates database indexes for frequently queried columns
        /// Improves query performance by 10-100x on large datasets
        /// Indexes are created on columns frequently used in WHERE clauses
        /// </summary>
        private async Task CreateDatabaseIndexesAsync()
        {
            try
            {
                // Index on Aya.SuraId - used in GetAyaListAsync() and filtering
                await _conn.ExecuteAsync(
                    "CREATE INDEX IF NOT EXISTS idx_aya_sura_id ON Aya(SuraId)").ConfigureAwait(false);

                // Index on Aya.IsFavorite - used in GetFavoritesAsync()
                await _conn.ExecuteAsync(
                    "CREATE INDEX IF NOT EXISTS idx_aya_is_favorite ON Aya(IsFavorite)").ConfigureAwait(false);

                // Index on Aya.HasNote - used to check if note exists
                await _conn.ExecuteAsync(
                    "CREATE INDEX IF NOT EXISTS idx_aya_has_note ON Aya(HasNote)").ConfigureAwait(false);

                // Composite index on Note(SuraId, AyaId) - used in GetNoteAsync()
                await _conn.ExecuteAsync(
                    "CREATE INDEX IF NOT EXISTS idx_note_sura_aya ON Note(SuraId, AyaId)").ConfigureAwait(false);

                Debug.WriteLine("Database indexes created successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error creating database indexes: {ex.Message}");
                // Indexes are optional for functionality, continue anyway
            }
        }

        private async Task CopyFileToAppDataDirectory()
        {
            var targetPath = _dbPath;
            if (File.Exists(targetPath))
            {
                Debug.WriteLine($"Target file already exists: {targetPath}");
                return;
            }

            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using var sourceStream = await OpenBundledDatabaseAsync().ConfigureAwait(false);
                using (var targetStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write))
                    await sourceStream.CopyToAsync(targetStream).ConfigureAwait(false);
                File.Move(tempPath, targetPath);
                Debug.WriteLine("File copied successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"An error occurred: {ex}");
                throw;
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        private static async Task<Stream> OpenBundledDatabaseAsync()
        {
            const string filename = "quran.db";
#if WINDOWS
            return File.OpenRead(Path.Combine(AppContext.BaseDirectory, filename));
#else
            return await FileSystem.Current.OpenAppPackageFileAsync(filename).ConfigureAwait(false);
#endif
        }

        public async Task<string> GetContentVersionAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await DatabaseContentUpdater.GetVersionAsync(_conn).ConfigureAwait(false);
        }

        public async Task ApplyContentUpdateAsync(string sourcePath, string version, int suraCount, int ayaCount)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            if (suraCount <= 0 || ayaCount <= 0)
                throw new InvalidDataException("The update manifest does not specify valid content counts.");
            await DatabaseContentUpdater.ApplyAsync(_conn, sourcePath, version, suraCount, ayaCount).ConfigureAwait(false);
            var installedVersion = await DatabaseContentUpdater.GetVersionAsync(_conn).ConfigureAwait(false);
            Preferences.Set(PreferenceKeys.DatabaseVersion, installedVersion);
            _suraNameCache = null;
        }

        public async Task<List<Sura>> GetSuraListAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await _conn.Table<Sura>().ToListAsync().ConfigureAwait(false);
        }

        public async Task<List<Aya>> GetAyaListAsync(int suraId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await _conn.Table<Aya>().Where(a => a.SuraId == suraId).ToListAsync().ConfigureAwait(false);
        }

        public async Task<Aya> GetAyaAsync(int suraId, int ayaId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await _conn.Table<Aya>()
                .FirstOrDefaultAsync(a => a.SuraId == suraId && a.AyaId == ayaId)
                .ConfigureAwait(false);
        }

        public async Task<int> UpdateAyaAsync(Aya aya)
        {
            if (aya == null) return -1;
            
            await EnsureInitializedAsync().ConfigureAwait(false);
            var result = await _conn.ExecuteAsync("UPDATE Aya SET IsFavorite = ?, HasNote = ? WHERE Id = ?",
                aya.IsFavorite, aya.HasNote, aya.Id).ConfigureAwait(false);
            Debug.WriteLine($"UpdateAya result: {result}");
            return result;
        }

        public async Task<Note> GetNoteAsync(int ayaId, int suraId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await _conn.Table<Note>().FirstOrDefaultAsync(n => n.AyaId == ayaId && n.SuraId == suraId).ConfigureAwait(false);
        }

        public async Task<int> AddNoteAsync(int ayaId, int suraId, string suraName, string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return -1;
            
            await EnsureInitializedAsync().ConfigureAwait(false);
            var newNote = new Note
            {
                AyaId = ayaId,
                Content = note.Trim(),
                SuraId = suraId,
                Title = $"{suraId}. Сура {suraName ?? ""}, {ayaId}. Оят"
            };
            
            var result = await _conn.InsertAsync(newNote).ConfigureAwait(false);
            
            if (result > 0)
            {
                await _conn.ExecuteAsync(
                    "UPDATE Aya SET HasNote = 1 WHERE SuraId = ? AND AyaId = ?",
                    suraId, ayaId).ConfigureAwait(false);
            }

            Debug.WriteLine("Add note result is:" + result);
            return result;
        }

        public async Task<int> DeleteNoteAsync(int ayaId, int suraId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var noteResult = await _conn.Table<Note>().DeleteAsync(n => n.SuraId == suraId && n.AyaId == ayaId).ConfigureAwait(false);
            Debug.WriteLine("Delete note result is:" + noteResult);

            if (noteResult > 0)
            {
                await _conn.ExecuteAsync(
                    "UPDATE Aya SET HasNote = 0 WHERE SuraId = ? AND AyaId = ?",
                    suraId, ayaId).ConfigureAwait(false);
            }

            return noteResult;
        }

        public async Task<int> UpdateNoteAsync(Note note)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            if (note == null) return -1;
            var result = await _conn.UpdateAsync(note).ConfigureAwait(false);
            Debug.WriteLine($"Update note result: {result}");
            return result;
        }

        public async Task<List<FavoritesViewModel>> GetFavoritesAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var favoriteAyas = await _conn.Table<Aya>().Where(a => a.IsFavorite).ToListAsync().ConfigureAwait(false);
            
            // Ensure cache is populated
            await EnsureSuraNameCacheAsync().ConfigureAwait(false);

            var favorites = favoriteAyas.Select(a => new FavoritesViewModel
            {
                SuraId = a.SuraId,
                AyaId = a.AyaId,
                Text = a.Text,
                SuraName = _suraNameCache.TryGetValue(a.SuraId, out var name) ? name : string.Empty
            }).ToList();

            return favorites;
        }

        public async Task<int> DeleteFavoriteAsync(int ayaId, int suraId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var aya = await _conn.Table<Aya>().FirstOrDefaultAsync(a => a.SuraId == suraId && a.AyaId == ayaId).ConfigureAwait(false);
            aya.IsFavorite = false;
            var result = await _conn.ExecuteAsync("UPDATE Aya SET IsFavorite = ? WHERE Id = ?", false, aya.Id).ConfigureAwait(false);
            Debug.WriteLine("Delete favorite aya result is:" + result);
            return result;
        }

        private Dictionary<int, string> _suraNameCache;
        private List<BookmarkCollection> _bookmarkCollectionsCache;
        private readonly SemaphoreSlim _bookmarkCacheLock = new(1, 1);
        private readonly SemaphoreSlim _suraNameCacheLock = new(1, 1);

        public async Task<string> GetSuraNameAsync(int suraId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            await EnsureSuraNameCacheAsync().ConfigureAwait(false);
            return _suraNameCache.TryGetValue(suraId, out var name) ? name : string.Empty;
        }


        public async Task<List<Note>> GetNotesAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await _conn.Table<Note>().ToListAsync().ConfigureAwait(false);
        }

        public async Task<List<BookmarkCollectionBackup>> GetBookmarkCollectionsForBackupAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var collections = await _conn.Table<BookmarkCollection>().OrderBy(c => c.DisplayOrder).ToListAsync().ConfigureAwait(false);
            var associations = await _conn.QueryAsync<CollectionBackupRow>(
                @"SELECT abc.CollectionId, a.SuraId, a.AyaId, abc.AddedDate, abc.Notes
                  FROM AyaBookmarkCollection abc JOIN Aya a ON a.Id = abc.AyaId").ConfigureAwait(false);
            var byCollection = associations.ToLookup(a => a.CollectionId);
            return collections.Select(c => new BookmarkCollectionBackup
            {
                Name = c.Name,
                Description = c.Description,
                CreatedDate = c.CreatedDate,
                DisplayOrder = c.DisplayOrder,
                ColorCode = c.ColorCode,
                Ayas = byCollection[c.Id].Select(a => new CollectionAyaBackup
                {
                    SuraId = a.SuraId,
                    AyaId = a.AyaId,
                    AddedDate = a.AddedDate,
                    Notes = a.Notes
                }).ToList()
            }).ToList();
        }

        private class CollectionBackupRow
        {
            public int CollectionId { get; set; }
            public int SuraId { get; set; }
            public int AyaId { get; set; }
            public DateTime AddedDate { get; set; }
            public string Notes { get; set; }
        }

        public async Task<(int Notes, int Favorites, int Collections)> RestoreBackupAsync(BackupData backup)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            int notesRestored = 0;
            int favoritesRestored = 0;
            int collectionsRestored = 0;

            await _conn.RunInTransactionAsync(connection =>
            {
                var ayas = connection.Table<Aya>().ToDictionary(a => (a.SuraId, a.AyaId));
                var collections = connection.Table<BookmarkCollection>().ToList();

                Aya FindAya(int suraId, int ayaId)
                {
                    if (!ayas.TryGetValue((suraId, ayaId), out var aya))
                        throw new InvalidDataException($"Invalid verse reference: {suraId}:{ayaId}");
                    return aya;
                }

                foreach (var item in backup.Notes ?? Enumerable.Empty<NoteBackup>())
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.Content))
                        throw new InvalidDataException("Invalid note in backup.");
                    var aya = FindAya(item.SuraId, item.AyaId);
                    var note = connection.Table<Note>().FirstOrDefault(n => n.SuraId == item.SuraId && n.AyaId == item.AyaId);
                    if (note == null)
                    {
                        note = new Note { SuraId = item.SuraId, AyaId = item.AyaId, Title = item.Title, Content = item.Content };
                        connection.Insert(note);
                    }
                    else
                    {
                        note.Title = item.Title;
                        note.Content = item.Content;
                        connection.Update(note);
                    }
                    aya.HasNote = true;
                    connection.Update(aya);
                    notesRestored++;
                }

                foreach (var item in backup.Collections ?? Enumerable.Empty<BookmarkCollectionBackup>())
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.Name) || item.Ayas == null)
                        throw new InvalidDataException("Invalid collection in backup.");
                    var name = item.Name.Trim();
                    var collection = collections.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (collection == null)
                    {
                        collection = new BookmarkCollection
                        {
                            Name = name,
                            Description = item.Description,
                            CreatedDate = item.CreatedDate,
                            DisplayOrder = item.DisplayOrder,
                            ColorCode = item.ColorCode
                        };
                        connection.Insert(collection);
                        collections.Add(collection);
                    }

                    foreach (var entry in item.Ayas)
                    {
                        if (entry == null)
                            throw new InvalidDataException("Invalid collection verse in backup.");
                        var aya = FindAya(entry.SuraId, entry.AyaId);
                        var association = connection.Table<AyaBookmarkCollection>()
                            .FirstOrDefault(a => a.CollectionId == collection.Id && a.AyaId == aya.Id);
                        if (association == null)
                        {
                            connection.Insert(new AyaBookmarkCollection
                            {
                                AyaId = aya.Id,
                                CollectionId = collection.Id,
                                AddedDate = entry.AddedDate,
                                Notes = entry.Notes
                            });
                        }
                        aya.IsFavorite = true;
                        connection.Update(aya);
                    }
                    collectionsRestored++;
                }

                BookmarkCollection defaultCollection = null;
                foreach (var item in backup.Favorites ?? Enumerable.Empty<FavoriteBackup>())
                {
                    if (item == null)
                        throw new InvalidDataException("Invalid favorite in backup.");
                    var aya = FindAya(item.SuraId, item.AyaId);
                    if (!connection.Table<AyaBookmarkCollection>().Any(a => a.AyaId == aya.Id))
                    {
                        defaultCollection ??= collections.FirstOrDefault(c =>
                            c.Name == "❤️ Белгиланган оятлар" || c.Name == "❤️ Belgilangan oyatlar");
                        if (defaultCollection == null)
                        {
                            defaultCollection = new BookmarkCollection
                            {
                                Name = "❤️ Белгиланган оятлар",
                                Description = "Севимли оятларингиз",
                                CreatedDate = DateTime.Now,
                                ColorCode = "#DC143C"
                            };
                            connection.Insert(defaultCollection);
                            collections.Add(defaultCollection);
                        }
                        connection.Insert(new AyaBookmarkCollection
                        {
                            AyaId = aya.Id,
                            CollectionId = defaultCollection.Id,
                            AddedDate = DateTime.Now
                        });
                    }
                    aya.IsFavorite = true;
                    connection.Update(aya);
                    favoritesRestored++;
                }
            }).ConfigureAwait(false);

            InvalidateBookmarkCollectionsCache();
            return (notesRestored, favoritesRestored, collectionsRestored);
        }

        /// <summary>
        /// This method is used to search for Ayas (verses of the Quran) that contain a specific keyword in their text or comment.
        /// Because SQLite does not support the Unicode character comparison well (can't perform case insensitive comparison on Cyrillic characters), we have to create a custom function to compare the text and the keyword.
        /// </summary>
        /// <param name="keyWord">The keyword is passed as a parameter to the method.</param>
        /// <returns>The list of Ayas that matches th condition</returns>
        public async Task<IEnumerable<Aya>> GetSearchResult(string keyWord)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(keyWord)) return Array.Empty<Aya>();

            return await Task.Run(() =>
            {
                var ayas = new List<Aya>();
                using var connection = new SqliteConnection("Data Source=" + _dbPath);
                connection.CreateFunction(
                    "ContainsKeyword",
                    (string fieldValue, string keyword) => fieldValue != null && keyword != null && fieldValue.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                );
                connection.Open();

                using var command = connection.CreateCommand();
                command.CommandText = @"SELECT * FROM Aya WHERE ContainsKeyword(Text, $kw) or ContainsKeyword(Comment, $kw);";
                command.Parameters.AddWithValue("$kw", keyWord);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    ayas.Add(new Aya
                    {
                        Id = reader.GetInt32(0),
                        SuraId = reader.GetInt32(1),
                        AyaId = reader.GetInt32(2),
                        Text = reader.GetString(3),
                        Arabic = reader.GetString(4),
                        Comment = reader.IsDBNull(5) ? null : reader.GetString(5),
                        DetailComment = reader.IsDBNull(6) ? null : reader.GetString(6),
                        IsFavorite = !reader.IsDBNull(7) && reader.GetBoolean(7),
                        HasNote = !reader.IsDBNull(8) && reader.GetBoolean(8)
                    });
                }
                return ayas;
            }).ConfigureAwait(false);
        }

        private async Task EnsureSuraNameCacheAsync()
        {
            if (_suraNameCache != null) return;
            
            await _suraNameCacheLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_suraNameCache == null)
                {
                    var suras = await _conn.Table<Sura>().ToListAsync().ConfigureAwait(false);
                    _suraNameCache = suras.ToDictionary(s => s.Id, s => s.Name);
                }
            }
            finally
            {
                _suraNameCacheLock.Release();
            }
        }

        private void InvalidateBookmarkCollectionsCache()
        {
            _bookmarkCollectionsCache = null;
        }

        #region Bookmark Collections

        /// <summary>
        /// Get all bookmark collections
        /// </summary>
        public async Task<List<BookmarkCollection>> GetBookmarkCollectionsAsync(bool forceRefresh = false)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            await _bookmarkCacheLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (forceRefresh || _bookmarkCollectionsCache == null)
                {
                    _bookmarkCollectionsCache = await _conn.Table<BookmarkCollection>()
                        .OrderBy(c => c.DisplayOrder)
                        .ToListAsync()
                        .ConfigureAwait(false);
                }

                return _bookmarkCollectionsCache
                    .Select(collection => collection.Clone())
                    .ToList();
            }
            finally
            {
                _bookmarkCacheLock.Release();
            }
        }

        /// <summary>
        /// Get a specific bookmark collection by ID
        /// </summary>
        public async Task<BookmarkCollection> GetBookmarkCollectionAsync(int collectionId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var collection = await _conn.Table<BookmarkCollection>()
                .FirstOrDefaultAsync(c => c.Id == collectionId)
                .ConfigureAwait(false);
            return collection?.Clone();
        }

        /// <summary>
        /// Create a new bookmark collection
        /// </summary>
        public async Task<int> AddBookmarkCollectionAsync(BookmarkCollection collection)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            if (collection == null) return -1;
            collection.Name = collection.Name?.Trim();
            collection.Description = collection.Description?.Trim();
            if (string.IsNullOrWhiteSpace(collection.Name)) return -1;
            
            var existing = await _conn.Table<BookmarkCollection>()
                .Where(c => c.Name == collection.Name)
                .FirstOrDefaultAsync()
                .ConfigureAwait(false);
            
            if (existing != null)
            {
                Debug.WriteLine($"Collection with name '{collection.Name}' already exists");
                return -1; // Or return existing.Id if you want to reuse
            }
            
            collection.CreatedDate = DateTime.Now;
            
            // Set display order to max + 1 if not specified
            if (collection.DisplayOrder == 0)
            {
                var maxOrder = await _conn.ExecuteScalarAsync<int>("SELECT IFNULL(MAX(DisplayOrder),0) FROM BookmarkCollection").ConfigureAwait(false);
                collection.DisplayOrder = maxOrder + 1;
            }
            
            var result = await _conn.InsertAsync(collection).ConfigureAwait(false);
            Debug.WriteLine($"Add bookmark collection result: {result}");
            InvalidateBookmarkCollectionsCache();
            return collection.Id;
        }

        /// <summary>
        /// Update a bookmark collection
        /// </summary>
        public async Task<int> UpdateBookmarkCollectionAsync(BookmarkCollection collection)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            if (collection == null) return -1;
            var result = await _conn.UpdateAsync(collection).ConfigureAwait(false);
            Debug.WriteLine($"Update bookmark collection result: {result}");
            InvalidateBookmarkCollectionsCache();
            return result;
        }

        /// <summary>
        /// Delete a bookmark collection and all its associations
        /// </summary>
        public async Task<int> DeleteBookmarkCollectionAsync(int collectionId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            // Delete all associations first
            await _conn.Table<AyaBookmarkCollection>().DeleteAsync(abc => abc.CollectionId == collectionId).ConfigureAwait(false);
            
            var result = await _conn.Table<BookmarkCollection>().DeleteAsync(c => c.Id == collectionId).ConfigureAwait(false);
            Debug.WriteLine($"Delete bookmark collection result: {result}");
            InvalidateBookmarkCollectionsCache();
            return result;
        }

        /// <summary>
        /// Remove duplicate collections (keep the oldest one for each name)
        /// </summary>
        public async Task<int> RemoveDuplicateCollectionsAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            
            var allCollections = await _conn.Table<BookmarkCollection>().ToListAsync().ConfigureAwait(false);
            var duplicates = allCollections
                .GroupBy(c => c.Name.ToLower())
                .Where(g => g.Count() > 1)
                .SelectMany(g => g.OrderBy(c => c.CreatedDate).Skip(1)) // Keep first (oldest), remove rest
                .ToList();
            
            int deletedCount = 0;
            foreach (var duplicate in duplicates)
            {
                await DeleteBookmarkCollectionAsync(duplicate.Id);
                deletedCount++;
            }
            
            Debug.WriteLine($"Removed {deletedCount} duplicate collections");
            if (deletedCount > 0)
            {
                InvalidateBookmarkCollectionsCache();
            }
            return deletedCount;
        }

        /// <summary>
        /// Add an Aya to a bookmark collection
        /// </summary>
        public async Task<int> AddAyaToCollectionAsync(int ayaId, int collectionId, string notes = null)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            // Check if already exists
            var existing = await _conn.Table<AyaBookmarkCollection>()
                .FirstOrDefaultAsync(abc => abc.AyaId == ayaId && abc.CollectionId == collectionId)
                .ConfigureAwait(false);
            
            if (existing != null)
            {
                Debug.WriteLine("Aya already in collection");
                return 0;
            }

            var newAssociation = new AyaBookmarkCollection
            {
                AyaId = ayaId,
                CollectionId = collectionId,
                AddedDate = DateTime.Now,
                Notes = notes
            };

            var result = await _conn.InsertAsync(newAssociation).ConfigureAwait(false);
            Debug.WriteLine($"Add Aya to collection result: {result}");
            return result;
        }

        /// <summary>
        /// Remove an Aya from a bookmark collection
        /// </summary>
        public async Task<int> RemoveAyaFromCollectionAsync(int ayaId, int collectionId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var result = await _conn.Table<AyaBookmarkCollection>()
                .DeleteAsync(abc => abc.AyaId == ayaId && abc.CollectionId == collectionId)
                .ConfigureAwait(false);
            Debug.WriteLine($"Remove Aya from collection result: {result}");
            return result;
        }

        /// <summary>
        /// Get all Ayas in a specific bookmark collection
        /// </summary>
        public async Task<List<FavoritesViewModel>> GetAyasInCollectionAsync(int collectionId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            await EnsureSuraNameCacheAsync().ConfigureAwait(false);
            var associations = await _conn.Table<AyaBookmarkCollection>()
                .Where(abc => abc.CollectionId == collectionId)
                .ToListAsync()
                .ConfigureAwait(false);

            if (!associations.Any())
            {
                return new List<FavoritesViewModel>();
            }

            var ayaIds = associations.Select(a => a.AyaId).ToList();
            var ayas = await _conn.Table<Aya>()
                .Where(a => ayaIds.Contains(a.Id))
                .ToListAsync()
                .ConfigureAwait(false);

            var result = ayas.Select(a =>
            {
                return new FavoritesViewModel
                {
                    SuraId = a.SuraId,
                    AyaId = a.AyaId,
                    Text = a.Text,
                    SuraName = _suraNameCache.TryGetValue(a.SuraId, out var name) ? name : string.Empty
                };
            }).ToList();

            return result;
        }

        /// <summary>
        /// Get all collections that contain a specific Aya
        /// </summary>
        public async Task<List<BookmarkCollection>> GetCollectionsForAyaAsync(int suraId, int ayaId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            var aya = await GetAyaAsync(suraId, ayaId).ConfigureAwait(false);
            if (aya == null) return new List<BookmarkCollection>();

            var associations = await _conn.Table<AyaBookmarkCollection>()
                .Where(abc => abc.AyaId == aya.Id)
                .ToListAsync()
                .ConfigureAwait(false);

            if (!associations.Any())
            {
                return new List<BookmarkCollection>();
            }

            var lookup = associations.Select(a => a.CollectionId).ToHashSet();
            var allCollections = await GetBookmarkCollectionsAsync().ConfigureAwait(false);

            return allCollections
                .Where(c => lookup.Contains(c.Id))
                .OrderBy(c => c.DisplayOrder)
                .ToList();
        }

        /// <summary>
        /// Get count of Ayas in a collection
        /// </summary>
        public async Task<int> GetCollectionAyaCountAsync(int collectionId)
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await _conn.Table<AyaBookmarkCollection>()
                .Where(abc => abc.CollectionId == collectionId)
                .CountAsync()
                .ConfigureAwait(false);
        }

        public async Task<Dictionary<int, int>> GetCollectionAyaCountsAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            return await CollectionCountQueries.GetCountsAsync(_conn).ConfigureAwait(false);
        }

        #endregion

        #region Favorites Migration

        /// <summary>
        /// Check if favorites need to be migrated to collections
        /// </summary>
        public bool NeedsFavoritesMigration()
        {
            return !Preferences.Get("FavoritesMigrated", false);
        }

        /// <summary>
        /// Mark favorites migration as complete
        /// </summary>
        public void MarkFavoritesMigrationComplete()
        {
            Preferences.Set("FavoritesMigrated", true);
            Debug.WriteLine("Favorites migration marked as complete");
        }

        /// <summary>
        /// Create default favorites collection if it doesn't exist
        /// Returns collection ID
        /// </summary>
        public async Task<int> CreateDefaultFavoritesCollectionAsync()
        {
            await EnsureInitializedAsync().ConfigureAwait(false);
            
            // Check if favorites collection already exists (by name)
            var existing = await _conn.Table<BookmarkCollection>()
                .FirstOrDefaultAsync(c => c.Name == "❤️ Белгиланган оятлар" || c.Name == "❤️ Belgilangan oyatlar")
                .ConfigureAwait(false);
            
            if (existing != null)
            {
                Debug.WriteLine($"Favorites collection already exists with ID: {existing.Id}");
                return existing.Id;
            }

            var favoritesCollection = new BookmarkCollection
            {
                Name = "❤️ Белгиланган оятлар",
                Description = "Севимли оятларингиз",
                CreatedDate = DateTime.Now,
                DisplayOrder = 0,
                ColorCode = "#DC143C" // Crimson red for favorites
            };

            var result = await _conn.InsertAsync(favoritesCollection).ConfigureAwait(false);
            Debug.WriteLine($"Created default favorites collection with ID: {favoritesCollection.Id}");
            InvalidateBookmarkCollectionsCache();
            
            // Create sample collections for new users
            await CreateSampleCollectionsAsync().ConfigureAwait(false);
            
            return favoritesCollection.Id;
        }

        /// <summary>
        /// Create sample bookmark collections to help new users understand the feature.
        /// Only creates them once - checks database directly to prevent duplicates.
        /// </summary>
        private async Task CreateSampleCollectionsAsync()
        {
            var sampleCollections = new[]
            {
                new BookmarkCollection
                {
                    Name = "📿 Дуолар",
                    Description = "Муҳим дуолар ва зикрлар",
                    CreatedDate = DateTime.Now,
                    DisplayOrder = 1,
                    ColorCode = "#4CAF50" // Green
                },
                new BookmarkCollection
                {
                    Name = "💡 Ҳикматли оятлар",
                    Description = "Ҳаёт учун ҳикматлар",
                    CreatedDate = DateTime.Now,
                    DisplayOrder = 3,
                    ColorCode = "#2196F3" // Blue
                },
                new BookmarkCollection
                {
                    Name = "🕌 Намоз ва ибодат",
                    Description = "Намоз ва ибодат ҳақида оятлар",
                    CreatedDate = DateTime.Now,
                    DisplayOrder = 4,
                    ColorCode = "#9C27B0" // Purple
                }
            };

            int createdCount = 0;
            foreach (var collection in sampleCollections)
            {
                // Check if collection with this name already exists
                var existing = await _conn.Table<BookmarkCollection>()
                    .Where(c => c.Name.ToLower() == collection.Name.ToLower())
                    .FirstOrDefaultAsync()
                    .ConfigureAwait(false);
                
                if (existing == null)
                {
                    await _conn.InsertAsync(collection).ConfigureAwait(false);
                    createdCount++;
                    Debug.WriteLine($"Created sample collection: {collection.Name}");
                }
                else
                {
                    Debug.WriteLine($"Sample collection already exists: {collection.Name}");
                }
            }
            
            Debug.WriteLine($"Created {createdCount} new sample collections (skipped {sampleCollections.Length - createdCount} existing)");
            if (createdCount > 0)
            {
                InvalidateBookmarkCollectionsCache();
            }
        }

        /// <summary>
        /// Migrate all favorite ayas to the default favorites collection
        /// </summary>
        public async Task<int> MigrateFavoritesToCollectionAsync(int favoritesCollectionId)
        {
            await EnsureInitializedAsync();
            
            // Get all favorite ayas
            var favorites = await _conn.Table<Aya>()
                .Where(a => a.IsFavorite)
                .ToListAsync();

            Debug.WriteLine($"Found {favorites.Count} favorite ayas to migrate");

            int migratedCount = 0;
            foreach (var fav in favorites)
            {
                var result = await AddAyaToCollectionAsync(fav.Id, favoritesCollectionId);
                if (result > 0)
                {
                    migratedCount++;
                }
            }

            Debug.WriteLine($"Migrated {migratedCount} favorites to collection");
            return migratedCount;
        }

        #endregion

    }
}
