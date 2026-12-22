using Microsoft.Extensions.Logging;

using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// An event id keeps its meaning (<c>docs/stability.md</c>): the Fisher module's projection daemon controls logged 9804 to 9806 until 3.2.0 and its
/// schema apply 9802 until 3.3.0, and no type of the module declares them again.
/// </summary>
public class FisherRetiredEventIdsTests
{
    [Fact]
    public void Retired_event_ids_are_never_declared_again()
    {
        int[] retired = [9802, 9804, 9805, 9806];

        typeof(FisherWords).Assembly.GetTypes()
            .SelectMany(static type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .SelectMany(static method => method.GetCustomAttributes(typeof(LoggerMessageAttribute), inherit: false).OfType<LoggerMessageAttribute>())
            .Select(static x => x.EventId)
            .Should().NotBeEmpty("the module declares its events as [LoggerMessage] templates, and a scan that finds none has stopped working")
            .And.NotIntersectWith(retired);
    }
}
