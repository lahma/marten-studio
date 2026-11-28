namespace DataStudio.Kafka;

/// <summary>
/// What the Dekaf driver of the Kafka engine takes beyond the engine's own options (AGENTS.md D36): <c>kafka.UseDekaf(o =&gt; ...)</c>. It has no setting today. It exists so
/// that the call can take one later without a change to its signature: the authentication hook of the plan's step 3 (certificates, GSSAPI, OAuth, MSK IAM on a narrowed
/// facade of Dekaf's builder, so that D37 still holds) is the first.
/// </summary>
public sealed class KafkaDekafOptions
{
}
