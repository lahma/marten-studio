using System.Runtime.CompilerServices;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>A fact that needs the PostgreSQL container: it skips with a reason when Docker is not running, and never skips on CI (see <see cref="DockerAvailability" />).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WolverineFactAttribute : FactAttribute
{
    /// <summary>Wires up xunit's conditional skip against the Docker probe.</summary>
    /// <param name="sourceFilePath">Supplied by the compiler; xunit uses it to locate the test.</param>
    /// <param name="sourceLineNumber">Supplied by the compiler; xunit uses it to locate the test.</param>
    public WolverineFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = DockerAvailability.SkipReason;
        SkipType = typeof(DockerAvailability);
        SkipUnless = nameof(DockerAvailability.IsAvailable);
    }
}
