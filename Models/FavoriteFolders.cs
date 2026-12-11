using Dapper;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;

namespace MediaManager.Models
{
    public class FavoriteFolderItem
    {
        public int FavoriteFolderId { get; set; }
        public string Folder { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// The owner's favorite folders: bookmarks to a gallery, shown at the top of the Favorites page. Separate from
    /// favorite files (Models/Favorites.cs): starring a folder doesn't star the files in it. Folders are stored
    /// normalized ("a/b"); the top folder can't be a favorite. Deleting a folder through the site removes it here.
    /// </summary>
    public static class FavoriteFolders
    {
        private static IDbConnection Db() => new SqlConnection(Constants.Constants._connectionString);
        private static string Norm(string folder) => MediaPaths.NormalizeFolder(folder);

        public static List<FavoriteFolderItem> GetAll()
        {
            using (var db = Db())
                return db.Query<FavoriteFolderItem>("SELECT * FROM FavoriteFolders ORDER BY CreatedAt DESC, FavoriteFolderId DESC").ToList();
        }

        public static FavoriteFolderItem Get(int id)
        {
            using (var db = Db())
                return db.QueryFirstOrDefault<FavoriteFolderItem>("SELECT * FROM FavoriteFolders WHERE FavoriteFolderId = @id", new { id });
        }

        public static bool IsFavorite(string folder)
        {
            using (var db = Db())
                return db.ExecuteScalar<int>("SELECT COUNT(*) FROM FavoriteFolders WHERE Folder = @Folder", new { Folder = Norm(folder) }) > 0;
        }

        public static void Set(string folder, bool favorite)
        {
            using (var db = Db())
            {
                if (favorite)
                    db.Execute(@"
                        IF NOT EXISTS (SELECT 1 FROM FavoriteFolders WHERE Folder = @Folder)
                            INSERT INTO FavoriteFolders (Folder) VALUES (@Folder)", new { Folder = Norm(folder) });
                else
                    db.Execute("DELETE FROM FavoriteFolders WHERE Folder = @Folder", new { Folder = Norm(folder) });
            }
        }

        /// <summary>A folder was deleted: forget it and every folder inside it.</summary>
        public static void RemoveTree(string folder)
        {
            folder = Norm(folder);
            if (folder.Length == 0)
                return;
            string like = folder.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "/%";
            using (var db = Db())
                db.Execute("DELETE FROM FavoriteFolders WHERE Folder = @Folder OR Folder LIKE @Like", new { Folder = folder, Like = like });
        }

        public static void RemoveById(int id)
        {
            using (var db = Db())
                db.Execute("DELETE FROM FavoriteFolders WHERE FavoriteFolderId = @id", new { id });
        }
    }
}
