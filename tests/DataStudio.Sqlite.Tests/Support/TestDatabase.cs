using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>The host's side of a test: makes a SQLite file and the connection strings a host would write for it.</summary>
internal static class TestDatabase
{
    /// <summary>Makes a database with <c>o</c> and <c>t</c> (an index and a foreign key between them) and 100 rows in <c>t</c>; <paramref name="wal" /> chooses its journal mode.</summary>
    public static string Create(TempFolder folder, string name = "host.db", bool wal = false)
    {
        string path = folder.File(name);

        using SqliteConnection connection = new(HostString(path));
        connection.Open();

        Execute(connection, wal ? "PRAGMA journal_mode = WAL" : "PRAGMA journal_mode = DELETE");
        Execute(connection, "CREATE TABLE o (id INTEGER PRIMARY KEY, name TEXT)");
        Execute(connection, "CREATE TABLE t (id INTEGER PRIMARY KEY, x TEXT, owner INTEGER REFERENCES o (id))");
        Execute(connection, "CREATE INDEX ix_t_x ON t (x)");
        Execute(connection, "INSERT INTO o (name) VALUES ('one')");

        using SqliteTransaction transaction = connection.BeginTransaction();
        for (int i = 0; i < 100; i++)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO t (x, owner) VALUES ($x, 1)";
            command.Parameters.AddWithValue("$x", "row" + (i % 10));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return path;
    }

    /// <summary>The connection string a host writes for <paramref name="path" />: read-write, and not pooled, so the test controls when a file is released.</summary>
    public static string HostString(string path) => "Data Source=" + path + ";Pooling=False";

    public static void Execute(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public static long Scalar(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Runs <paramref name="sql" /> to its end and counts the rows it answered.</summary>
    public static int Run(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();

        int rows = 0;
        while (reader.Read())
        {
            rows++;
        }

        return rows;
    }

    /// <summary>The bytes of every file of <paramref name="path" />'s database that exists: the file, its journal and its WAL (not the shared-memory file, which readers write).</summary>
    public static IReadOnlyDictionary<string, string> Fingerprint(string path)
    {
        Dictionary<string, string> files = [];

        foreach (string candidate in new[] { path, path + "-wal", path + "-journal" })
        {
            if (File.Exists(candidate))
            {
                // Shared for reading: the host's own connection may hold the file open.
                using FileStream stream = new(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                files[Path.GetFileName(candidate)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            }
        }

        return files;
    }
}
