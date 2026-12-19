using DataStudio.Wolverine.Services;

using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Internal;

/// <summary>Validates <see cref="WolverineModuleOptions" /> when they are first read (D57): the capabilities are not null and the query timeout is between one second and ten minutes.</summary>
internal sealed class WolverineOptionsValidator : IValidateOptions<WolverineModuleOptions>
{
    /// <summary>The shortest query timeout.</summary>
    internal static readonly TimeSpan MinimumQueryTimeout = TimeSpan.FromSeconds(1);

    /// <summary>The longest query timeout.</summary>
    internal static readonly TimeSpan MaximumQueryTimeout = TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, WolverineModuleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];

        if (options.Capabilities is null)
        {
            failures.Add(WolverineText.CapabilitiesNull);
        }

        if (options.QueryTimeout < MinimumQueryTimeout || options.QueryTimeout > MaximumQueryTimeout)
        {
            failures.Add(WolverineText.QueryTimeoutOutOfBounds);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
