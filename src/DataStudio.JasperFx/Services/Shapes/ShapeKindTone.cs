namespace DataStudio.StoreKit.Services.Shapes;

/// <summary>The tone word of the chip family (<c>ms-chip-danger</c>, <c>-warning</c>, <c>-info</c>) that a shape finding's kind is drawn in, as the markup spells the class.</summary>
internal static class ShapeKindTone
{
    /// <summary>The tone of a failure: every kind of failure is a loss of something the store holds, so it is <c>danger</c>.</summary>
    /// <param name="kind">The kind of failure.</param>
    /// <returns><c>danger</c>.</returns>
    public static string Of(ShapeFailureKind kind) => kind switch
    {
        ShapeFailureKind.Unreadable or ShapeFailureKind.ReadAsNothing or ShapeFailureKind.NotWritable
            or ShapeFailureKind.UnknownSubclass or ShapeFailureKind.UnknownEventType or ShapeFailureKind.UnregisteredEventType => "danger",
        _ => "danger",
    };

    /// <summary>The tone of a member's finding: a member that was dropped, nulled, retyped or rewritten is <c>warning</c>; one that was only respelled or defaulted is <c>info</c>.</summary>
    /// <param name="kind">The kind of finding.</param>
    /// <returns>The tone word.</returns>
    public static string Of(ShapeMemberKind kind) => kind switch
    {
        ShapeMemberKind.Respelled or ShapeMemberKind.Defaulted => "info",
        _ => "warning",
    };
}
