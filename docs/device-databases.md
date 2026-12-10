# Databases from a phone or tablet

An application on a phone or tablet (a .NET MAUI app, say) that keeps its data in SQLite, through `Microsoft.Data.Sqlite` or through [Fisher](fisher.md), can be looked at in Data Studio.
**The studio runs on your desktop, over a copy of the app's database; it never runs on the device.** It is an ASP.NET Core application, and there is no ASP.NET Core shared framework for
Android to run it on.

How the copy is taken decides whether what the studio shows is true. An app that uses Fisher keeps its file in WAL mode (Fisher's default), so some of its newest rows are in the `-wal` file
beside the `.db`, and a copy of the `.db` alone silently lacks them.

## Taking the copy

Best first.

**1. The app exports it itself, with `VACUUM INTO`.** It works in a release build, on any device, and gives **one consistent file in rollback-journal mode**: every committed row, no sidecar files, and
`PRAGMA user_version` and `application_id` kept. The app opens its own database file with a normal connection (not a read-only one) and writes the copy to a folder the user can share:

```csharp
// Illustrative, not compiled: the application's own code, in a debug or support menu.
public static async Task<string> ExportSnapshotAsync(string databasePath, CancellationToken cancellationToken)
{
    string folder = Path.Combine(FileSystem.CacheDirectory, "snapshots");
    Directory.CreateDirectory(folder);

    // VACUUM INTO needs a file that does not exist yet, or an empty one.
    string target = Path.Combine(folder, $"app-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");

    await using SqliteConnection connection = new($"Data Source={databasePath};Pooling=False");
    await connection.OpenAsync(cancellationToken);

    await using SqliteCommand command = connection.CreateCommand();
    command.CommandText = "VACUUM INTO $path";            // the path is a parameter, never concatenated
    command.Parameters.AddWithValue("$path", target);
    await command.ExecuteNonQueryAsync(cancellationToken);

    return target;
}
```

Share the file through the platform's share sheet (`Share.Default.RequestAsync(new ShareFileRequest(...))` in MAUI) or pull it with `adb`. If the app encrypts its database (SQLCipher or similar), the
connection needs the key and the copy is encrypted too, unless the app exports it another way; the studio never holds a key.

**2. `adb`, on a debuggable build or an emulator.** Stop the app first, so nothing commits between the files, and copy the database and its sidecars (a sidecar that does not exist is fine):

```shell
adb shell am force-stop <package>
adb exec-out run-as <package> cat files/<name>.db     > <name>.db
adb exec-out run-as <package> cat files/<name>.db-wal > <name>.db-wal
adb exec-out run-as <package> cat files/<name>.db-shm > <name>.db-shm
```

Run these from `cmd.exe` or a POSIX shell: Windows PowerShell 5.1 re-encodes what it redirects and corrupts the file. `files/` is where MAUI's `FileSystem.AppDataDirectory` is on Android.
`run-as` works for debuggable apps only. On a rooted device, or an emulator image without Google Play, `adb pull /data/data/<package>/files/<name>.db` and Android Studio's Device Explorer reach the same
files, and need the same `-wal` and `-shm`.

Three files taken one after another are still a WAL file, not a consistent copy: **make one file of them on the desktop.** Put them in a scratch folder, open `<name>.db` with a normal connection
(read-only would not let SQLite replay the `-wal`) and run `VACUUM INTO`, with `sqlite3 scratch/<name>.db "VACUUM INTO 'snapshots/<name>.db'"` or the snippet above. The result is the file of option 1.

## What not to do

The probe behind this list: SQLite 3.53 through `Microsoft.Data.Sqlite` 10.0.15, a WAL database with 100 rows committed and not checkpointed (the `-wal` holds them), each copy opened the way the
SQLite module opens a file (`Mode=ReadOnly`).

- **Do not copy the `.db` alone.** It showed **0 of 100 rows**, with no error. Opening it also wrote `-shm` and `-wal` files beside the copy.
- **Do not use `immutable=1` on a file that has or had a `-wal`.** SQLite then ignores the WAL: 0 of 100 rows again, and the journal mode reads as `delete`.
- **Do not run a projection daemon in the studio host.** A daemon catches projections up on the copy and rewrites `fi_event_progression`, which hides the very state you came to see. Without one, the
  studio's daemon state is "unknown" and the numbers are the file's.
- **Do not write a file back to a device.** The studio never writes to a SQLite database, and a modified file pushed over a running app's WAL races it. Seed test data with the app's own code and push
  the finished file with the app stopped.
- **Do not read Auto Backup.** It is not a way to extract a database: a developer cannot read the backup.

## Opening it

**The SQLite module alone** reads any SQLite file and needs no app code. Register a data source for the copy, or list a folder of copies as a source of the host's own; the
[SQLite sample](../samples/DataStudio.Sample.Sqlite/README.md) does the second (`DataStudioSqliteSample:SnapshotFolder`, `SampleSnapshotFolder.cs`), one database per `*.db` or `*.sqlite` file, the file's
name its name ([sources](sqlite.md#sources-what-it-browses)). A host brings its own native SQLite, as the sample does.

**The Fisher module** needs the app's store configuration, because the documents, events, projections and tenants it shows come from `StoreOptions`, not from the file. So:

- Keep the `StoreOptions` setup (document mappings, event types, tag types, projections, the schema and store names, serialization) in **a class library** that both the app and a desktop host call,
  say `AppStore.Configure(StoreOptions options, string path)`. Written inline in the app, the desktop host must duplicate it and the duplicate drifts.
- **Pin the host to the app's Fisher and `Microsoft.Data.Sqlite` versions** (central package versions in the shared project). A host on a newer Fisher than the app reports differences the app's version never
  had.
- Set `AutoCreate.None` and register **no daemon**. The module never provisions anything on a read ([fisher.md](fisher.md)); the setting keeps the host's own code from doing it either.
- A .NET 11 app's library targets `net11.0`, so the host does too. Data Studio's `net10.0` packages run on the .NET 11 shared framework ([setup.md](setup.md#hosting-notes)).

The [Fisher sample](../samples/DataStudio.Sample.Fisher/README.md) shows the shape: `DataStudioFisherSample:Snapshot` names one Fisher file, and the host opens it with its demo's configuration, no seeding,
no schema and no daemon.

The Schema page then answers the question this setup is best at: whether the migration the *current* options would apply on first launch changes an older user's file, and how.

> [!WARNING]
> **A read-only open of a WAL copy writes beside it.** SQLite needs a `-shm` file (and creates an empty `-wal`) to read a database whose header says WAL, so the copy's folder must be writable. Its data
> is not changed. A `VACUUM INTO` copy is in rollback-journal mode and writes nothing, which is one more reason to take it.

## The copy is a user's data

A snapshot holds what the user's app holds: document JSON, event bodies and the metadata columns (user name, headers, correlation ids). **The SQLite and Fisher modules redact nothing in a row.** Keep
snapshots in a folder only the people who may read them can open, name each by ticket or device rather than by person, and delete them when the work is done. A host that reads a folder of them is a
host that shows all of them to whoever its authorization admits ([authorization.md](authorization.md)).
