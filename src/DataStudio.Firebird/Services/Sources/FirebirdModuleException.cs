using DataStudio.Database.Services;

namespace DataStudio.Firebird.Services.Sources;

/// <summary>
/// A failure said in the module's own words: its message is one of the module's sentences (<see cref="Firebird.FirebirdWords" />), so a page, the audit and the log may say it
/// as it is (<see cref="StudioSentenceException" />). Of a refusal of Firebird's they say the SQLSTATE and of every other exception the type alone, because the provider's
/// words can hold a path, and the application's a connection string (<see cref="StudioHostFailure" />).
/// </summary>
/// <param name="message">The sentence. It holds no connection string, no user, no password and no path.</param>
/// <param name="innerException">What it answers, where the server's code is of use to whoever catches it; never one whose words hold a value of the connection string.</param>
internal class FirebirdModuleException(string message, Exception? innerException = null) : StudioSentenceException(message, innerException);
