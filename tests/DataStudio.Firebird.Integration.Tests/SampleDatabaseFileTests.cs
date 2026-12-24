using Microsoft.Extensions.Configuration;

using DataStudio.Sample.Firebird;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// The sample's <c>--file</c>: the header it reads to choose the server, the command line, and a database of the default server's opened again as a copy on a throwaway server
/// of the sample's own, with the file left as it was.
/// </summary>
public sealed class SampleDatabaseFileTests(DefaultFirebird server) : IClassFixture<DefaultFirebird>
{
    [Theory]
    [InlineData(0x800C, 0, "firebirdsql/firebird:3.0.14")]
    [InlineData(0x800C, 2, "firebirdsql/firebird:3.0.14")]
    [InlineData(0x800D, 0, "firebirdsql/firebird:4.0.7")]
    [InlineData(0x800D, 1, "firebirdsql/firebird:5.0.4")]
    [InlineData(0x800B, 2, null)]
    [InlineData(0x800E, 0, null)]
    public async Task The_header_says_which_server_reads_the_file(int version, int minor, string? image)
    {
        byte[] page = new byte[1024];
        page[0] = 1;
        page[18] = (byte)version;
        page[19] = (byte)(version >> 8);
        page[64] = (byte)minor;

        using TemporaryFile file = new();
        await File.WriteAllBytesAsync(file.Path, page, TestContext.Current.CancellationToken);

        DatabaseFileHeader header = DatabaseFileHeader.Read(file.Path);

        header.Should().Be(new DatabaseFileHeader(version & 0x7FFF, minor));
        header.Image.Should().Be(image);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a database, and longer than the sixty-six bytes of a header that the sample reads of a file")]
    public async Task A_file_that_is_no_database_is_said(string content)
    {
        using TemporaryFile file = new();
        await File.WriteAllTextAsync(file.Path, content, TestContext.Current.CancellationToken);

        FluentActions.Invoking(() => DatabaseFileHeader.Read(file.Path))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("is not a Firebird database");
    }

    [Fact]
    public void A_file_that_is_not_there_is_said()
    {
        using TemporaryFile file = new();

        FluentActions.Invoking(() => DatabaseFileHeader.Read(file.Path))
            .Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("could not read the database file");
    }

    [Theory]
    [InlineData("--file", @"C:\copies\shop.fdb")]
    [InlineData("--FILE=C:\\copies\\shop.fdb")]
    public void The_command_line_names_the_file(params string[] args)
    {
        SampleSettings settings = SampleSettings.Read(new ConfigurationBuilder().AddCommandLine(SampleSettings.HostArguments(args)).Build());

        settings.DatabaseFile.Should().Be(@"C:\copies\shop.fdb");
        settings.Image.Should().BeNull();
    }

    [Fact]
    public void A_file_and_a_servers_database_together_are_refused()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SAMPLE_FIREBIRD"] = "Database=shop", ["SAMPLE_FIREBIRD_FILE"] = "shop.fdb" })
            .Build();

        FluentActions.Invoking(() => SampleSettings.Read(configuration)).Should().Throw<InvalidOperationException>();
    }

    [FirebirdFact]
    public async Task The_sample_opens_a_copy_of_the_file_and_leaves_the_file_as_it_was()
    {
        TestDatabase database = await server.CreateDatabaseAsync("samplefile");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table kept (id int)");
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into kept values (42)");

        using TemporaryFile file = new();
        await File.WriteAllBytesAsync(file.Path, await server.ReadFileAsync(database.Path), TestContext.Current.CancellationToken);
        byte[] before = await File.ReadAllBytesAsync(file.Path, TestContext.Current.CancellationToken);

        SampleSettings settings = SampleSettings.Read(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SAMPLE_FIREBIRD_FILE"] = file.Path })
            .Build());

        await using SampleFirebird sample = await SampleFirebird.StartAsync(settings, TestContext.Current.CancellationToken);

        sample.IsOurs.Should().BeFalse();
        sample.Console.Should().BeNull();
        sample.Reporting.Should().BeNull();
        sample.Server!.Image.Should().Be(DatabaseFileHeader.Read(file.Path).Image);
        (await FirebirdServer.ScalarAsync(sample.Main + ";Pooling=false", "select id from kept")).Should().Be(42);

        // The copy is the server's to write to, as any database it opens.
        await FirebirdServer.ExecuteAsync(sample.Main + ";Pooling=false", "insert into kept values (43)");

        (await File.ReadAllBytesAsync(file.Path, TestContext.Current.CancellationToken)).Should().Equal(before);
    }

    // A path of one test's own in the temporary folder, removed with it.
    private sealed class TemporaryFile : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio-file-" + Guid.NewGuid().ToString("N") + ".fdb");

        public void Dispose() => File.Delete(Path);
    }
}
