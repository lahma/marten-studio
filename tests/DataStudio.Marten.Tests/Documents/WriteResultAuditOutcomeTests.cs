using DataStudio.Services;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// How the audit tells the results of a write (#288): the studio's own rules, policies and capabilities refuse, and a conflict with the data's state - a row locked by another
/// transaction, a document that was deleted or moved while it was open, an optimistic-concurrency conflict - fails. The screen reads both as it always did.
/// </summary>
public class WriteResultAuditOutcomeTests
{
    [Fact]
    public void A_save_is_succeeded_a_refusal_is_refused_and_a_conflict_is_failed()
    {
        WriteResult.Saved(DocumentConcurrencyToken.None, WritePreview.NotFound("customer", "1")).AuditOutcome.Should().Be(StudioActionOutcome.Succeeded);
        WriteResult.Refused("The studio's own rule said no.").AuditOutcome.Should().Be(StudioActionOutcome.Refused);
        WriteResult.Conflict(DocumentConcurrencyToken.None).AuditOutcome.Should().Be(StudioActionOutcome.Failed);
    }

    [Fact]
    public void A_save_that_found_the_data_in_a_state_it_could_not_write_over_is_failed_and_still_a_refusal_to_the_screen()
    {
        WriteResult locked = WriteResult.StateConflict("The row is locked by another transaction.");

        locked.AuditOutcome.Should().Be(StudioActionOutcome.Failed, "a row locked by another transaction is a conflict with the data's state");
        locked.Status.Should().Be(WriteStatus.Refused, "the screen reads it as it always did");
        locked.ConflictsWithState.Should().BeTrue();
        WriteResult.Refused("No.").ConflictsWithState.Should().BeFalse();
    }

    [Fact]
    public void A_delete_is_told_the_same_way()
    {
        DeleteResult.HardDeleted("customer", "1").AuditOutcome.Should().Be(StudioActionOutcome.Succeeded);
        DeleteResult.NotFound("customer", "1").AuditOutcome.Should().Be(StudioActionOutcome.Failed);
        DeleteResult.Refused("customer", "1", "The studio's own rule said no.").AuditOutcome.Should().Be(StudioActionOutcome.Refused);

        DeleteResult moved = DeleteResult.StateConflict("customer", "1", "The row moved under the write.");

        moved.AuditOutcome.Should().Be(StudioActionOutcome.Failed);
        moved.Outcome.Should().Be(DeleteOutcome.Refused, "the screen reads it as it always did");
    }

    [Fact]
    public void A_bulk_delete_the_studio_refused_is_refused_and_one_it_carried_out_succeeded()
    {
        BulkDeleteResult.Refused("Too many.").AuditOutcome.Should().Be(StudioActionOutcome.Refused);
        BulkDeleteResult.Completed([]).AuditOutcome.Should().Be(StudioActionOutcome.Succeeded);
    }

    [Fact]
    public void A_preview_is_told_by_its_status()
    {
        WritePreview.NotFound("customer", "1").AuditOutcome.Should().Be(StudioActionOutcome.Failed, "there was no such row");
        WritePreview.Refused("customer", "1", "The studio's own rule said no.").AuditOutcome.Should().Be(StudioActionOutcome.Refused);
    }
}
