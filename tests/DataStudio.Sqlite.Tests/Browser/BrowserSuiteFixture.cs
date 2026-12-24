using Microsoft.Playwright;

using DataStudio.Sqlite.Tests.Sample;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. Kept out of the parallel run because the sample is started and
/// stopped with console calls that are process-wide (see <see cref="SqliteSampleHostSerial" />), and a sign-in must never wait behind the rest of the suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqliteBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "SQLite browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Sqlite</c> on real Kestrel over the throwaway folder it makes (no Docker, no configuration: the zero-config <c>dotnet run</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>A snapshot before anybody looks.</b> The sample writes its demo files before it listens, so once it answers they hold everything they will hold. <see cref="Initial" /> is read
/// then, before the test has opened a connection of its own: the sample's folder as the sample left it, which is what "no file appears" is measured against. The studio's first page
/// (the warm-up) is then read through the studio's own read connection, and <see cref="ReadOnlyProof.AssertOnlyReadSidecarsAdded" /> says what that open may have added.
/// <see cref="Before" /> is read after the test's own connections (<see cref="DatabaseFiles.Keeper" />, which stay open for the run) are in place, and the read-never-writes scenario and
/// the fixture's own disposal compare against both after the walk.
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture : BrowserFixture
{
    private SqliteSampleProcess? process;
    private DatabaseFiles.Keeper? keeper;

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>What the sample's folder held once it was seeded, before any page was opened and before the test opened a connection: no file of the test's, none of the studio's.</summary>
    internal DatabaseFiles Initial { get; private set; } = null!;

    /// <summary>What it held once the studio had read the default source and the test's own connections were open: the baseline of the walk.</summary>
    internal DatabaseFiles Before { get; private set; } = null!;

    /// <summary>The test's own connections to the sample's databases.</summary>
    internal DatabaseFiles.Keeper Keeper => keeper ?? throw new InvalidOperationException("The sample's databases were not opened.");

    /// <summary>Reads the sample's folder as it is now.</summary>
    internal DatabaseFiles ReadNow() => DatabaseFiles.Read(Host.Folder, Keeper);

    /// <summary>Starts the sample.</summary>
    protected override async ValueTask StartAsync()
    {
        process = await SqliteSampleProcess.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        Host = new SampleSite(process);

        // Before any connection of the test's own: the folder as the sample left it.
        Initial = DatabaseFiles.Read(Host.Folder, null);

        // The warm-up's page reads the default source through the studio's own read connection, the first to open it.
        await WarmUpAsync(Browser, Host, Host.ModuleUrl(), then: static studio => studio.Page.Locator(".ms-content")
            .Filter(new LocatorFilterOptions { HasText = "Journal mode" })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout }));

        ReadOnlyProof.AssertOnlyReadSidecarsAdded(Initial, DatabaseFiles.Read(Host.Folder, null), "the studio's first read of the default source");

        keeper = new DatabaseFiles.Keeper(Host.Folder);

        // The first PRAGMA data_version attaches the test's connections to their -wal and -shm (made already by the studio's read, or by this): the baseline is taken after that.
        _ = keeper.DataVersions();
        Before = ReadNow();
    }

    /// <summary>
    /// Once the browser is closed, compares the databases with what they held at the start (the whole run is the walk: a read never writes), closes the test's connections and stops the
    /// host the way a person does, so that it removes its folder.
    /// </summary>
    protected override async ValueTask StopAsync()
    {
        Exception? failure = null;

        try
        {
            if (process is not null && keeper is not null)
            {
                DatabaseFiles now = ReadNow();

                ReadOnlyProof.AssertUnchanged(Before, now, "the whole browser run");
                ReadOnlyProof.AssertOnlyReadSidecarsAdded(Initial, now, "the whole browser run");
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        keeper?.Dispose();

        if (process is not null)
        {
            try
            {
                await process.StopAsync();
            }
            finally
            {
                await process.DisposeAsync();
            }
        }

        if (failure is not null)
        {
            throw new InvalidOperationException("The sample's databases changed during the browser run.", failure);
        }
    }
}

/// <summary>The comparisons of two <see cref="DatabaseFiles" />: nothing a read could have changed has changed, and the only files a read adds are the ones D52 accepts.</summary>
internal static class ReadOnlyProof
{
    /// <summary>
    /// The one exception to "a read adds no file" (D52, REVIEW-2B and REVIEW-2F): a read-only open of a database in WAL mode that nobody holds open makes the <b>shared-memory index
    /// <c>-shm</c></b> and an <b>empty <c>-wal</c></b> beside it (SQLite's own, so that a reader can find the log), and leaves them. Nothing else is added, and nothing is removed.
    /// </summary>
    /// <param name="initial">The folder as the sample left it, before any read.</param>
    /// <param name="after">The folder now.</param>
    /// <param name="walk">What was done between the two, for the failure message.</param>
    public static void AssertOnlyReadSidecarsAdded(DatabaseFiles initial, DatabaseFiles after, string walk)
    {
        after.Files.Where(x => !initial.Files.Contains(x, StringComparer.Ordinal)).Where(x => !IsReadOnlyOpenSidecar(x, initial, after)).Should().BeEmpty(
            "the only files a read may add are the -shm and the empty -wal a read-only open of a WAL database makes (D52), and every other new file is a write, during " + walk);
        initial.Files.Where(x => !after.Files.Contains(x, StringComparer.Ordinal)).Should().BeEmpty("no file the sample made may go during " + walk);
        after.Hashes.Should().BeEquivalentTo(initial.Hashes, "no .db file may change a byte and none may appear during " + walk);
    }

    private static bool IsReadOnlyOpenSidecar(string name, DatabaseFiles initial, DatabaseFiles after)
    {
        if (name.EndsWith(".db-wal", StringComparison.Ordinal))
        {
            return initial.WalModeDatabases.Contains(name[..^4]) && after.WalSizes.TryGetValue(name, out long length) && length == 0;
        }

        return name.EndsWith(".db-shm", StringComparison.Ordinal) && initial.WalModeDatabases.Contains(name[..^4]);
    }

    /// <summary>Fails when <paramref name="after" /> differs from <paramref name="before" /> in any of its four parts.</summary>
    /// <param name="before">The snapshot taken before the walk.</param>
    /// <param name="after">The snapshot taken after it.</param>
    /// <param name="walk">What was done between the two, for the failure message.</param>
    public static void AssertUnchanged(DatabaseFiles before, DatabaseFiles after, string walk)
    {
        after.Files.Should().Equal(before.Files, "no file the sample names but has not created may appear, and none may go, during " + walk);
        after.Hashes.Should().BeEquivalentTo(before.Hashes, "every database file has the same bytes after " + walk);
        after.WalSizes.Should().BeEquivalentTo(before.WalSizes, "every -wal is as big as it was after " + walk);
        after.DataVersions.Should().BeEquivalentTo(before.DataVersions, "no other connection committed a write (PRAGMA data_version) during " + walk);
    }
}
