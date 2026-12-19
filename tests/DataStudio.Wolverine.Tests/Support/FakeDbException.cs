using System.Data.Common;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>A database exception with the SQLSTATE a test names, as a driver's would carry: <c>System.Data.Common</c> only, so that no driver is referenced.</summary>
/// <param name="sqlState">The SQLSTATE, or <see langword="null" /> for an error that has none (a connection that never opened).</param>
/// <param name="inner">What it wraps.</param>
internal sealed class FakeDbException(string? sqlState, Exception? inner = null) : DbException("fake database error", inner)
{
    /// <inheritdoc />
    public override string? SqlState => sqlState;
}
