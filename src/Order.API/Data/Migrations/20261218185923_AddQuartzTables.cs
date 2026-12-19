using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Order.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddQuartzTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Quartz's own script. EF's model doesn't know these tables, so a Quartz upgrade that changes
            // its schema needs a new migration written by hand.
            migrationBuilder.Sql(ReadScript("quartz_tables_postgres.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Children first, because of the foreign keys.
            foreach (var table in new[]
                     {
                         "qrtz_fired_triggers", "qrtz_paused_trigger_grps", "qrtz_scheduler_state", "qrtz_locks",
                         "qrtz_simprop_triggers", "qrtz_simple_triggers", "qrtz_cron_triggers", "qrtz_blob_triggers",
                         "qrtz_triggers", "qrtz_job_details", "qrtz_calendars"
                     })
            {
                migrationBuilder.Sql($"DROP TABLE IF EXISTS {table};");
            }
        }

        private static string ReadScript(string name)
        {
            var assembly = typeof(AddQuartzTables).Assembly;
            var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + name, StringComparison.Ordinal));
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
