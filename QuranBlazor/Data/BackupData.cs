namespace QuranBlazor.Data
{
    public class BackupData
    {
        public List<NoteBackup> Notes { get; set; }
        public List<FavoriteBackup> Favorites { get; set; }
        public List<BookmarkCollectionBackup> Collections { get; set; }
        public string Bookmark { get; set; }
        public string ExportDate { get; set; }
        public string AppVersion { get; set; }
    }

    public class NoteBackup
    {
        public int SuraId { get; set; }
        public int AyaId { get; set; }
        public string Title { get; set; }
        public string Content { get; set; }
    }

    public class FavoriteBackup
    {
        public int SuraId { get; set; }
        public int AyaId { get; set; }
        public string SuraName { get; set; }
        public string Text { get; set; }
    }

    public class BookmarkCollectionBackup
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public DateTime CreatedDate { get; set; }
        public int DisplayOrder { get; set; }
        public string ColorCode { get; set; }
        public List<CollectionAyaBackup> Ayas { get; set; }
    }

    public class CollectionAyaBackup
    {
        public int SuraId { get; set; }
        public int AyaId { get; set; }
        public DateTime AddedDate { get; set; }
        public string Notes { get; set; }
    }
}
