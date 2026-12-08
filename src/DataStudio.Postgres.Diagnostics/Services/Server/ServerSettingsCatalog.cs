namespace DataStudio.Postgres.Services.Server;

/// <summary>One curated setting the Server page shows: its name, its group, and the release that first has it.</summary>
/// <param name="Name">The setting, as <c>pg_settings.name</c> spells it.</param>
/// <param name="Group">Its group: one of <see cref="ServerSettingsCatalog.Groups" />.</param>
/// <param name="Since">
/// The feature whose release first has the setting, or <see langword="null" /> for one every supported release has - so that
/// a server older than that says "needs PostgreSQL N" rather than "hidden from this role".
/// </param>
/// <param name="Reported">
/// Whether the server reports the value rather than anyone setting it (<c>pg_settings.context = 'internal'</c>, as
/// <c>huge_pages_status</c>): the page then says so instead of where it changes.
/// </param>
internal sealed record CuratedSetting(string Name, string Group, PostgresFeature? Since = null, bool Reported = false);

/// <summary>A family of settings the page shows whole: every <c>pg_settings</c> row whose name starts with the prefix.</summary>
/// <param name="Prefix">What each member's name starts with (<c>autovacuum</c>, <c>enable_</c>).</param>
/// <param name="Group">The family's group: one of <see cref="ServerSettingsCatalog.Groups" />.</param>
internal sealed record CuratedSettingFamily(string Prefix, string Group)
{
    /// <summary>The prefix as a <c>LIKE</c> pattern: <c>_</c> escaped, then <c>%</c>.</summary>
    public string Pattern => Prefix.Replace("_", "\\_", StringComparison.Ordinal) + "%";

    /// <summary>Whether <paramref name="name" /> is a member.</summary>
    public bool Contains(string name) => name.StartsWith(Prefix, StringComparison.Ordinal);
}

/// <summary>
/// The Server page's curated <c>pg_settings</c> (issue #8 G7): the one table of names and groups, pinned by
/// <c>ServerSettingsCatalogTests</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>The groups are a frozen vocabulary</b> (API design §1.5, <c>PostgresSetting.Group</c>): <c>memory</c>,
/// <c>connections</c>, <c>wal</c>, <c>vacuum</c>, <c>planner</c>, <c>io</c> and <c>statistics</c>, like the codes - a host's
/// own page may key on one, so a group is never renamed and a setting moves group only as a change of meaning.
/// </para>
/// <para>
/// <b>Shown, never judged.</b> A value here is a fact for the person reading the page; what the advisor judges about a
/// setting is S02's, S09's, S10's and K08's, each with its own reasons, and sizing settings are judged by none (R1 §D).
/// </para>
/// <para>
/// <b>Names, then families.</b> A setting a family covers is never named as well, so no row is read twice.
/// </para>
/// <para>
/// <b>What a snapshot must answer.</b> Beside each setting the advisor names, the list holds what decides why a query spills to disk
/// (<c>work_mem</c> with <c>hash_mem_multiplier</c>, <c>temp_file_limit</c>), compiles to machine code (<c>jit</c> and its three
/// thresholds), runs without parallel workers (the per-gather limit, the pool it draws on and the costs and sizes that decide a
/// parallel plan) or picks its join order (<c>join_collapse_limit</c>, <c>from_collapse_limit</c>, <c>geqo_threshold</c>); what
/// an <c>autovacuum_*</c> setting of -1 falls back to (the <c>vacuum_cost_*</c> pair); and whether spills, lock waits, slow
/// statements and autovacuum runs are logged - on 19 autovacuum's analyze runs by a setting of their own (#170). Whether
/// <c>shared_buffers</c> is in huge pages is <c>huge_pages_status</c>'s answer from 17, which <c>huge_pages = try</c> cannot give.
/// </para>
/// </remarks>
internal static class ServerSettingsCatalog
{
    /// <summary>The groups, in the order the page draws them.</summary>
    public static IReadOnlyList<string> Groups { get; } = ["memory", "connections", "wal", "vacuum", "planner", "io", "statistics"];

    /// <summary>Every named setting, by group in <see cref="Groups" />' order.</summary>
    public static IReadOnlyList<CuratedSetting> Settings { get; } =
    [
        // memory
        new("shared_buffers", "memory"),
        new("huge_pages", "memory"),
        new("huge_pages_status", "memory", PostgresFeature.HugePagesStatus, Reported: true),
        new("work_mem", "memory"),
        new("hash_mem_multiplier", "memory"),
        new("maintenance_work_mem", "memory"),
        new("temp_buffers", "memory"),
        new("temp_file_limit", "memory"),
        new("effective_cache_size", "memory"),
        new("max_locks_per_transaction", "memory"),
        new("max_prepared_transactions", "memory"),

        // connections
        new("max_connections", "connections"),
        new("superuser_reserved_connections", "connections"),
        new("reserved_connections", "connections", PostgresFeature.ReservedConnections),
        new("idle_in_transaction_session_timeout", "connections"),
        new("idle_session_timeout", "connections"),
        new("statement_timeout", "connections"),
        new("lock_timeout", "connections"),
        new("deadlock_timeout", "connections"),
        new("transaction_timeout", "connections", PostgresFeature.TransactionTimeout),
        new("default_transaction_read_only", "connections"),
        new("default_transaction_isolation", "connections"),
        new("password_encryption", "connections"),
        new("ssl", "connections"),

        // wal
        new("wal_level", "wal"),
        new("wal_buffers", "wal"),
        new("max_wal_size", "wal"),
        new("checkpoint_timeout", "wal"),
        new("checkpoint_completion_target", "wal"),
        new("synchronous_commit", "wal"),
        new("fsync", "wal"),
        new("full_page_writes", "wal"),
        new("archive_mode", "wal"),
        new("max_slot_wal_keep_size", "wal"),
        new("wal_keep_size", "wal"),
        new("max_replication_slots", "wal"),
        new("max_wal_senders", "wal"),
        new("hot_standby_feedback", "wal"),
        new("max_standby_streaming_delay", "wal"),

        // vacuum (and the autovacuum family)
        new("vacuum_cost_limit", "vacuum"),
        new("vacuum_cost_delay", "vacuum"),
        new("vacuum_freeze_min_age", "vacuum"),
        new("vacuum_freeze_table_age", "vacuum"),
        new("vacuum_multixact_freeze_min_age", "vacuum"),
        new("vacuum_multixact_freeze_table_age", "vacuum"),
        new("vacuum_failsafe_age", "vacuum", PostgresFeature.VacuumFailsafeAge),
        new("vacuum_multixact_failsafe_age", "vacuum", PostgresFeature.VacuumFailsafeAge),

        // planner (and the enable_* family)
        new("random_page_cost", "planner"),
        new("seq_page_cost", "planner"),
        new("default_statistics_target", "planner"),
        new("plan_cache_mode", "planner"),
        new("join_collapse_limit", "planner"),
        new("from_collapse_limit", "planner"),
        new("geqo", "planner"),
        new("geqo_threshold", "planner"),
        new("jit", "planner"),
        new("jit_above_cost", "planner"),
        new("jit_inline_above_cost", "planner"),
        new("jit_optimize_above_cost", "planner"),
        new("max_parallel_workers_per_gather", "planner"),
        new("max_parallel_maintenance_workers", "planner"),
        new("max_parallel_workers", "planner"),
        new("max_worker_processes", "planner"),
        new("parallel_setup_cost", "planner"),
        new("parallel_tuple_cost", "planner"),
        new("min_parallel_table_scan_size", "planner"),
        new("min_parallel_index_scan_size", "planner"),

        // io
        new("effective_io_concurrency", "io"),
        new("maintenance_io_concurrency", "io"),

        // statistics
        new("track_counts", "statistics"),
        new("track_activities", "statistics"),
        new("track_io_timing", "statistics"),
        new("track_wal_io_timing", "statistics"),
        new("track_functions", "statistics"),
        new("track_activity_query_size", "statistics"),
        new("compute_query_id", "statistics"),
        new("shared_preload_libraries", "statistics"),
        new("log_min_duration_statement", "statistics"),
        new("log_lock_waits", "statistics"),
        new("log_temp_files", "statistics"),
        new("log_autovacuum_min_duration", "statistics"),
        new("log_autoanalyze_min_duration", "statistics", PostgresFeature.AutoanalyzeLogDuration),
    ];

    /// <summary>The families shown whole: every <c>autovacuum*</c> setting, and every <c>enable_*</c> planner switch.</summary>
    public static IReadOnlyList<CuratedSettingFamily> Families { get; } =
    [
        new("autovacuum", "vacuum"),
        new("enable_", "planner"),
    ];

    /// <summary>The named settings' names.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Settings.Select(static x => x.Name)];

    /// <summary>The families as <c>LIKE</c> patterns.</summary>
    public static IReadOnlyList<string> Patterns { get; } = [.. Families.Select(static x => x.Pattern)];

    /// <summary>Whether the server reports <paramref name="name" />'s value rather than anyone setting it (<see cref="CuratedSetting.Reported" />).</summary>
    public static bool IsReported(string name) =>
        Settings.Any(x => x.Reported && string.Equals(x.Name, name, StringComparison.Ordinal));

    /// <summary>The group of <paramref name="name" />: its own entry's, or its family's, or <see langword="null" />.</summary>
    public static string? GroupOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Settings.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal))?.Group
            ?? Families.FirstOrDefault(x => x.Contains(name))?.Group;
    }
}
