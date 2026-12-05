using Bunit;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Database;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// The Triggers grid under the Postgres module's wording (P204E): its triggers call functions and have states, so it draws the Function and State columns, a function the visitor may not
/// see is "not visible", and nothing about it moved when an engine with no trigger functions was added.
/// </summary>
public class TriggersGridTests
{
    private static DatabaseTriggerSummary Trigger(string name, string? functionSchema, string? functionName, bool available) =>
        new(
            DatabaseObjectKind.Trigger,
            "legacy",
            name,
            new DatabaseObjectOwnership(DatabaseObjectOwner.Other),
            null,
            true,
            "orders",
            new DatabaseObjectOwnership(DatabaseObjectOwner.Other),
            "AFTER",
            ["INSERT"],
            true,
            true,
            DatabaseTriggerState.Enabled,
            functionSchema,
            functionName,
            false,
            available);

    [Fact]
    public async Task The_function_and_state_columns_are_drawn_and_a_function_out_of_view_is_not_visible()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        IRenderedComponent<DatabaseTriggersGrid> grid = context.Render<DatabaseTriggersGrid>(parameters => parameters
            .Add(x => x.Model, (object) new List<DatabaseTriggerSummary>
            {
                Trigger("orders_audit", "legacy", "audit_fn", available: true),
                Trigger("orders_hidden", null, null, available: false),
            }));

        grid.FindAll("thead th").Select(static x => x.TextContent.Trim()).Should().Contain(["Function", "State"]);

        grid.FindAll("tbody tr").First(static x => x.TextContent.Contains("orders_audit", StringComparison.Ordinal)).TextContent.Should().Contain("legacy.audit_fn()").And.Contain("enabled");
        grid.FindAll("tbody tr").First(static x => x.TextContent.Contains("orders_hidden", StringComparison.Ordinal)).TextContent.Should().Contain("not visible");
    }
}
