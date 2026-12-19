using Microsoft.EntityFrameworkCore.Migrations;

namespace Order.API.Data.Migrations;

/// <summary>
/// Quartz's tables, created in slice 4 (<c>AddQuartzTables</c>) and dropped in slice 5 (<c>RemoveQuartzTables</c>),
/// when a deadline column on the saga replaced the scheduler. Kept so both migrations can still run.
/// </summary>
internal static class QuartzSchema
{
    // Children first, because of the foreign keys.
    private static readonly string[] Tables =
    [
        "qrtz_fired_triggers", "qrtz_paused_trigger_grps", "qrtz_scheduler_state", "qrtz_locks",
        "qrtz_simprop_triggers", "qrtz_simple_triggers", "qrtz_cron_triggers", "qrtz_blob_triggers",
        "qrtz_triggers", "qrtz_job_details", "qrtz_calendars"
    ];

    /// <summary>Runs Quartz's own Postgres script (an embedded resource).</summary>
    public static void Create(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReadScript("quartz_tables_postgres.sql"));

    public static void Drop(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
            migrationBuilder.Sql($"DROP TABLE IF EXISTS {table};");
    }

    private static string ReadScript(string name)
    {
        var assembly = typeof(QuartzSchema).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
