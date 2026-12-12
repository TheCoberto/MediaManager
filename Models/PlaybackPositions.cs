using Dapper;
using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;

namespace MediaManager.Models
{
    /// <summary>
    /// Where you stopped in a long video or audio file (dbo.PlaybackPositions, one row per file), so its View page
    /// picks up there on any device. The page saves the position now and then while it plays and when you leave;
    /// finishing it (or stopping in the last few seconds) forgets it. Owner only.
    /// Rename / Move / Delete through the site keep it with the file (MediaController), like view counts.
    /// Never throws: a database without the table (SQL\Schema.sql not applied yet) just doesn't remember.
    /// </summary>
    public static class PlaybackPositions
    {
        /// <summary>Shorter files start from the beginning every time.</summary>
        public const double MinLengthSeconds = 180;

        private static IDbConnection Db() => new SqlConnection(Constants.Constants._connectionString);
        private static string Norm(string folder) => MediaPaths.NormalizeFolder(folder);

        /// <summary>Seconds into the file where you stopped, or 0.</summary>
        public static double Get(string folder, string fileName)
        {
            return Query(db => db.ExecuteScalar<double?>(
                "SELECT Seconds FROM PlaybackPositions WHERE FileName = @FileName AND Folder = @Folder",
                new { Folder = Norm(folder), FileName = fileName }) ?? 0, 0);
        }

        /// <summary>Remembers the position; 0 (or less) forgets it.</summary>
        public static void Save(string folder, string fileName, double seconds)
        {
            if (seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                Forget(folder, fileName);
                return;
            }
            Run(db => db.Execute(@"
                UPDATE PlaybackPositions SET Seconds = @Seconds, UpdatedAt = SYSDATETIME()
                    WHERE FileName = @FileName AND Folder = @Folder;
                IF @@ROWCOUNT = 0
                    INSERT INTO PlaybackPositions (Folder, FileName, Seconds) VALUES (@Folder, @FileName, @Seconds);",
                new { Folder = Norm(folder), FileName = fileName, Seconds = seconds }));
        }

        public static void Rename(string folder, string oldName, string newName)
        {
            Run(db => db.Execute("UPDATE PlaybackPositions SET FileName = @NewName WHERE FileName = @OldName AND Folder = @Folder",
                new { Folder = Norm(folder), OldName = oldName, NewName = newName }));
        }

        public static void Move(string folder, string fileName, string newFolder, string newName)
        {
            Run(db => db.Execute("UPDATE PlaybackPositions SET Folder = @NewFolder, FileName = @NewName WHERE FileName = @FileName AND Folder = @Folder",
                new { Folder = Norm(folder), FileName = fileName, NewFolder = Norm(newFolder), NewName = newName }));
        }

        public static void Forget(string folder, string fileName)
        {
            Run(db => db.Execute("DELETE FROM PlaybackPositions WHERE FileName = @FileName AND Folder = @Folder",
                new { Folder = Norm(folder), FileName = fileName }));
        }

        private static void Run(Action<IDbConnection> action) => Query(db => { action(db); return 0; }, 0);

        private static T Query<T>(Func<IDbConnection, T> query, T fallback)
        {
            try
            {
                using (var db = Db())
                    return query(db);
            }
            catch (SqlException ex)
            {
                Debug.WriteLine("PlaybackPositions: " + ex.Message);
                return fallback;
            }
        }
    }
}
