namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A wait on a condition that does not depend on the page rendering. bUnit's <c>WaitForAssertion</c> checks its assertion when the page renders (and once at the start), so a condition that becomes true on another thread
/// after the page's last render is never looked at again: the page that starts its read on the thread pool, whose read then never answers, renders nothing more, and the wait ran out its ten seconds on a value it had already
/// passed. A call count of a fake is such a condition.
/// </summary>
internal static class Polling
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Waits until <paramref name="condition" /> holds, checking it every 10 milliseconds, and fails with <paramref name="what" /> when it does not within ten seconds.</summary>
    /// <param name="condition">What is waited for.</param>
    /// <param name="what">Said in the failure.</param>
    public static void Until(Func<bool> condition, string what)
    {
        ArgumentNullException.ThrowIfNull(condition);

        DateTime until = DateTime.UtcNow + Patience;

        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                throw new TimeoutException("Gave up after " + Patience.TotalSeconds + " seconds waiting for " + what + ".");
            }

            Thread.Sleep(10);
        }
    }
}
