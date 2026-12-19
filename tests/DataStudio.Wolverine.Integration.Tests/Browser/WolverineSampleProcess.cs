using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>
/// <c>samples/DataStudio.Sample.Wolverine</c> running on real Kestrel in a child process, started from its own build output as a reader of <c>samples/</c> would start it, with no connection string: it starts a
/// throwaway PostgreSQL of its own (D18), and Wolverine sends its demo traffic through it. A port of the operating system's choosing, and the child stopped by handle, never by image name.
/// </summary>
/// <remarks>The Marten suite's <c>SampleHost</c>, trimmed to what this suite uses: a socket and not a <c>TestServer</c>, because the failures a browser suite exists to catch are on the far side of the socket.</remarks>
internal sealed class WolverineSampleProcess : IAsyncDisposable
{
    /// <summary>How long the host gets to start its container, build its tables, start Wolverine and answer its landing page: a cold machine pulls an image and compiles the handlers.</summary>
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);

    private static readonly Regex ListeningOn = new(@"Now listening on:\s*(?<url>http://\S+)", RegexOptions.None, TimeSpan.FromSeconds(5));

    private readonly Process process;
    private readonly StringBuilder log = new();
    private readonly Lock logGate = new();
    private readonly TaskCompletionSource<Uri> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private WolverineSampleProcess(Process process) => this.process = process;

    /// <summary>Where the host listens, as an absolute URI with a trailing slash.</summary>
    public Uri BaseAddress { get; private set; } = new("http://127.0.0.1/");

    /// <summary>Everything the host wrote to stdout and stderr.</summary>
    public string Log
    {
        get
        {
            lock (logGate)
            {
                return log.ToString();
            }
        }
    }

    /// <summary>The tail of <see cref="Log" />, which is the part a failure is about.</summary>
    /// <param name="lines">How many lines to keep.</param>
    public string LogTail(int lines = 60)
    {
        string[] all = Log.Split('\n');

        return string.Join('\n', all.Skip(Math.Max(0, all.Length - lines)));
    }

    /// <summary>Starts the sample and waits until it answers its landing page.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<WolverineSampleProcess> StartAsync(CancellationToken cancellationToken = default)
    {
        string assembly = AssemblyPath();

        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(assembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add(assembly);
        startInfo.ArgumentList.Add("--urls");
        startInfo.ArgumentList.Add("http://127.0.0.1:0");

        // Development, and it has to be: this host is started from `bin/`, not from a publish, and ASP.NET Core serves static web assets only in Development.
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";

        // Nothing configured: the zero-config start, in which the sample starts a throwaway PostgreSQL of its own, whatever the shell that started this suite exported.
        startInfo.Environment.Remove("ConnectionStrings__Postgres");

        Process child = Process.Start(startInfo) ?? throw new InvalidOperationException("`dotnet` did not start the sample host.");
        WolverineSampleProcess host = new(child);

        // Synchronous handlers on purpose: an async lambda converted to a DataReceivedEventHandler is an async void with different spelling (hard rule 6).
        child.OutputDataReceived += (_, e) => host.OnLine(e.Data);
        child.ErrorDataReceived += (_, e) => host.OnLine(e.Data);
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();

        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(StartTimeout);

            host.BaseAddress = await host.listening.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            await host.WaitForLandingPageAsync(timeout.Token).ConfigureAwait(false);

            return host;
        }
        catch (Exception exception)
        {
            string captured = host.Log;
            await host.DisposeAsync().ConfigureAwait(false);

            throw new InvalidOperationException("The sample host did not start within " + StartTimeout + ". Its output was:" + Environment.NewLine + captured, exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!process.HasExited)
            {
                // By handle, which is by pid: this is our own child and nothing else is touched. Its container goes with it (Testcontainers' reaper).
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // It exited between the check and the kill.
        }
        finally
        {
            process.Dispose();
        }
    }

    private void OnLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (logGate)
        {
            log.AppendLine(line);
        }

        Match match = ListeningOn.Match(line);

        if (match.Success && Uri.TryCreate(match.Groups["url"].Value.TrimEnd('/') + "/", UriKind.Absolute, out Uri? address))
        {
            listening.TrySetResult(address);
        }
    }

    private async Task WaitForLandingPageAsync(CancellationToken cancellationToken)
    {
        using HttpClient client = new() { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(30) };

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using HttpResponseMessage response = await client.GetAsync(new Uri("/", UriKind.Relative), cancellationToken).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // The socket is bound but the pipeline is not answering yet.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The sample's own build output: its folder under <c>samples/</c>, with the configuration and target framework this assembly runs from.</summary>
    private static string AssemblyPath()
    {
        DirectoryInfo output = new(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string targetFramework = output.Name;
        string configuration = output.Parent?.Name ?? "Debug";
        string root = RepositoryRoot.FullPath;
        string file = "DataStudio.Sample.Wolverine.dll";

        string[] candidates =
        [
            Path.Combine(root, "samples", "DataStudio.Sample.Wolverine", "bin", configuration, targetFramework, file),
            Path.Combine(root, "artifacts", "bin", "DataStudio.Sample.Wolverine", configuration.ToLowerInvariant(), file),
        ];

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("The Wolverine sample host's build output was not found. Build the solution first. Probed: " + string.Join(", ", candidates));
    }
}

/// <summary>The Wolverine sample's addresses, and the log a failing scenario shows.</summary>
/// <param name="process">The running sample host.</param>
internal sealed class SampleSite(WolverineSampleProcess process)
{
    /// <summary>Where the sample mounts the studio.</summary>
    public const string StudioPath = "/studio";

    /// <summary>The sample host.</summary>
    public WolverineSampleProcess Process { get; } = process;

    /// <summary>Where the host is listening, as an absolute URI with a trailing slash.</summary>
    public Uri BaseAddress => Process.BaseAddress;

    /// <summary>An absolute URL under this host.</summary>
    /// <param name="relative">A root-relative path, with or without a leading slash.</param>
    public string Url(string relative) => new Uri(BaseAddress, relative.TrimStart('/')).AbsoluteUri;

    /// <summary>An absolute URL under the Wolverine module: <c>studio/wolverine</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>dead-letters</c>; empty for the Message stores page.</param>
    public string WolverineUrl(string relative = "") => Url(StudioPath + "/wolverine" + (relative.Length == 0 ? string.Empty : "/" + relative.TrimStart('/')));

    /// <summary>The tail of the host's log.</summary>
    /// <param name="lines">How many lines to keep.</param>
    public string LogTail(int lines = 60) => Process.LogTail(lines);
}
