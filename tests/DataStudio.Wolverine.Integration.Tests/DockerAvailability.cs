using System.ComponentModel;
using System.Diagnostics;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// Whether there is a Docker daemon to run containers on - and what to do when there is not: D19's rule applied to Docker, as the other live suites hold it. <b>Locally</b>, no Docker is a skip whose reason says
/// so; <b>on CI</b> it is a failure, because a suite that quietly did not run and reported green is worse than one that failed. The probe is <c>docker info</c> in a child process, once per process.
/// </summary>
public static class DockerAvailability
{
    /// <summary>The skip reason, which names the thing to do about it.</summary>
    public const string SkipReason =
        "Docker is not available. Start Docker Desktop (or the daemon) so that `docker info` succeeds, then " +
        "run `dotnet test tests/DataStudio.Wolverine.Integration.Tests` again.";

    private static readonly Lazy<bool> Probe = new(DockerInfoSucceeds, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Whether this run is on GitHub Actions, where a missing daemon must fail rather than skip.</summary>
    public static bool OnContinuousIntegration =>
        string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the Docker-backed tests should run: always on CI, where a missing daemon is a failure instead.</summary>
    public static bool IsAvailable => OnContinuousIntegration || Probe.Value;

    /// <summary>Fails loudly when CI has no Docker, so that no run can be green without having run.</summary>
    public static void ThrowIfMissingOnContinuousIntegration()
    {
        if (OnContinuousIntegration && !Probe.Value)
        {
            throw new InvalidOperationException(
                "This run is on GitHub Actions and `docker info` failed, so DataStudio.Wolverine.Integration.Tests cannot start its PostgreSQL container. " +
                "A skipped Docker suite reported as a pass is worse than a failure, so this is a failure.");
        }
    }

    private static bool DockerInfoSucceeds()
    {
        ProcessStartInfo startInfo = new("docker", "info --format {{.ServerVersion}}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        try
        {
            using Process? process = Process.Start(startInfo);

            if (process is null)
            {
                return false;
            }

            _ = process.StandardOutput.ReadToEnd();
            _ = process.StandardError.ReadToEnd();

            return process.WaitForExit(TimeSpan.FromSeconds(30)) && process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
