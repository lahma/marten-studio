using System.Diagnostics;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// The sample as <c>dotnet run</c> starts it: it listens, its database answers, and when it is stopped the way a person stops it, its container is gone. Apart from the browser
/// scenarios because it needs Docker alone, and a process of its own.
/// </summary>
[Collection(FirebirdSample.CollectionName)]
public sealed class SampleHostTests
{
    [FirebirdFact]
    public async Task The_sample_starts_seeds_and_leaves_no_container_when_it_stops()
    {
        await using SampleProcess sample = await FirebirdSample.StartAsync(cancellationToken: TestContext.Current.CancellationToken);

        // The image the sample says it runs and how long its seed took, for whoever runs this at another Firebird.
        TestContext.Current.TestOutputHelper?.WriteLine(sample.Log);

        string container = sample.ContainerId ?? throw new InvalidOperationException("The sample named no container. Log: " + sample.Log);
        (await ContainerExistsAsync(container)).Should().BeTrue("the sample's server runs while it does");

        // The seed's own marks: the largest table has the rows asked for, and the reach test subjects exist.
        SampleDatabase database = SampleDatabase.At(sample.ServerAddress!);
        (await database.StateAsync()).Should().Contain("/0/0/2000/10000/", "the sequences a read would advance stand unused, and the customers and orders are there");

        await sample.StopAsync();

        (await ContainerExistsAsync(container)).Should().BeFalse("stopping the sample removes its container:" + Environment.NewLine + sample.Log);
    }

    private static async Task<bool> ContainerExistsAsync(string id)
    {
        ProcessStartInfo start = new("docker", "ps --all --quiet --filter id=" + id)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("`docker` did not start.");
        string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        return output.Trim().Length > 0;
    }
}

/// <summary>The collection of the tests that start a sample host of their own: never beside another test, since stopping one raises a console signal.</summary>
[CollectionDefinition(FirebirdSample.CollectionName, DisableParallelization = true)]
public sealed class FirebirdSampleHostSerial;
