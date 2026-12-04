using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;

namespace DataStudio.Postgres.Services;

// The dispatchers: one public method per audit and refusal event a shared site writes, in front of the event's private
// ...Raw template (StudioLog.cs). A dispatcher is the one way a site writes its event, and it takes every value a visitor could
// have shaped - the user's name, the scope the address asked for, a target, a reason, a statement - through StudioLogValue:
// escaped and bounded, so a refused ?store= cannot write a log line of any length or a second, forged one. 9204's statement,
// the one that ran, is kept whole up to the circuit's receive bound instead (StudioLogValue.CapStatement). Constants (an
// action's name, a capability, an option, a policy's name) go as they are. The templates are private, so the compiler keeps a
// site from calling one uncapped; RefusalLogValuesTests holds every dispatcher to the caps. None of these is a [LoggerMessage],
// so this class still declares each id once. 9223, 9224 and 9245's siblings are in StudioLog.HealthActions.cs, and 9452's in
// StudioLog.StatementsPage.cs.
internal static partial class StudioLog
{
    /// <summary>9245.</summary>
    public static void SessionDetailsRead(this ILogger logger, string user, string storeKey, string databaseId, int sessions, int locks, int prepared)
    {
        (user, storeKey, databaseId) = (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId));

        logger.SessionDetailsReadRaw(user, storeKey, databaseId, sessions, locks, prepared);
    }
}
