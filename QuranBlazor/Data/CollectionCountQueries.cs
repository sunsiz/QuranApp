using SQLite;

namespace QuranBlazor.Data
{
    internal static class CollectionCountQueries
    {
        internal static async Task<Dictionary<int, int>> GetCountsAsync(SQLiteAsyncConnection connection)
        {
            var counts = await connection.QueryAsync<CollectionAyaCount>(
                "SELECT CollectionId, COUNT(*) AS Count FROM AyaBookmarkCollection GROUP BY CollectionId")
                .ConfigureAwait(false);
            return counts.ToDictionary(c => c.CollectionId, c => c.Count);
        }

        private class CollectionAyaCount
        {
            public int CollectionId { get; set; }
            public int Count { get; set; }
        }
    }
}
