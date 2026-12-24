using DataStudio.Database.Services.Database;
using DataStudio.Services;

namespace DataStudio.Database.Services;

/// <summary>
/// The audit of the reads of other connections' activity that a visitor was admitted to: how each went, under <c>ViewDatabaseActivity</c>, written on failure as well
/// as on success (hard rule 5) and once until it goes another way, because the pages that show activity poll.
/// </summary>
/// <remarks>
/// Built by the service that reads, and so the circuit's: another circuit's first read is an entry of its own. A refusal is not a read, and <see cref="DatabaseActivityGate" /> records its own.
/// </remarks>
internal sealed class DatabaseActivityAudit(StudioActionLog audit)
{
    private readonly TableRowAuditLedger ledger = new();

    /// <summary>
    /// Records how a read went, unless this circuit's last one of the same database went the same way. Returns whether it wrote the entry, for a service whose first
    /// read is a log event of its own as well.
    /// </summary>
    /// <param name="whole">The database as a whole, by the names the resolver gave it.</param>
    /// <param name="action">What the Activity screen calls the read.</param>
    /// <param name="target">What was to be read.</param>
    /// <param name="outcome">How it went.</param>
    /// <param name="message">What the entry says of it: the page's own sentence for a failure, never the database's.</param>
    /// <param name="read">What tells this read from the service's others, when <paramref name="target" /> does not: a target that names more once the read succeeded.</param>
    public bool Record(StudioScope whole, string action, string target, StudioActionOutcome outcome, string message, string? read = null)
    {
        ArgumentNullException.ThrowIfNull(whole);

        if (!ledger.TryRecord(TableRowAuditLedger.Key(whole.StoreKey, whole.DatabaseId, action, read ?? target, "activity"), outcome.ToString(), out _))
        {
            return false;
        }

        audit.Record(action, target, outcome, message, StudioCapability.ViewDatabaseActivity, whole);
        return true;
    }
}
