namespace DataStudio.Database.Services.Query;

/// <summary>The tone word of the chip family (<c>ms-chip-success</c>, <c>-warning</c>, <c>-danger</c>) that an index verdict's level is drawn in.</summary>
internal static class IndexVerdictTone
{
    /// <summary>The tone for a verdict level spelled as the markup spells it (<c>green</c>, <c>amber</c> or <c>red</c>, lower case).</summary>
    /// <param name="level">The level, lower case.</param>
    /// <returns><c>success</c> for green, <c>warning</c> for amber and <c>danger</c> for anything else, red included.</returns>
    public static string Of(string? level) => level switch
    {
        "green" => "success",
        "amber" => "warning",
        _ => "danger",
    };
}
