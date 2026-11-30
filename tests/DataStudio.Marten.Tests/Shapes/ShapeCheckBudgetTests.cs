using DataStudio.Marten.Services.Shapes;

namespace DataStudio.Marten.Tests.Shapes;

/// <summary>A shape check's zero budget is spent before the check starts (task rgv5).</summary>
public class ShapeCheckBudgetTests
{
    [Fact]
    public void A_zero_budget_is_spent_before_the_check_starts()
    {
        foreach (TimeSpan length in new[] { TimeSpan.Zero, TimeSpan.FromSeconds(-1) })
        {
            using CancellationTokenSource budget = new();

            ShapeCheckLimits.Start(budget, length);

            budget.IsCancellationRequested.Should().BeTrue("a budget of " + length + " is spent before the check starts");
        }
    }

    [Fact]
    public void A_positive_budget_is_not_spent_at_once()
    {
        using CancellationTokenSource budget = new();

        ShapeCheckLimits.Start(budget, TimeSpan.FromMinutes(5));

        budget.IsCancellationRequested.Should().BeFalse("a budget of five minutes is not spent at once");
    }
}
