using System.IO;
using Microsoft.Data.Sqlite;

namespace PhotoAnalyzer.Implementations
{
    // Single choke point for opening SQLite connections so every album database
    // (faces.db and its stores) and the people catalog get one consistent profile:
    //   - WAL journal: the single writer never blocks readers, and there is no
    //     rollback journal to create/delete on every commit.
    //   - synchronous=NORMAL: in WAL mode a commit skips the per-commit fsync.
    //     These are caches/derived indexes that a re-run rebuilds, so losing the
    //     last transaction on a power cut is acceptable; durability of originals
    //     (the photos themselves) is unaffected.
    //   - temp_store=MEMORY, busy_timeout: faster temp op + concurrent connections
    //     on one file wait instead of throwing SQLITE_BUSY.
    internal static class AlbumDb
    {
        public static SqliteConnection Open(string databasePath)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (directory != null) Directory.CreateDirectory(directory);

            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            connection.Open();
            ApplyPragmas(connection);
            return connection;
        }

        public static void ApplyPragmas(SqliteConnection connection)
        {
            Execute(connection, "PRAGMA journal_mode=WAL;");
            Execute(connection, "PRAGMA synchronous=NORMAL;");
            Execute(connection, "PRAGMA temp_store=MEMORY;");
            Execute(connection, "PRAGMA busy_timeout=5000;");
        }

        private static void Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
    }
}
