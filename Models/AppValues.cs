using Dapper;
using System.Data;
using System.Data.SqlClient;

namespace MediaManager.Models
{
    /// <summary>Small site-wide values the owner sets in the app (dbo.AppValues), stored per site in its database.</summary>
    public static class AppValues
    {
        /// <summary>Caption style notes sent with every caption Suggest (Models/CaptionWriter.cs).</summary>
        public const string CaptionStyleNotes = "CaptionStyleNotes";

        public const int MaxLength = 4000;

        /// <summary>The value, or "" if it was never set.</summary>
        public static string Get(string name)
        {
            using (IDbConnection db = new SqlConnection(Constants.Constants._connectionString))
                return db.QueryFirstOrDefault<string>("SELECT Value FROM AppValues WHERE Name = @name", new { name }) ?? "";
        }

        public static void Set(string name, string value)
        {
            value = (value ?? "").Trim();
            if (value.Length > MaxLength)
                value = value.Substring(0, MaxLength);

            using (IDbConnection db = new SqlConnection(Constants.Constants._connectionString))
                db.Execute(@"
                    UPDATE AppValues SET Value = @value, UpdatedAt = SYSDATETIME() WHERE Name = @name;
                    IF @@ROWCOUNT = 0
                        INSERT INTO AppValues (Name, Value) VALUES (@name, @value);", new { name, value });
        }
    }
}
