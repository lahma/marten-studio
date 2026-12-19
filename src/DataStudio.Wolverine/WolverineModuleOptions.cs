namespace DataStudio.Wolverine;

/// <summary>
/// The Wolverine module's options (AGENTS.md D57), configured through <c>AddWolverine(Action&lt;WolverineModuleOptions&gt;)</c>. Where the studio is mounted, who gets
/// in and how often a live page polls are the shell's (<c>DataStudioOptions</c>); <see cref="ReadOnly" /> here turns only this module's capabilities off.
/// </summary>
/// <remarks>
/// <b>Which store</b> is <see cref="StoreAuthorizationPolicy" />, asked about a <see cref="WolverineStoreResource" /> on every data call, and <b>each write</b> is
/// <see cref="WriteAuthorizationPolicy" />. Neither falls back to the shell's policies, whose handlers are written for other resources.
/// </remarks>
public sealed class WolverineModuleOptions
{
    /// <summary>
    /// This module's master switch: when <see langword="true" /> every capability of the module is off regardless of <see cref="Capabilities" />. The shell's
    /// <c>DataStudioOptions.ReadOnly</c> turns off every module's.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <summary>Which writes are enabled. Both are off by default.</summary>
    public WolverineCapabilities Capabilities { get; set; } = new();

    /// <summary>
    /// The name of the authorization policy asked about every message store a call reaches: a <see cref="WolverineStoreResource" /> with
    /// <see cref="WolverineStoreResource.Capability" /> <see langword="null" />, and <see cref="WolverineStoreResource.TenantId" /> <see langword="null" /> for
    /// a read of the whole store. <see langword="null" /> or blank asks nothing.
    /// </summary>
    public string? StoreAuthorizationPolicy { get; set; }

    /// <summary>
    /// The name of the authorization policy asked before each write, with the capability named. It falls back to <see cref="StoreAuthorizationPolicy" />
    /// when <see langword="null" /> or blank.
    /// </summary>
    public string? WriteAuthorizationPolicy { get; set; }

    /// <summary>
    /// How long a read of a message store may take before the page says so, from one second to ten minutes. The default is 30 seconds.
    /// </summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
