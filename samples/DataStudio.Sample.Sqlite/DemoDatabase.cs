using System.Globalization;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sample.Sqlite;

/// <summary>
/// The demo's databases, written into the throwaway folder the sample made and nowhere else: one demo database with every kind of object the studio draws, three small tenant files and a
/// shared-cache memory database. Deterministic - no clock, no random - so every start writes the same bytes' worth of rows.
/// </summary>
internal static class DemoDatabase
{
    /// <summary>The first day of the demo's orders.</summary>
    private static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The names of the three tenant files, without the extension: what <see cref="SampleTenantDatabases" /> lists.</summary>
    public static readonly string[] TenantNames = ["tenant-a", "tenant-b", "tenant-c"];

    /// <summary>The rows each tenant holds, so that the three differ in size.</summary>
    private static readonly int[] TenantRows = [20, 80, 300];

    /// <summary>The connection string the application would write for the demo file.</summary>
    public static string ConnectionString(string path) => "Data Source=" + path + ";Foreign Keys=True";

    /// <summary>The path of the demo database in <paramref name="folder" />.</summary>
    public static string DemoPath(string folder) => Path.Combine(folder, "demo.db");

    /// <summary>The path of a tenant's file in <paramref name="folder" />.</summary>
    public static string TenantPath(string folder, string name) => Path.Combine(folder, name + ".db");

    /// <summary>Writes the demo database: WAL mode, a few thousand rows, one of each kind of object, and the statistics <c>ANALYZE</c> keeps.</summary>
    public static void WriteDemo(string path)
    {
        using SqliteConnection connection = new("Data Source=" + path + ";Pooling=False");
        connection.Open();

        Execute(connection, "PRAGMA journal_mode = WAL");
        Execute(connection, "PRAGMA foreign_keys = ON");

        Execute(connection, """
            CREATE TABLE customers (
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                email TEXT NOT NULL UNIQUE,
                country TEXT NOT NULL,
                created_at TEXT NOT NULL
            )
            """);

        // STRICT, with a generated column: the types SQLite enforces, and a column computed from its row.
        Execute(connection, """
            CREATE TABLE products (
                id INTEGER PRIMARY KEY,
                sku TEXT NOT NULL UNIQUE,
                name TEXT NOT NULL,
                description TEXT NOT NULL,
                price_cents INTEGER NOT NULL,
                price_with_tax_cents INTEGER GENERATED ALWAYS AS (price_cents + price_cents * 24 / 100) VIRTUAL
            ) STRICT
            """);

        // AUTOINCREMENT, so that sqlite_sequence exists.
        Execute(connection, """
            CREATE TABLE orders (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                customer_id INTEGER NOT NULL REFERENCES customers (id),
                placed_at TEXT NOT NULL,
                status TEXT NOT NULL
            )
            """);

        // WITHOUT ROWID, with a composite primary key.
        Execute(connection, """
            CREATE TABLE order_lines (
                order_id INTEGER NOT NULL REFERENCES orders (id),
                line_no INTEGER NOT NULL,
                product_id INTEGER NOT NULL REFERENCES products (id),
                quantity INTEGER NOT NULL,
                unit_price_cents INTEGER NOT NULL,
                PRIMARY KEY (order_id, line_no)
            ) WITHOUT ROWID
            """);

        Execute(connection, "CREATE TABLE order_audit (id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL, action TEXT NOT NULL, at TEXT NOT NULL)");

        Execute(connection, "CREATE INDEX ix_orders_customer ON orders (customer_id)");
        Execute(connection, "CREATE INDEX ix_order_lines_product ON order_lines (product_id)");

        Execute(connection, """
            CREATE VIEW order_totals AS
            SELECT o.id AS order_id, o.customer_id, o.status, sum(l.quantity * l.unit_price_cents) AS total_cents
            FROM orders o JOIN order_lines l ON l.order_id = o.id
            GROUP BY o.id
            """);

        Execute(connection, """
            CREATE TRIGGER trg_orders_audit AFTER INSERT ON orders
            BEGIN
                INSERT INTO order_audit (order_id, action, at) VALUES (NEW.id, 'created', NEW.placed_at);
            END
            """);

        // FTS5: its shadow tables (product_search_data, _idx, _content, _docsize, _config) are what the Storage page flags.
        Execute(connection, "CREATE VIRTUAL TABLE product_search USING fts5 (name, description)");

        using SqliteTransaction transaction = connection.BeginTransaction();

        for (int i = 1; i <= 200; i++)
        {
            Execute(connection, transaction, "INSERT INTO customers (id, name, email, country, created_at) VALUES ($id, $name, $email, $country, $at)",
                ("$id", i), ("$name", "Customer " + i.ToString(CultureInfo.InvariantCulture)), ("$email", "customer" + i.ToString(CultureInfo.InvariantCulture) + "@example.test"),
                ("$country", Countries[i % Countries.Length]), ("$at", Day(i % 365)));
        }

        for (int i = 1; i <= 100; i++)
        {
            string name = Adjectives[i % Adjectives.Length] + " " + Nouns[i % Nouns.Length];
            string description = "A " + name.ToLowerInvariant() + " number " + i.ToString(CultureInfo.InvariantCulture) + ", made for everyday use.";

            Execute(connection, transaction, "INSERT INTO products (id, sku, name, description, price_cents) VALUES ($id, $sku, $name, $description, $price)",
                ("$id", i), ("$sku", "SKU-" + i.ToString("D4", CultureInfo.InvariantCulture)), ("$name", name), ("$description", description), ("$price", 500 + (i * 137 % 9000)));

            Execute(connection, transaction, "INSERT INTO product_search (rowid, name, description) VALUES ($id, $name, $description)",
                ("$id", i), ("$name", name), ("$description", description));
        }

        for (int order = 1; order <= 1500; order++)
        {
            Execute(connection, transaction, "INSERT INTO orders (customer_id, placed_at, status) VALUES ($customer, $at, $status)",
                ("$customer", 1 + (order * 7 % 200)), ("$at", Day(order % 365)), ("$status", Statuses[order % Statuses.Length]));

            int lines = 1 + (order % 4);

            for (int line = 1; line <= lines; line++)
            {
                int product = 1 + ((order * 13) + (line * 29)) % 100;

                Execute(connection, transaction, "INSERT INTO order_lines (order_id, line_no, product_id, quantity, unit_price_cents) VALUES ($order, $line, $product, $quantity, $price)",
                    ("$order", order), ("$line", line), ("$product", product), ("$quantity", 1 + (order + line) % 5), ("$price", 500 + (product * 137 % 9000)));
            }
        }

        transaction.Commit();

        // Last, so that sqlite_stat1 exists and the studio's estimates have something to estimate from.
        Execute(connection, "ANALYZE");
    }

    /// <summary>Writes a tenant's file: a small schema of its own, <paramref name="rows" /> notes in it.</summary>
    public static void WriteTenant(string path, int rows)
    {
        using SqliteConnection connection = new("Data Source=" + path + ";Pooling=False");
        connection.Open();

        Execute(connection, "CREATE TABLE members (id INTEGER PRIMARY KEY, name TEXT NOT NULL)");
        Execute(connection, "CREATE TABLE notes (id INTEGER PRIMARY KEY, member_id INTEGER NOT NULL REFERENCES members (id), title TEXT NOT NULL, body TEXT NOT NULL)");
        Execute(connection, "CREATE INDEX ix_notes_member ON notes (member_id)");

        using SqliteTransaction transaction = connection.BeginTransaction();

        for (int i = 1; i <= 5; i++)
        {
            Execute(connection, transaction, "INSERT INTO members (id, name) VALUES ($id, $name)", ("$id", i), ("$name", "Member " + i.ToString(CultureInfo.InvariantCulture)));
        }

        for (int i = 1; i <= rows; i++)
        {
            Execute(connection, transaction, "INSERT INTO notes (id, member_id, title, body) VALUES ($id, $member, $title, $body)",
                ("$id", i), ("$member", 1 + i % 5), ("$title", "Note " + i.ToString(CultureInfo.InvariantCulture)), ("$body", new string((char) ('a' + i % 26), 40 + i % 60)));
        }

        transaction.Commit();
    }

    /// <summary>Writes every tenant file into <paramref name="folder" />.</summary>
    public static void WriteTenants(string folder)
    {
        for (int i = 0; i < TenantNames.Length; i++)
        {
            WriteTenant(TenantPath(folder, TenantNames[i]), TenantRows[i]);
        }
    }

    /// <summary>Seeds the shared-cache memory database the sample keeps alive: one table.</summary>
    public static void WriteCache(SqliteConnection keeper)
    {
        Execute(keeper, "CREATE TABLE cache_entries (key TEXT PRIMARY KEY, value TEXT NOT NULL, expires_at TEXT NOT NULL)");

        using SqliteTransaction transaction = keeper.BeginTransaction();

        for (int i = 1; i <= 25; i++)
        {
            Execute(keeper, transaction, "INSERT INTO cache_entries (key, value, expires_at) VALUES ($key, $value, $at)",
                ("$key", "entry:" + i.ToString(CultureInfo.InvariantCulture)), ("$value", "value " + i.ToString(CultureInfo.InvariantCulture)), ("$at", Day(300 + i)));
        }

        transaction.Commit();
    }

    private static readonly string[] Countries = ["FI", "SE", "NO", "DK", "EE", "DE", "NL", "FR"];
    private static readonly string[] Adjectives = ["Sturdy", "Compact", "Portable", "Classic", "Modern", "Quiet", "Bright", "Folding", "Heavy", "Light"];
    private static readonly string[] Nouns = ["Lamp", "Chair", "Table", "Kettle", "Backpack", "Notebook", "Speaker", "Blanket", "Shelf", "Mug"];
    private static readonly string[] Statuses = ["new", "paid", "shipped", "delivered", "cancelled"];

    private static string Day(int offset) => Epoch.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Execute(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }
}
