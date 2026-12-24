using System.Data.Common;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The one read the row pages make of the catalog for themselves: the columns' declared types of a relation and of every relation a foreign key ties to it, which the
/// statements are written by. It reads system tables only.
/// </summary>
internal static class FirebirdRowQueries
{
    /// <summary>The columns of the relation named by <c>@r</c> and of both ends of its foreign keys.</summary>
    /// <remarks>
    /// The names are gathered first and each one's columns looked up by the index: <c>rf.rdb$relation_name = @r or … in (select …)</c> reads every column of the database,
    /// and took 140 ms of a page's read where this takes 2 (measured on 5.0.4).
    /// </remarks>
    internal const string Facts = """
        with named (name) as (
            select cast(@r as varchar(63) character set utf8) from rdb$database
            union
            select fk.rdb$relation_name
            from rdb$relation_constraints pk
            join rdb$ref_constraints ref on ref.rdb$const_name_uq = pk.rdb$constraint_name
            join rdb$relation_constraints fk on fk.rdb$constraint_name = ref.rdb$constraint_name
            where pk.rdb$relation_name = cast(@r as varchar(63) character set utf8)
            union
            select pk.rdb$relation_name
            from rdb$relation_constraints fk
            join rdb$ref_constraints ref on ref.rdb$constraint_name = fk.rdb$constraint_name
            join rdb$relation_constraints pk on pk.rdb$constraint_name = ref.rdb$const_name_uq
            where fk.rdb$relation_name = cast(@r as varchar(63) character set utf8))
        select trim(trailing from rf.rdb$relation_name),
               trim(trailing from rf.rdb$field_name),
               cast(f.rdb$field_type as integer),
               cast(coalesce(f.rdb$field_sub_type, 0) as integer),
               cast(coalesce(f.rdb$character_length, f.rdb$field_length) as integer),
               cast(coalesce(f.rdb$character_set_id, 0) as integer),
               cast(coalesce(f.rdb$dimensions, 0) as integer),
               iif(r.rdb$external_file is null, 0, 1),
               cast(coalesce(f.rdb$field_scale, 0) as integer),
               cast(coalesce(c.rdb$collation_attributes, 0) as integer)
        from named n
        left join rdb$relation_fields rf on rf.rdb$relation_name = n.name
        join rdb$fields f on f.rdb$field_name = rf.rdb$field_source
        join rdb$relations r on r.rdb$relation_name = rf.rdb$relation_name
        left join rdb$collations c
            on c.rdb$character_set_id = f.rdb$character_set_id and c.rdb$collation_id = coalesce(rf.rdb$collation_id, f.rdb$collation_id)
        """;

    /// <summary>The indexes of the relation named by <c>@r</c> that are declared descending.</summary>
    internal const string DescendingIndexes = """
        select trim(trailing from i.rdb$index_name)
        from rdb$indices i
        where i.rdb$relation_name = cast(@r as varchar(63) character set utf8) and i.rdb$index_type = 1
        """;

    /// <summary>The character set ids the module tells apart; every other one the server writes as UTF-8.</summary>
    private const int NoneCharacterSet = 0;

    private const int OctetsCharacterSet = 1;

    /// <summary>Reads <see cref="Facts" /> for <paramref name="relation" />.</summary>
    /// <param name="session">The read.</param>
    /// <param name="relation">The relation.</param>
    /// <param name="cancellationToken">A token.</param>
    public static async Task<IReadOnlyDictionary<string, FirebirdRelationFacts>> ReadFactsAsync(
        FirebirdReadSession session,
        string relation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(relation);

        Dictionary<string, (bool External, Dictionary<string, FirebirdColumnFacts> Columns)> read = new(StringComparer.Ordinal);
        HashSet<string> descending = new(StringComparer.Ordinal);

        await using (DbDataReader indexes = await session.CreateCommand(DescendingIndexes).AddParameter("@r", relation).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await indexes.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                descending.Add(indexes.GetString(0));
            }
        }

        await using DbDataReader rows = await session.CreateCommand(Facts).AddParameter("@r", relation).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await rows.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string name = rows.GetString(0);

            if (!read.TryGetValue(name, out (bool External, Dictionary<string, FirebirdColumnFacts> Columns) found))
            {
                read[name] = found = (rows.GetInt32(7) != 0, new Dictionary<string, FirebirdColumnFacts>(StringComparer.Ordinal));
            }

            string column = rows.GetString(1);
            found.Columns[column] =
                Column(column, rows.GetInt32(2), rows.GetInt32(3), rows.GetInt32(4), rows.GetInt32(5), rows.GetInt32(6), rows.GetInt32(8), rows.GetInt32(9));
        }

        return read.ToDictionary(
            static x => x.Key,
            x => new FirebirdRelationFacts(x.Key, x.Value.External, x.Value.Columns)
            {
                DescendingIndexes = string.Equals(x.Key, relation, StringComparison.Ordinal) ? descending : new HashSet<string>(StringComparer.Ordinal),
            },
            StringComparer.Ordinal);
    }

    /// <summary>
    /// A column by the numbers the catalog holds: <c>RDB$FIELD_TYPE</c>, its subtype, its length, its character set, its dimensions, its scale, which the catalog holds
    /// negated, and its collation's <c>RDB$COLLATION_ATTRIBUTES</c>.
    /// </summary>
    internal static FirebirdColumnFacts Column(string name, int type, int subType, int length, int characterSet, int dimensions, int scale = 0, int collation = 0)
    {
        if (dimensions > 0)
        {
            return new FirebirdColumnFacts(name, FirebirdColumnKind.Array);
        }

        return type switch
        {
            7 or 8 or 16 or 26 => new FirebirdColumnFacts(name, FirebirdColumnKind.Exact, Scale: -scale),
            24 or 25 => new FirebirdColumnFacts(name, FirebirdColumnKind.Exact) { Digits = type == 24 ? 16 : 34 },
            10 => new FirebirdColumnFacts(name, FirebirdColumnKind.Single),

            // A dialect 1 database stores a NUMERIC or DECIMAL of more than nine digits as a DOUBLE, and keeps its subtype or its scale.
            11 or 27 => new FirebirdColumnFacts(name, FirebirdColumnKind.Double) { FixedInDialect1 = subType is 1 or 2 || scale < 0 },
            12 or 13 or 35 => new FirebirdColumnFacts(name, FirebirdColumnKind.Temporal),
            28 or 29 => new FirebirdColumnFacts(name, FirebirdColumnKind.Temporal) { Zoned = true },
            23 => new FirebirdColumnFacts(name, FirebirdColumnKind.Boolean),
            14 or 37 => new FirebirdColumnFacts(
                name,
                characterSet switch
                {
                    OctetsCharacterSet => type == 14 && length == 16 ? FirebirdColumnKind.Uuid : FirebirdColumnKind.Octets,
                    NoneCharacterSet => FirebirdColumnKind.NoneText,
                    _ => FirebirdColumnKind.Text,
                },
                length,
                type == 14)
            {
                // RDB$COLLATION_ATTRIBUTES: 2 ignores case, 4 ignores accents.
                CaseBlind = (collation & 6) != 0,
            },
            261 => new FirebirdColumnFacts(
                name,
                subType != 1 ? FirebirdColumnKind.Blob : characterSet == NoneCharacterSet ? FirebirdColumnKind.NoneTextBlob : FirebirdColumnKind.TextBlob),
            _ => new FirebirdColumnFacts(name, FirebirdColumnKind.Other),
        };
    }
}
