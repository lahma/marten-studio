using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Fisher.Tests.Sample;

/// <summary>
/// The Fisher sample host running on real Kestrel in a child process, started from its own build output, as a reader of <c>samples/</c> would start it: a port of the operating
/// system's choosing, and the child stopped by handle (never by image name). It needs no Docker.
/// </summary>
/// <remarks>
/// <b>It is stopped the way a person stops it</b> (Ctrl+C, SIGTERM on Unix), because the sample removes its throwaway folder in <c>ProcessExit</c>, which a kill never runs:
/// <see cref="StopAsync" /> asks the host to stop and waits for it to exit, and only <see cref="DisposeAsync" />, the safety net, kills it.
/// </remarks>
internal sealed class FisherSampleProcess : IAsyncDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(4);

    /// <summary>What the host logs, at Information, the moment it is asked to stop.</summary>
    private const string ShuttingDown = "Application is shutting down";

    /// <summary>The name of the xunit collection whose members never run in parallel with another test: the console calls below are process-wide.</summary>
    internal const string CollectionName = "Fisher sample host";

    private static readonly Regex ListeningOn = new(@"Now listening on:\s*(?<url>http://\S+)", RegexOptions.None, TimeSpan.FromSeconds(5));

    private readonly Process process;
    private readonly JobObject? job;
    private readonly StringBuilder log = new();
    private readonly Lock logGate = new();
    private readonly TaskCompletionSource<Uri> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private FisherSampleProcess(Process process)
    {
        this.process = process;

        // On Windows the child belongs to a job that kills it when the job's handle closes, which it does when this process ends however it ends: a test host that is killed leaves no
        // sample host behind. (On Unix the child ends with its parent's session when a runner is stopped the usual way; a kill -9 of the host is not covered.)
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
    }

    /// <summary>Where the host listens, with a trailing slash.</summary>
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

    /// <summary>The throwaway folder the banner names, or <see langword="null" /> when the host was configured with a database of its own and made none.</summary>
    public string? Folder
    {
        get
        {
            Match match = Regex.Match(Log, @"reads those:\s*\r?\n\s+(?<folder>\S[^\r\n]*)", RegexOptions.None, TimeSpan.FromSeconds(5));
            return match.Success ? match.Groups["folder"].Value.Trim() : null;
        }
    }

    /// <summary>Starts the sample with the given extra environment and waits until it answers its landing page.</summary>
    /// <param name="environment">Environment variables to set on the child (a <see langword="null" /> value removes one).</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<FisherSampleProcess> StartAsync(IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default)
    {
        if (OperatingSystem.IsWindows())
        {
            // A process started by a tool that ignores Ctrl+C hands that to its children, and a host that ignores it cannot be stopped with it: the child must start with the default.
            _ = NativeMethods.SetConsoleCtrlHandler(IntPtr.Zero, add: false);
        }

        FisherSampleProcess host = new(Process.Start(CreateStartInfo(environment))
            ?? throw new InvalidOperationException("`dotnet` did not start the sample host."));
        host.Attach();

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

    /// <summary>Starts the sample with the given extra environment and waits for it to exit by itself, as a host that fails to start does: its exit code and what it wrote.</summary>
    /// <param name="environment">Environment variables to set on the child.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<(int ExitCode, string Log)> RunToExitAsync(IReadOnlyDictionary<string, string?> environment, CancellationToken cancellationToken = default)
    {
        await using FisherSampleProcess host = new(Process.Start(CreateStartInfo(environment))
            ?? throw new InvalidOperationException("`dotnet` did not start the sample host."));
        host.Attach();

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StartTimeout);

        await host.process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

        // The last of its output.
        await host.process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (host.process.ExitCode, host.Log);
    }

    /// <summary>
    /// Asks the host to stop, as Ctrl+C does, and waits until the process has exited (its <c>ProcessExit</c> handlers have run). A console signal sent from a process that had no console
    /// of its own, the first time, is not always delivered, so the request is repeated every few seconds until the host answers or <see cref="StopTimeout" /> is spent.
    /// </summary>
    public async Task StopAsync()
    {
        if (!process.HasExited)
        {
            using CancellationTokenSource timeout = new(StopTimeout);
            bool ignoring = false;

            try
            {
                bool first = true;

                while (!process.HasExited)
                {
                    // Windows: until the host says it is stopping (Microsoft.Hosting.Lifetime logs it at once). Unix: the signal is sent once.
                    if (first || (OperatingSystem.IsWindows() && !Log.Contains(ShuttingDown, StringComparison.Ordinal)))
                    {
                        ignoring |= Interrupt(process.Id);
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
                        throw new TimeoutException("The sample host did not stop within " + StopTimeout + " of being asked to. Its output was:" + Environment.NewLine + Log);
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
                // By handle, which is by pid: this is our own child and nothing else is touched. Only a host that did not stop is killed.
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

    private static ProcessStartInfo CreateStartInfo(IReadOnlyDictionary<string, string?>? environment)
    {
        string assembly = SampleAssemblyPath();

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

        // Development, because a build output has no static web assets outside it.
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
        startInfo.Environment["Logging__LogLevel__Default"] = "Information";

        // Nothing configured unless the test says so: the zero-config start.
        startInfo.Environment.Remove("FisherSample__Folder");

        foreach ((string name, string? value) in environment ?? new Dictionary<string, string?>())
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

    private void Attach()
    {
        // Synchronous handlers on purpose (hard rule 6: an async lambda converted to these is an async void).
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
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

    private static string SampleAssemblyPath()
    {
        DirectoryInfo output = new(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string targetFramework = output.Name;
        string configuration = output.Parent?.Name ?? "Debug";

        string[] candidates =
        [
            RepositoryRoot.Combine("samples", "DataStudio.Sample.Fisher", "bin", configuration, targetFramework, "DataStudio.Sample.Fisher.dll"),
            RepositoryRoot.Combine("artifacts", "bin", "DataStudio.Sample.Fisher", configuration.ToLowerInvariant(), "DataStudio.Sample.Fisher.dll"),
        ];

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("The sample host's build output was not found. Build the solution first. Probed: " + string.Join(", ", candidates));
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
