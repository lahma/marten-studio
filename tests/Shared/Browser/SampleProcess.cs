using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Tests.Browser;

/// <summary>What a suite's sample is and how it is started: data <see cref="SampleProcess" /> reads.</summary>
/// <param name="Project">The project's folder and assembly name under <c>samples/</c>.</param>
internal sealed record SampleStart(string Project)
{
    /// <summary>How long the host gets to listen and answer its landing page: a cold one pulls an image and seeds.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>How long it gets to exit once <see cref="SampleProcess.StopAsync" /> has asked it to.</summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The sample's own switches. They go before <c>--urls</c>, so that a switch that swallowed the token after it would show.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Variables of the child's environment: a value sets one, <see langword="null" /> removes what the shell that started the suite exported.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();
}

/// <summary>
/// A sample host running on real Kestrel in a child process, started from its own build output as a reader of <c>samples/</c> would start it: a port of the operating system's
/// choosing, its output kept, and the child ended by handle, never by image name.
/// </summary>
/// <remarks>
/// <para>
/// <b>A socket, not a <c>TestServer</c>.</b> A Blazor circuit needs something for a browser to connect to and for SignalR to negotiate over, and the failures a browser suite exists
/// for are on the far side of that socket.
/// </para>
/// <para>
/// <b>Two ways to end it.</b> <see cref="StopAsync" /> stops it the way a person does (Ctrl+C, SIGTERM on Unix), for a sample that removes its folder or container as it stops, which a
/// kill never reaches; a suite that uses it must not run that test beside another, since the console signal is process-wide. <see cref="DisposeAsync" />, the safety net, kills the
/// process tree. On Windows the child also belongs to a job that kills it when this process ends however it ends.
/// </para>
/// </remarks>
internal sealed class SampleProcess : IAsyncDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(4);

    /// <summary>What the host logs, at Information, the moment it is asked to stop.</summary>
    private const string ShuttingDown = "Application is shutting down";

    private static readonly Regex ListeningOn = new(@"Now listening on:\s*(?<url>http://\S+)", RegexOptions.None, TimeSpan.FromSeconds(5));

    private readonly SampleStart start;
    private readonly Process process;
    private readonly JobObject? job;
    private readonly StringBuilder log = new();
    private readonly Lock logGate = new();
    private readonly TaskCompletionSource<Uri> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Uri? baseAddress;

    private SampleProcess(SampleStart start, IReadOnlyDictionary<string, string?>? environment)
    {
        this.start = start;

        if (OperatingSystem.IsWindows())
        {
            // A process started by a tool that ignores Ctrl+C hands that to its children, and a host that ignores it cannot be stopped with it: the child must start with the default.
            _ = NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, add: false);
        }

        process = Process.Start(CreateStartInfo(start, environment)) ?? throw new InvalidOperationException("`dotnet` did not start the sample host.");
        Id = process.Id;

        // A test host that is killed leaves no sample host behind. (On Unix the child ends with its parent's session when a runner is stopped the usual way; a kill -9 is not covered.)
        try
        {
            job = OperatingSystem.IsWindows() ? JobObject.KillOnClose(process) : null;
        }
        catch
        {
            // Never leave a host nobody holds.
            process.Kill(entireProcessTree: true);
            process.Dispose();
            throw;
        }

        // Synchronous handlers on purpose (hard rule 6: an async lambda converted to these is an async void).
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    /// <summary>The child's process id, for a failure message.</summary>
    public int Id { get; }

    /// <summary>Where the host listens, with a trailing slash.</summary>
    public Uri BaseAddress => baseAddress ?? throw new InvalidOperationException("The sample host has not reported a listening address yet.");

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

    /// <summary>The throwaway folder the banner of a file-database sample names, or <see langword="null" /> when it names none: it was configured with one of its own.</summary>
    public string? Folder => Said(@"reads those:\s*\r?\n\s+(?<value>\S[^\r\n]*)");

    /// <summary>What the host's output says where <paramref name="pattern" /> matches it: its <c>value</c> group, or <see langword="null" />.</summary>
    /// <param name="pattern">A regular expression, matched line-aware.</param>
    public string? Said(string pattern)
    {
        Match match = Regex.Match(Log, pattern, RegexOptions.Multiline, TimeSpan.FromSeconds(5));
        return match.Success ? match.Groups["value"].Value.Trim() : null;
    }

    /// <summary>Starts a sample and waits until it answers its landing page.</summary>
    /// <param name="start">The sample.</param>
    /// <param name="environment">What this start adds to, or removes from, <see cref="SampleStart.Environment" />.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<SampleProcess> StartAsync(SampleStart start, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default)
    {
        SampleProcess host = new(start, environment);

        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(start.StartTimeout);

            host.baseAddress = await host.listening.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            await host.WaitForLandingPageAsync(timeout.Token).ConfigureAwait(false);
            return host;
        }
        catch (Exception exception)
        {
            string captured = host.Log;
            await host.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException("The sample host did not start within " + start.StartTimeout + ". Its output was:" + Environment.NewLine + captured, exception);
        }
    }

    /// <summary>Runs a sample until it exits by itself, for a start it is expected to refuse: its exit code and everything it wrote.</summary>
    /// <param name="start">The sample.</param>
    /// <param name="environment">What this start adds to, or removes from, <see cref="SampleStart.Environment" />.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <exception cref="InvalidOperationException">It was still running after <see cref="SampleStart.StartTimeout" />, or it listened, which is a host that started.</exception>
    public static async Task<(int ExitCode, string Log)> RunToExitAsync(SampleStart start, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default)
    {
        await using SampleProcess host = new(start, environment);

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(start.StartTimeout);

        // With redirected output the wait for the exit also waits for both readers to reach the end, so the log is complete.
        Task exited = host.process.WaitForExitAsync(timeout.Token);

        try
        {
            if (await Task.WhenAny(exited, host.listening.Task).ConfigureAwait(false) != exited)
            {
                throw new InvalidOperationException("The sample host started listening; it was expected to stop. Its output was:" + Environment.NewLine + host.Log);
            }

            await exited.ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("The sample host did not exit within " + start.StartTimeout + ". Its output was:" + Environment.NewLine + host.Log, exception);
        }

        return (host.process.ExitCode, host.Log);
    }

    /// <summary>
    /// Asks the host to stop, as Ctrl+C does, and waits until the process has exited (its <c>ProcessExit</c> handlers have run). A console signal sent from a process that had no console
    /// of its own, the first time, is not always delivered, so the request is repeated every few seconds until the host answers or <see cref="SampleStart.StopTimeout" /> is spent.
    /// </summary>
    public async Task StopAsync()
    {
        if (!process.HasExited)
        {
            using CancellationTokenSource timeout = new(start.StopTimeout);
            bool ignoring = false;

            try
            {
                bool first = true;

                while (!process.HasExited)
                {
                    // Windows: until the host says it is stopping (Microsoft.Hosting.Lifetime logs it at once). Unix: the signal is sent once.
                    if (first || (OperatingSystem.IsWindows() && !Log.Contains(ShuttingDown, StringComparison.Ordinal)))
                    {
                        ignoring |= Interrupt(Id);
                    }

                    first = false;

                    try
                    {
                        using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                        attempt.CancelAfter(RetryInterval);
                        await process.WaitForExitAsync(attempt.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!timeout.IsCancellationRequested)
                    {
                        // Not yet: ask again.
                    }
                    catch (OperationCanceledException)
                    {
                        throw new TimeoutException("The sample host did not stop within " + start.StopTimeout + " of being asked to. Its output was:" + Environment.NewLine + Log);
                    }
                }
            }
            finally
            {
                if (ignoring)
                {
                    // Only now: the signal is delivered on a thread of its own, after GenerateConsoleCtrlEvent returns, and this process must still be ignoring it then.
                    _ = NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, add: false);
                }
            }
        }

        // The last of its output.
        await process.WaitForExitAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!process.HasExited)
            {
                // By handle, which is by pid: this is our own child and nothing else is touched.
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
            job?.Dispose();
        }
    }

    /// <summary>
    /// The sample's own build output. A project reference copies the sample's dll into a suite's output but not the <c>.runtimeconfig.json</c> that makes it runnable, so the sample's
    /// own <c>bin</c> is used, laid out with the configuration and target framework this assembly runs from.
    /// </summary>
    /// <param name="project">The project's folder and assembly name under <c>samples/</c>.</param>
    public static string AssemblyPath(string project)
    {
        DirectoryInfo output = new(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string targetFramework = output.Name;
        string configuration = output.Parent?.Name ?? "Debug";

        string[] candidates =
        [
            RepositoryRoot.Combine("samples", project, "bin", configuration, targetFramework, project + ".dll"),
            RepositoryRoot.Combine("artifacts", "bin", project, configuration.ToLowerInvariant(), project + ".dll"),
        ];

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("The sample host's build output was not found. Build the solution first. Probed: " + string.Join(", ", candidates));
    }

    private static ProcessStartInfo CreateStartInfo(SampleStart start, IReadOnlyDictionary<string, string?>? environment)
    {
        string assembly = AssemblyPath(start.Project);

        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(assembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string argument in (string[]) [assembly, .. start.Arguments, "--urls", "http://127.0.0.1:0"])
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Development, and it has to be: a build output is not a publish, and ASP.NET Core serves the packages' static web assets from one only in Development. Outside it the
        // studio's stylesheet answers 404 and blazor.web.js an empty 200.
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
        startInfo.Environment["Logging__LogLevel__Default"] = "Information";

        foreach ((string name, string? value) in start.Environment.Concat(environment ?? new Dictionary<string, string?>()))
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        return startInfo;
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

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>What Ctrl+C does to a console process: a signal its host turns into a graceful stop. Returns whether this process is now ignoring Ctrl+C, which the caller undoes after the child has exited.</summary>
    private static bool Interrupt(int processId)
    {
        if (!OperatingSystem.IsWindows())
        {
            using Process kill = Process.Start(new ProcessStartInfo("kill") { ArgumentList = { "-INT", processId.ToString(System.Globalization.CultureInfo.InvariantCulture) }, UseShellExecute = false })
                ?? throw new InvalidOperationException("`kill` did not start.");
            kill.WaitForExit();
            return false;
        }

        // Windows has no signal to send a process: attach to the child's own (windowless) console and raise Ctrl+C there. This process ignores it from then until the child has exited,
        // and leaves the child's console as soon as it is done.
        _ = NativeMethods.FreeConsole();

        try
        {
            if (!NativeMethods.AttachConsole((uint) processId))
            {
                throw new InvalidOperationException("Could not attach to the sample host's console (error " + Marshal.GetLastWin32Error() + ").");
            }

            _ = NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, add: true);

            if (!NativeMethods.GenerateConsoleCtrlEvent(CtrlCEvent, 0))
            {
                _ = NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, add: false);
                throw new InvalidOperationException("Could not send Ctrl+C to the sample host (error " + Marshal.GetLastWin32Error() + ").");
            }

            return true;
        }
        finally
        {
            // Leave the child's console, and go back to the one this process was started with, when it had one.
            _ = NativeMethods.FreeConsole();
            _ = NativeMethods.AttachConsole(AttachParentProcess);
        }
    }

    private const uint CtrlCEvent = 0;
    private const uint AttachParentProcess = uint.MaxValue;

    /// <summary>A Windows job object whose handle, while it is open, keeps the child in it; closing the handle - or this process ending - kills what is in it.</summary>
    private sealed class JobObject : IDisposable
    {
        private const int ExtendedLimitInformation = 9;
        private const uint KillOnJobClose = 0x2000;

        private readonly IntPtr handle;

        private JobObject(IntPtr handle) => this.handle = handle;

        public static JobObject KillOnClose(Process child)
        {
            IntPtr handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);

            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("Could not create a job object (error " + Marshal.GetLastWin32Error() + ").");
            }

            JobObject job = new(handle);

            try
            {
                ExtendedLimits limits = default;
                limits.Basic.LimitFlags = KillOnJobClose;

                int size = Marshal.SizeOf<ExtendedLimits>();
                IntPtr buffer = Marshal.AllocHGlobal(size);

                try
                {
                    Marshal.StructureToPtr(limits, buffer, fDeleteOld: false);

                    if (!NativeMethods.SetInformationJobObject(handle, ExtendedLimitInformation, buffer, (uint) size))
                    {
                        throw new InvalidOperationException("Could not set the job's limits (error " + Marshal.GetLastWin32Error() + ").");
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }

                if (!NativeMethods.AssignProcessToJobObject(handle, child.Handle))
                {
                    throw new InvalidOperationException("Could not put the sample host in the job (error " + Marshal.GetLastWin32Error() + ").");
                }

                return job;
            }
            catch
            {
                job.Dispose();
                throw;
            }
        }

        public void Dispose() => _ = NativeMethods.CloseHandle(handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(IntPtr job, int informationClass, IntPtr information, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AttachConsole(uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FreeConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetConsoleCtrlHandler(IntPtr handler, [MarshalAs(UnmanagedType.Bool)] bool add);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);
    }
}
