using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Sporer.Api.Database;

namespace Sporer.Api.Tests;

[Collection("db")]
public class MigrationTests(DatabaseFixture db)
{
    // The table exactly as the original src/Sporer.Api/DB/01-Create-table.sql created it,
    // applied by hand on the owner's database before migrations existed.
    private const string OldCreateTableScript = """
        CREATE EXTENSION if not exists timescaledb;

        CREATE TABLE locationLog (
            time      TIMESTAMPTZ       NOT NULL,
            longitude DOUBLE precision  NOT NULL,
            latitude  DOUBLE PRECISION  NOT NULL,
            device    text              NOT NULL,
            speed     DOUBLE PRECISION  NULL,
            altitude  numeric           NOT NULL
        );

        SELECT create_hypertable('locationLog', by_range('time'));
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<IReadOnlyList<string>> ColumnNames(string cs, string table)
        => (await Columns(cs, table)).Select(c => c.Name).ToList();

    private static async Task<IReadOnlyList<(string Name, string DataType, string IsNullable)>> Columns(string cs, string table)
        => (await Sql.QueryAsync(cs, """
                select column_name, data_type, is_nullable
                from information_schema.columns
                where table_schema = 'public' and table_name = @table
                order by ordinal_position
                """, new { table }, Ct))
            .Select(r => ((string)r.column_name, (string)r.data_type, (string)r.is_nullable))
            .ToList();

    private static async Task<IReadOnlyList<(string Name, string Definition)>> Indexes(string cs, string table)
        => (await Sql.QueryAsync(cs,
                "select indexname, indexdef from pg_indexes where schemaname = 'public' and tablename = @table order by indexname",
                new { table }, Ct))
            .Select(r => ((string)r.indexname, (string)r.indexdef))
            .ToList();

    private static async Task<IReadOnlyList<(DateTime Time, double Longitude, double Latitude, string Device, double? Speed, decimal Altitude)>> Rows(string cs)
        => (await Sql.QueryAsync(cs,
                "select time, longitude, latitude, device, speed, altitude from locationlog order by time", ct: Ct))
            .Select(r => ((DateTime)r.time, (double)r.longitude, (double)r.latitude, (string)r.device, (double?)r.speed, (decimal)r.altitude))
            .ToList();

    /// <summary>The checks, keys and other constraints of <paramref name="table"/>, by name, as Postgres would write them.</summary>
    private static async Task<IReadOnlyList<(string Name, string Definition)>> Constraints(string cs, string table)
        => (await Sql.QueryAsync(cs,
                """
                select conname, pg_get_constraintdef(oid) as definition from pg_constraint
                where conrelid = to_regclass(@table) order by conname
                """,
                new { table }, Ct))
            .Select(r => ((string)r.conname, (string)r.definition))
            .ToList();

    private static DatabaseWarnings Warnings(ApiFactory api) => api.Services.GetRequiredService<DatabaseWarnings>();

    [Fact]
    public async Task Migrates_fresh_database()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using var api = new ApiFactory(cs);
        _ = api.Services; // starting the host runs the migrations

        Assert.Equal(
            new[] { "time", "longitude", "latitude", "device", "speed", "altitude", "horizontal_accuracy", "motion" },
            await ColumnNames(cs, "locationlog"));
        Assert.True(await Sql.ScalarAsync<bool>(cs, "select to_regclass('dirty_range') is not null", ct: Ct));
        foreach (var table in new[] { "place", "segment", "geocode_cache", "processing_state", "mode_edit", "transit_tile" })
            Assert.True(await Sql.ScalarAsync<bool>(cs, $"select to_regclass('{table}') is not null", ct: Ct), table);
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from processing_state where id = 1", ct: Ct));
        Assert.Contains(("backfill_chunk_attempts", "integer", "NO"), await Columns(cs, "processing_state"));
        Assert.Equal(0, await Sql.ScalarAsync<int>(cs, "select backfill_chunk_attempts from processing_state where id = 1", ct: Ct));
        Assert.True(await Sql.ScalarAsync<bool>(cs,
            "select transit_ready_from is null and transit_ready_to is null and transit_flushed_at is null from processing_state where id = 1", ct: Ct));
        Assert.Empty(Warnings(api).Items);
    }

    [Fact]
    public async Task Migrates_existing_database_keeping_rows()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        await Sql.ExecAsync(cs, """
            insert into locationlog (time, longitude, latitude, device, speed, altitude) values
              ('2026-01-01T08:00:00Z', 10.10, 59.10, 'phone-a', 1.5, 11),
              ('2026-01-01T08:05:00Z', 10.20, 59.20, 'phone-a', null, 12.5),
              ('2026-02-03T09:00:00Z', 10.30, 59.30, 'phone-b', 0, 13)
            """, ct: Ct);
        var columnsBefore = await Columns(cs, "locationlog");
        var indexesBefore = await Indexes(cs, "locationlog");
        var rowsBefore = await Rows(cs);
        Assert.Equal(3, rowsBefore.Count);

        await using var api = new ApiFactory(cs);
        _ = api.Services;

        Assert.Equal(
            columnsBefore.Concat(new[] { ("horizontal_accuracy", "double precision", "YES"), ("motion", "ARRAY", "YES") }),
            await Columns(cs, "locationlog"));
        Assert.Equal(indexesBefore, await Indexes(cs, "locationlog"));
        Assert.Equal(rowsBefore, await Rows(cs));
        Assert.Equal(0, await Sql.ScalarAsync<int>(cs,
            "select count(*) from locationlog where horizontal_accuracy is not null or motion is not null", ct: Ct));
    }

    [Fact]
    public async Task Migration_0005_creates_the_trip_tables_and_leaves_locationlog_alone()
    {
        // A database as the owner has it before any migration, with rows in it: the snapshot is taken from that table, as
        // Migrates_existing_database_keeping_rows does, and not from one that 0005 has already been through once.
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        await Sql.ExecAsync(cs, """
            insert into locationlog (time, longitude, latitude, device, speed, altitude) values
              ('2026-01-01T08:00:00Z', 10.10, 59.10, 'phone-a', 1.5, 11),
              ('2026-02-03T09:00:00Z', 10.30, 59.30, 'phone-b', 0, 13)
            """, ct: Ct);
        var columnsBefore = await Columns(cs, "locationlog");
        var indexesBefore = await Indexes(cs, "locationlog");
        var rowsBefore = await Rows(cs);
        Assert.Equal(2, rowsBefore.Count);

        await using (var first = new ApiFactory(cs))
            _ = first.Services;

        // Take 0005 back out, as it is on a database that has not seen it yet, and let the app apply it to one that has data.
        await Sql.ExecAsync(cs, "drop table night_refresh, trip, home_period, night", ct: Ct);
        Assert.Equal(1, await Sql.ScalarAsync<int>(cs, "delete from schemaversions where scriptname like '%0005_home_trips.sql' returning 1", ct: Ct));
        await using var api = new ApiFactory(cs);
        _ = api.Services;

        Assert.Equal(
            new[]
            {
                ("date", "date", "NO"), ("instant_utc", "timestamp with time zone", "NO"), ("zone", "text", "NO"), ("source", "text", "NO"),
                ("place_id", "bigint", "YES"), ("latitude", "double precision", "YES"), ("longitude", "double precision", "YES"),
            },
            await Columns(cs, "night"));
        Assert.Equal(
            new[]
            {
                ("id", "bigint", "NO"), ("place_id", "bigint", "NO"), ("from_date", "date", "NO"), ("to_date", "date", "YES"),
                ("source", "text", "NO"),
            },
            await Columns(cs, "home_period"));
        Assert.Equal(
            new[]
            {
                ("id", "date", "NO"), ("last_night", "date", "NO"), ("nights", "integer", "NO"),
                ("start_utc", "timestamp with time zone", "NO"), ("end_utc", "timestamp with time zone", "YES"),
                ("start_tz", "text", "NO"), ("end_tz", "text", "NO"), ("local_start_date", "date", "NO"), ("local_end_date", "date", "NO"),
            },
            await Columns(cs, "trip"));
        Assert.Equal(
            new[] { ("id", "integer", "NO"), ("from_utc", "timestamp with time zone", "YES"), ("to_utc", "timestamp with time zone", "YES") },
            await Columns(cs, "night_refresh"));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from night_refresh where id = 1 and from_utc is null and to_utc is null", ct: Ct));
        Assert.Contains("ix_home_period_dates", (await Indexes(cs, "home_period")).Select(i => i.Name));

        Assert.Equal(
            columnsBefore.Concat(new[] { ("horizontal_accuracy", "double precision", "YES"), ("motion", "ARRAY", "YES") }),
            await Columns(cs, "locationlog")); // the two columns of 0002, and nothing from 0005
        Assert.Equal(indexesBefore, await Indexes(cs, "locationlog"));
        Assert.Equal(rowsBefore, await Rows(cs));
        Assert.Empty(Warnings(api).Items);
    }

    [Fact]
    public async Task Migration_0006_creates_its_tables_and_leaves_locationlog_alone()
    {
        // A database as the owner has it before any migration, with rows in it, as the 0005 test starts.
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        await Sql.ExecAsync(cs, """
            insert into locationlog (time, longitude, latitude, device, speed, altitude) values
              ('2026-01-01T08:00:00Z', 10.10, 59.10, 'phone-a', 1.5, 11),
              ('2026-02-03T09:00:00Z', 10.30, 59.30, 'phone-b', 0, 13)
            """, ct: Ct);
        var columnsBefore = await Columns(cs, "locationlog");
        var indexesBefore = await Indexes(cs, "locationlog");
        var rowsBefore = await Rows(cs);
        Assert.Equal(2, rowsBefore.Count);

        await using (var first = new ApiFactory(cs))
            _ = first.Services;
        var tripColumnsBefore = await Columns(cs, "trip");
        Assert.Contains(("name", "text", "YES"), tripColumnsBefore);
        Assert.Contains(("detected_id", "date", "YES"), tripColumnsBefore);

        // Take 0006 back out, as it is on a database that has not seen it yet (a trip row from before it has no such columns), and let
        // the app apply it to one that has data.
        await Sql.ExecAsync(cs,
            """
            insert into trip (id, last_night, nights, start_utc, end_utc, start_tz, end_tz, local_start_date, local_end_date)
            values ('2026-01-05', '2026-01-06', 2, '2026-01-05T10:00:00Z', null, 'Europe/Oslo', 'Europe/Oslo', '2026-01-05', '2026-01-07');
            drop table excluded_point, trip_edit, app_setting;
            alter table trip drop column name, drop column detected_id;
            """, ct: Ct);
        Assert.Equal(1, await Sql.ScalarAsync<int>(cs, "delete from schemaversions where scriptname like '%0006_edits.sql' returning 1", ct: Ct));
        await using var api = new ApiFactory(cs);
        _ = api.Services;

        Assert.Equal(
            new[]
            {
                ("device", "text", "NO"), ("time", "timestamp with time zone", "NO"), ("batch_id", "uuid", "NO"),
                ("excluded_at", "timestamp with time zone", "NO"),
            },
            await Columns(cs, "excluded_point"));
        Assert.Equal(
            new[]
            {
                ("detected_id", "date", "NO"), ("detected_last_night", "date", "NO"), ("name", "text", "YES"), ("start_date", "date", "YES"),
                ("end_date", "date", "YES"), ("deleted", "boolean", "NO"), ("deleted_label", "text", "YES"),
                ("updated_at", "timestamp with time zone", "NO"),
            },
            await Columns(cs, "trip_edit"));
        Assert.Equal(
            new[] { ("key", "text", "NO"), ("value", "jsonb", "NO"), ("updated_at", "timestamp with time zone", "NO") },
            await Columns(cs, "app_setting"));
        Assert.Equal(tripColumnsBefore, await Columns(cs, "trip")); // the two nullable columns, back at the end
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from trip where id = '2026-01-05' and name is null and detected_id is null", ct: Ct));
        Assert.Contains("ix_excluded_point_batch", (await Indexes(cs, "excluded_point")).Select(i => i.Name));

        // What the tables default to, and what keys them.
        await Sql.ExecAsync(cs,
            """
            insert into excluded_point (device, time, batch_id) values ('phone-a', '2026-01-01T08:00:00Z', '3b1d8e0a-6f35-4c43-9e0c-2f6a7d1a9c11');
            insert into trip_edit (detected_id, detected_last_night) values ('2026-01-05', '2026-01-06');
            insert into app_setting (key, value) values ('tripMinDistanceKm', '80');
            """, ct: Ct);
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from excluded_point where excluded_at is not null", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from trip_edit where deleted = false and name is null and start_date is null and end_date is null and deleted_label is null", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from app_setting where key = 'tripMinDistanceKm' and updated_at is not null", ct: Ct));
        foreach (var duplicate in new[]
        {
            "insert into excluded_point (device, time, batch_id) values ('phone-a', '2026-01-01T08:00:00Z', '4c2e9f1b-7a46-4d54-8f1d-3a7b8e2bad22')",
            "insert into trip_edit (detected_id, detected_last_night) values ('2026-01-05', '2026-01-07')",
            "insert into app_setting (key, value) values ('tripMinDistanceKm', '90')",
        })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => Sql.ExecAsync(cs, duplicate, ct: Ct));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        }

        Assert.Equal(
            columnsBefore.Concat(new[] { ("horizontal_accuracy", "double precision", "YES"), ("motion", "ARRAY", "YES") }),
            await Columns(cs, "locationlog")); // the two columns of 0002, and nothing from 0006
        Assert.Equal(indexesBefore, await Indexes(cs, "locationlog"));
        Assert.Equal(rowsBefore, await Rows(cs));
        Assert.Empty(Warnings(api).Items);
    }

    [Fact]
    public async Task Migration_0007_lets_moves_be_buses_and_trains_and_leaves_locationlog_alone()
    {
        // A database as the owner has it before any migration, with rows in it, as the 0005 test starts.
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        await Sql.ExecAsync(cs, """
            insert into locationlog (time, longitude, latitude, device, speed, altitude) values
              ('2026-01-01T08:00:00Z', 10.10, 59.10, 'phone-a', 1.5, 11),
              ('2026-02-03T09:00:00Z', 10.30, 59.30, 'phone-b', 0, 13)
            """, ct: Ct);
        var columnsBefore = await Columns(cs, "locationlog");
        var indexesBefore = await Indexes(cs, "locationlog");
        var rowsBefore = await Rows(cs);
        Assert.Equal(2, rowsBefore.Count);

        await using (var first = new ApiFactory(cs))
            _ = first.Services;
        var segmentColumns = await Columns(cs, "segment");
        Assert.Equal(("mode_edited", "boolean", "NO"), segmentColumns[^1]);
        var stateColumns = await Columns(cs, "processing_state");
        Assert.Equal(
            new[]
            {
                ("transit_ready_from", "timestamp with time zone", "YES"), ("transit_ready_to", "timestamp with time zone", "YES"),
                ("transit_flushed_at", "timestamp with time zone", "YES"),
            },
            stateColumns.TakeLast(3));

        // Take 0007 back out, as it is on a database that has not seen it yet (a move stored with the old check, and no column for the
        // owner's mode), and let the app apply it to one that has data.
        await Sql.ExecAsync(cs,
            """
            drop table mode_edit, transit_tile;
            alter table processing_state drop column transit_ready_from, drop column transit_ready_to, drop column transit_flushed_at;
            alter table segment drop column mode_edited;
            alter table segment drop constraint segment_mode_check;
            alter table segment add constraint segment_mode_check check (mode in ('walk','cycle','drive','flight'));
            insert into segment (kind, start_utc, end_utc, start_tz, end_tz, local_start_date, local_end_date, mode, distance_m)
            values ('move', '2026-01-01T08:00:00Z', '2026-01-01T08:30:00Z', 'Europe/Oslo', 'Europe/Oslo', '2026-01-01', '2026-01-01', 'drive', 4000);
            """, ct: Ct);
        Assert.Equal(1, await Sql.ScalarAsync<int>(cs, "delete from schemaversions where scriptname like '%0007_transit.sql' returning 1", ct: Ct));
        await using var api = new ApiFactory(cs);
        _ = api.Services;

        Assert.Equal(segmentColumns, await Columns(cs, "segment")); // the column, back at the end
        Assert.Equal(stateColumns, await Columns(cs, "processing_state")); // the three, back at the end
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from segment where mode = 'drive' and mode_edited = false", ct: Ct));
        Assert.Contains(("segment_mode_check",
                "CHECK ((mode = ANY (ARRAY['walk'::text, 'cycle'::text, 'drive'::text, 'bus'::text, 'train'::text, 'flight'::text])))"),
            await Constraints(cs, "segment"));
        Assert.Equal(
            new[]
            {
                ("id", "bigint", "NO"), ("from_utc", "timestamp with time zone", "NO"), ("to_utc", "timestamp with time zone", "NO"),
                ("mode", "text", "NO"), ("created_at", "timestamp with time zone", "NO"),
            },
            await Columns(cs, "mode_edit"));
        Assert.Contains("ix_mode_edit_from", (await Indexes(cs, "mode_edit")).Select(i => i.Name));
        Assert.Equal(
            new[]
            {
                ("kind", "text", "NO"), ("lat_index", "integer", "NO"), ("lon_index", "integer", "NO"), ("state", "text", "NO"),
                ("lines", "bytea", "YES"), ("line_count", "integer", "NO"), ("attempts", "integer", "NO"),
                ("next_attempt_at", "timestamp with time zone", "YES"), ("last_error", "text", "YES"),
                ("fetched_at", "timestamp with time zone", "YES"), ("waiting_from", "timestamp with time zone", "YES"),
                ("waiting_to", "timestamp with time zone", "YES"),
            },
            await Columns(cs, "transit_tile"));
        Assert.Contains("ix_transit_tile_waiting", (await Indexes(cs, "transit_tile")).Select(i => i.Name));
        Assert.Contains(("transit_tile_done_has_lines",
                "CHECK (((state <> 'done'::text) OR ((lines IS NOT NULL) AND (fetched_at IS NOT NULL))))"),
            await Constraints(cs, "transit_tile"));

        // What the new check and tables accept, default to, and key on.
        await Sql.ExecAsync(cs,
            """
            update segment set mode = 'train';
            update segment set mode = 'bus';
            insert into mode_edit (from_utc, to_utc, mode) values ('2026-01-01T08:00:00Z', '2026-01-01T08:30:00Z', 'train');
            insert into transit_tile (kind, lat_index, lon_index) values ('rail', 599, 107), ('bus', 599, 107);
            """, ct: Ct);
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from mode_edit where created_at is not null", ct: Ct));
        Assert.Equal(2, await Sql.ScalarAsync<long>(cs,
            "select count(*) from transit_tile where state = 'pending' and lines is null and line_count = 0 and attempts = 0 and next_attempt_at is null", ct: Ct));
        foreach (var refused in new[]
        {
            "update segment set mode = 'boat'",
            "insert into mode_edit (from_utc, to_utc, mode) values ('2026-01-01T08:00:00Z', '2026-01-01T08:30:00Z', 'boat')",
            "insert into mode_edit (from_utc, to_utc, mode) values ('2026-01-01T08:30:00Z', '2026-01-01T08:00:00Z', 'walk')",
            "insert into transit_tile (kind, lat_index, lon_index) values ('ferry', 599, 107)",
            "insert into transit_tile (kind, lat_index, lon_index, state) values ('rail', 600, 107, 'fetching')",
            "insert into transit_tile (kind, lat_index, lon_index) values ('rail', 900, 107)",
            "insert into transit_tile (kind, lat_index, lon_index) values ('rail', 599, 1800)",
            // A fetched tile holds its lines and when they were fetched: without them it would be neither cached nor waiting.
            "insert into transit_tile (kind, lat_index, lon_index, state, fetched_at) values ('rail', 598, 107, 'done', '2026-01-02T00:00:00Z')",
            "insert into transit_tile (kind, lat_index, lon_index, state, lines) values ('rail', 598, 107, 'done', '\\x0100000000'::bytea)",
            "update transit_tile set state = 'done', lines = null, fetched_at = '2026-01-02T00:00:00Z' where lat_index = 599",
        })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => Sql.ExecAsync(cs, refused, ct: Ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        }
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() =>
            Sql.ExecAsync(cs, "insert into transit_tile (kind, lat_index, lon_index) values ('rail', 599, 107)", ct: Ct));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);

        Assert.Equal(
            columnsBefore.Concat(new[] { ("horizontal_accuracy", "double precision", "YES"), ("motion", "ARRAY", "YES") }),
            await Columns(cs, "locationlog")); // the two columns of 0002, and nothing from 0007
        Assert.Equal(indexesBefore, await Indexes(cs, "locationlog"));
        Assert.Equal(rowsBefore, await Rows(cs));
        Assert.Empty(Warnings(api).Items);
    }

    [Fact]
    public async Task Migration_0008_lets_a_tile_hold_bus_stops_on_a_database_that_has_tiles()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using (var first = new ApiFactory(cs))
            _ = first.Services;
        const string check = "CHECK ((kind = ANY (ARRAY['rail'::text, 'bus'::text, 'busstop'::text])))";
        Assert.Contains(("transit_tile_kind_check", check), await Constraints(cs, "transit_tile"));

        // Take 0008 back out, as it is on a database that has not seen it yet and has tiles, and let the app apply it.
        await Sql.ExecAsync(cs,
            """
            alter table transit_tile drop constraint transit_tile_kind_check;
            alter table transit_tile add constraint transit_tile_kind_check check (kind in ('rail','bus'));
            insert into transit_tile (kind, lat_index, lon_index, state, lines, line_count, fetched_at)
            values ('rail', 599, 107, 'done', '\x0100000000'::bytea, 0, '2026-01-02T00:00:00Z'), ('bus', 599, 107, 'done', '\x0100000000'::bytea, 0, '2026-01-02T00:00:00Z');
            """, ct: Ct);
        Assert.Equal(1, await Sql.ScalarAsync<int>(cs, "delete from schemaversions where scriptname like '%0008_bus_stops.sql' returning 1", ct: Ct));
        await using var api = new ApiFactory(cs);
        _ = api.Services;

        Assert.Contains(("transit_tile_kind_check", check), await Constraints(cs, "transit_tile"));
        Assert.Equal(2, await Sql.ScalarAsync<long>(cs, "select count(*) from transit_tile where state = 'done'", ct: Ct)); // the tiles are kept
        await Sql.ExecAsync(cs, "insert into transit_tile (kind, lat_index, lon_index) values ('busstop', 599, 107)", ct: Ct);
        var refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            Sql.ExecAsync(cs, "insert into transit_tile (kind, lat_index, lon_index) values ('station', 599, 107)", ct: Ct));
        Assert.Equal("transit_tile_kind_check", refused.ConstraintName);
    }

    [Fact]
    public async Task Second_startup_does_not_run_migrations_again()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using (var first = new ApiFactory(cs))
            _ = first.Services;
        var applied = await Sql.ScalarAsync<int>(cs, "select count(*) from schemaversions", ct: Ct);
        Assert.Equal(8, applied);

        await using var second = new ApiFactory(cs);
        _ = second.Services;

        Assert.Equal(applied, await Sql.ScalarAsync<int>(cs, "select count(*) from schemaversions", ct: Ct));
    }

    [Fact]
    public async Task Rerunning_every_script_on_a_migrated_database_succeeds_and_changes_nothing()
    {
        // DbUp journals scripts by name: if the journal is lost, or a script is renamed, they all run again.
        var cs = await db.CreateDatabaseAsync(Ct);
        await using (var first = new ApiFactory(cs))
            _ = first.Services;
        await Sql.ExecAsync(cs, "insert into locationlog (time, longitude, latitude, device, speed, altitude) values ('2026-01-01T08:00:00Z', 10.1, 59.1, 'phone', 1, 11)", ct: Ct);
        await Sql.ExecAsync(cs, "update processing_state set algorithm_version = '1:abc', backfill_cursor = '2026-01-01T00:00:00Z', last_error = 'kept'", ct: Ct);
        var placeId = await Sql.ScalarAsync<long>(cs, "insert into place (latitude, longitude, user_name) values (59.1, 10.1, 'Mine') returning id", ct: Ct);
        await Sql.ExecAsync(cs,
            """
            insert into segment (kind, start_utc, end_utc, start_tz, end_tz, local_start_date, local_end_date, place_id)
            values ('stay', '2026-01-01T08:00:00Z', '2026-01-01T09:00:00Z', 'Europe/Oslo', 'Europe/Oslo', '2026-01-01', '2026-01-01', @placeId)
            """, new { placeId }, Ct);
        await Sql.ExecAsync(cs, "insert into dirty_range (from_utc, to_utc) values ('2026-01-01T08:00:00Z', '2026-01-01T09:00:00Z')", ct: Ct);
        await Sql.ExecAsync(cs,
            """
            insert into night (date, instant_utc, zone, source, place_id, latitude, longitude)
            values ('2025-12-31', '2026-01-01T02:00:00Z', 'Europe/Oslo', 'stay', @placeId, 59.1, 10.1);
            insert into home_period (place_id, from_date, to_date, source) values (@placeId, '2025-12-31', null, 'user');
            insert into trip (id, last_night, nights, start_utc, end_utc, start_tz, end_tz, local_start_date, local_end_date)
            values ('2026-01-05', '2026-01-06', 2, '2026-01-05T10:00:00Z', null, 'Europe/Oslo', 'Europe/Oslo', '2026-01-05', '2026-01-07');
            update night_refresh set from_utc = '2026-01-01T00:00:00Z', to_utc = '2026-01-02T00:00:00Z';
            update trip set name = 'My trip', detected_id = '2026-01-05';
            insert into excluded_point (device, time, batch_id) values ('phone', '2026-01-01T08:00:00Z', '3b1d8e0a-6f35-4c43-9e0c-2f6a7d1a9c11');
            insert into trip_edit (detected_id, detected_last_night, name) values ('2026-01-05', '2026-01-06', 'My trip');
            insert into app_setting (key, value) values ('tripMinDistanceKm', '80'::jsonb);
            insert into segment (kind, start_utc, end_utc, start_tz, end_tz, local_start_date, local_end_date, mode, mode_edited)
            values ('move', '2026-01-01T09:00:00Z', '2026-01-01T09:30:00Z', 'Europe/Oslo', 'Europe/Oslo', '2026-01-01', '2026-01-01', 'train', true);
            insert into mode_edit (from_utc, to_utc, mode) values ('2026-01-01T09:00:00Z', '2026-01-01T09:30:00Z', 'train');
            insert into transit_tile (kind, lat_index, lon_index, state, lines, line_count, fetched_at)
            values ('rail', 591, 101, 'done', '\x0100000000'::bytea, 0, '2026-01-02T00:00:00Z');
            insert into transit_tile (kind, lat_index, lon_index) values ('busstop', 591, 101);
            """, new { placeId }, Ct);
        var tables = new[]
        {
            "locationlog", "dirty_range", "place", "segment", "geocode_cache", "processing_state",
            "night", "home_period", "trip", "night_refresh", "excluded_point", "trip_edit", "app_setting", "mode_edit", "transit_tile",
        };
        var columns = new Dictionary<string, IReadOnlyList<(string, string, string)>>();
        var indexes = new Dictionary<string, IReadOnlyList<(string, string)>>();
        var constraints = new Dictionary<string, IReadOnlyList<(string, string)>>();
        foreach (var table in tables)
        {
            columns[table] = await Columns(cs, table);
            indexes[table] = await Indexes(cs, table);
            constraints[table] = await Constraints(cs, table);
        }
        await Sql.ExecAsync(cs, "delete from schemaversions", ct: Ct);

        await using var second = new ApiFactory(cs);
        _ = second.Services; // does not throw

        Assert.Equal(8, await Sql.ScalarAsync<int>(cs, "select count(*) from schemaversions", ct: Ct));
        foreach (var table in tables)
        {
            Assert.Equal(columns[table], await Columns(cs, table));
            Assert.Equal(indexes[table], await Indexes(cs, table));
            Assert.Equal(constraints[table], await Constraints(cs, table));
        }
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from locationlog", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from place where user_name = 'Mine'", ct: Ct));
        Assert.Equal(2, await Sql.ScalarAsync<long>(cs, "select count(*) from segment", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from segment where mode = 'train' and mode_edited", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from mode_edit where mode = 'train'", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from transit_tile where state = 'done' and lines is not null", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from dirty_range", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from night", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from home_period", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from trip where name = 'My trip' and detected_id = '2026-01-05'", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from excluded_point", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from trip_edit where name = 'My trip'", ct: Ct));
        Assert.Equal(1, await Sql.ScalarAsync<long>(cs, "select count(*) from app_setting where value = '80'::jsonb", ct: Ct));
        var refresh = await Sql.SingleAsync(cs, "select count(*) over () as n, from_utc, to_utc from night_refresh", ct: Ct);
        Assert.Equal((1L, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)),
            ((long)refresh.n, ((DateTime)refresh.from_utc).ToUniversalTime(), ((DateTime)refresh.to_utc).ToUniversalTime())); // still the one row, not reset
        var state = await Sql.SingleAsync(cs, "select count(*) over () as n, algorithm_version, last_error from processing_state", ct: Ct);
        Assert.Equal((1L, "1:abc", "kept"), ((long)state.n, (string)state.algorithm_version, (string)state.last_error)); // still the one row, not reset
    }

    [Fact]
    public async Task Warns_when_retention_policy_exists()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        await Sql.ExecAsync(cs, "SELECT add_retention_policy('locationlog', INTERVAL '5 years')", ct: Ct);

        await using var api = new ApiFactory(cs);

        Assert.Contains(Warnings(api).Items, w => w.Contains("retention", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Warns_when_compression_enabled()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        // Test setup on a throwaway database only; the application never alters compression.
        await Sql.ExecAsync(cs, "ALTER TABLE locationlog SET (timescaledb.compress)", ct: Ct);

        await using var api = new ApiFactory(cs);

        Assert.Contains(Warnings(api).Items, w => w.Contains("compression", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(
            new[] { "time", "longitude", "latitude", "device", "speed", "altitude", "horizontal_accuracy", "motion" },
            await ColumnNames(cs, "locationlog"));
    }

    [Fact]
    public async Task Inspection_failures_become_warnings_instead_of_throwing()
    {
        // Without the timescaledb extension there are no timescaledb_information views, like on a
        // TimescaleDB version whose catalog differs: every check fails. The test image installs the
        // extension in template1, so a new database has it and the test drops it (throwaway DB only).
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, "DROP EXTENSION IF EXISTS timescaledb", ct: Ct);
        await Sql.ExecAsync(cs, "CREATE TABLE locationLog (time timestamptz NOT NULL)", ct: Ct); // there is a table to inspect
        Assert.False(await Sql.ScalarAsync<bool>(cs, "select to_regnamespace('timescaledb_information') is not null", ct: Ct));
        await using var dataSource = NpgsqlDataSource.Create(cs);

        var warnings = await DatabaseInspector.InspectAsync(dataSource, Ct);

        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("Could not check retention", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("Could not check compression", StringComparison.Ordinal));
        Assert.All(warnings, w => Assert.Contains("timescaledb_information", w));
    }

    [Fact]
    public async Task Inspection_failures_of_any_kind_become_warnings()
    {
        // A catalog whose column has another type than expected fails in the driver's conversion, not in the database:
        // the exception is not an NpgsqlException, and the check must still only warn.
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, "DROP EXTENSION IF EXISTS timescaledb", ct: Ct);
        await Sql.ExecAsync(cs,
            """
            CREATE TABLE locationLog (time timestamptz NOT NULL);
            CREATE SCHEMA timescaledb_information;
            CREATE VIEW timescaledb_information.jobs AS SELECT 'policy_retention'::text AS proc_name, 'locationlog'::text AS hypertable_name;
            CREATE VIEW timescaledb_information.hypertables AS SELECT 'locationlog'::text AS hypertable_name, 'perhaps'::text AS compression_enabled;
            """, ct: Ct);
        await using var dataSource = NpgsqlDataSource.Create(cs);

        var warnings = await DatabaseInspector.InspectAsync(dataSource, Ct);

        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("retention policy exists", StringComparison.OrdinalIgnoreCase)); // the check that worked
        Assert.Contains(warnings, w => w.StartsWith("Could not check compression", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Inspection_has_nothing_to_say_before_locationlog_exists()
    {
        // A new database is inspected before the migrations have created anything, perhaps without even the extension.
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, "DROP EXTENSION IF EXISTS timescaledb", ct: Ct);
        await using var dataSource = NpgsqlDataSource.Create(cs);

        Assert.Empty(await DatabaseInspector.InspectAsync(dataSource, Ct));
    }

    [Fact]
    public async Task Warnings_about_locationlog_are_logged_even_when_a_migration_then_fails()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await Sql.ExecAsync(cs, OldCreateTableScript, ct: Ct);
        await Sql.ExecAsync(cs, "SELECT add_retention_policy('locationlog', INTERVAL '5 years')", ct: Ct);
        await Sql.ExecAsync(cs, "CREATE TABLE segment (unrelated int)", ct: Ct); // not the table 0003 expects: it cannot index it
        var log = new CapturingLoggerProvider();
        await using var api = new ApiFactory(cs, configureServices: services => services.AddSingleton<ILoggerProvider>(log));

        Assert.ThrowsAny<Exception>(() => api.Services); // the app does not start

        Assert.Contains(log.Entries, e => e.Message.Contains("retention", StringComparison.OrdinalIgnoreCase));
    }
}
