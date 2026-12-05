using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>
/// A database like the sample's, made once per test class in the class's own temporary folder, for the database browser's catalog and row sources: every kind of table SQLite has
/// (a row id, an <c>INTEGER PRIMARY KEY</c>, a composite key, <c>WITHOUT ROWID</c>, <c>STRICT</c>, no declared types at all, a virtual table with its shadow tables, a view, a trigger,
/// generated columns, foreign keys covered and not) and a row of every storage class.
/// </summary>
internal sealed class BrowserDatabase : IDisposable
{
    private readonly TempFolder folder = new();

    public BrowserDatabase(bool analyze = false, bool wal = false)
    {
        Path = TestDatabase.Create(folder, wal: wal);

        using SqliteConnection connection = new(TestDatabase.HostString(Path));
        connection.Open();

        TestDatabase.Execute(connection, "CREATE TABLE seq (id INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT NOT NULL)");
        TestDatabase.Execute(connection, "INSERT INTO seq (label) VALUES ('a'), ('b')");
        TestDatabase.Execute(connection, "CREATE TABLE pairs (a INTEGER, b TEXT, v TEXT, PRIMARY KEY (a, b)) WITHOUT ROWID");
        TestDatabase.Execute(connection, "INSERT INTO pairs VALUES (1, 'x', 'one-x'), (1, 'y', 'one-y'), (2, 'x', 'two-x')");
        TestDatabase.Execute(connection, "CREATE TABLE loose (n INTEGER, label TEXT)");
        TestDatabase.Execute(connection, "INSERT INTO loose VALUES (10, 'ten'), (20, 'twenty'), (30, NULL)");
        TestDatabase.Execute(connection, "CREATE TABLE untyped (k PRIMARY KEY, v)");
        TestDatabase.Execute(connection, "INSERT INTO untyped VALUES (5, 'five'), (6, X'0A0B'), (7.5, NULL), ('s', 1)");
        TestDatabase.Execute(connection, "CREATE TABLE codes (code TEXT PRIMARY KEY, meaning TEXT)");
        TestDatabase.Execute(connection, "INSERT INTO codes VALUES ('007', 'bond'), ('5', 'five'), ('x''y', 'quote')");
        TestDatabase.Execute(connection, "CREATE TABLE blobs (id BLOB PRIMARY KEY, body BLOB, note TEXT)");
        TestDatabase.Execute(connection, "INSERT INTO blobs VALUES (X'00FF10', X'DEADBEEF', 'n')");
        TestDatabase.Execute(connection, "CREATE TABLE strict_t (id INTEGER PRIMARY KEY, s TEXT) STRICT");
        TestDatabase.Execute(connection, "CREATE TABLE g (a INTEGER, b INTEGER GENERATED ALWAYS AS (a * 2) VIRTUAL, c INTEGER GENERATED ALWAYS AS (a * 3) STORED)");
        TestDatabase.Execute(connection, "INSERT INTO g (a) VALUES (1), (2)");
        TestDatabase.Execute(connection, "CREATE TABLE child_covered (id INTEGER PRIMARY KEY, o INTEGER REFERENCES o (id), q INTEGER REFERENCES o)");
        TestDatabase.Execute(connection, "CREATE INDEX ix_child_o ON child_covered (o)");
        TestDatabase.Execute(connection, "CREATE TABLE one_to_one (id INTEGER PRIMARY KEY REFERENCES o (id))");
        TestDatabase.Execute(connection, "CREATE UNIQUE INDEX ux_partial ON loose (label) WHERE label IS NOT NULL");
        TestDatabase.Execute(connection, "CREATE INDEX ix_expr ON loose (lower(label))");
        TestDatabase.Execute(connection, "CREATE VIEW v_t AS SELECT id, x FROM t");
        TestDatabase.Execute(connection, "CREATE TRIGGER trg_t_ai AFTER INSERT ON t BEGIN SELECT 1; END");
        TestDatabase.Execute(connection, "CREATE TRIGGER trg_t_bu BEFORE UPDATE OF x ON t BEGIN SELECT 1; END");
        TestDatabase.Execute(connection, "CREATE TRIGGER trg_v_ii INSTEAD OF INSERT ON v_t BEGIN SELECT 1; END");
        TestDatabase.Execute(connection, "CREATE VIRTUAL TABLE docs USING fts5 (body)");
        TestDatabase.Execute(connection, "INSERT INTO docs (body) VALUES ('hello world')");
        TestDatabase.Execute(connection, "CREATE TABLE shadowed (rowid INTEGER, x TEXT)");

        // Every value type in one column that declares none.
        TestDatabase.Execute(connection, "CREATE TABLE kinds (id INTEGER PRIMARY KEY, v)");
        TestDatabase.Execute(connection, "INSERT INTO kinds VALUES (1, 42), (2, 2.5), (3, 'text'), (4, X'CAFE'), (5, NULL)");

        if (analyze)
        {
            TestDatabase.Execute(connection, "ANALYZE");
        }
    }

    /// <summary>The database file.</summary>
    public string Path { get; }

    /// <summary>The database as the module resolves one.</summary>
    public SqliteDatabase Database => new("browser", TestDatabase.HostString(Path), null);

    public void Dispose() => folder.Dispose();
}
