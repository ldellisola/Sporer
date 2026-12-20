using System.Data;
using System.Globalization;
using Dapper;
using Npgsql;
using Sporer.Api.Features.Timeline;

namespace Sporer.Api.Features.Recap;

/// <summary>
/// The rows a recap is worked out from (see <see cref="Recap.Build"/>), read by <see cref="RecapStore.ReadAsync"/>. Every time is UTC and
/// every place is the one that survives merges.
/// </summary>
public sealed record RecapRows(
    DateOnly? FirstDate,
    DateOnly? LastDate,
    IReadOnlyList<RecapMove> Moves,
    IReadOnlyList<RecapStay> Stays,
    IReadOnlyList<RecapNight> Nights,
    IReadOnlySet<long> PlacesBefore,
    IReadOnlySet<string> CitiesBefore,
    IReadOnlySet<string> CountriesBefore,
    RecapFlightEnds? LongestFlightEnds);

/// <summary>A move that starts on a date of the period, as stored: its distance is 0 when it has none.</summary>
public sealed record RecapMove(long Id, string? Mode, DateTime StartUtc, DateTime EndUtc, string StartZone, DateOnly LocalStartDate, double DistanceM);

/// <summary>
/// A stay whose local dates overlap the period. <paramref name="Seconds"/> is the part of it inside the period (as the range clips it);
/// the position is the stay's own centre, else its place's, and null when it has neither. The place fields are null for a stay with no
/// place, or whose merges never end.
/// </summary>
public sealed record RecapStay(
    long? PlaceId, string? Name, string? City, string? Country, double? PlaceLat, double? PlaceLon,
    double? Lat, double? Lon, string StartZone, DateOnly LocalStartDate, long Seconds);

/// <summary>A stored night of the period, with the city and country of its surviving place when it has one.</summary>
public sealed record RecapNight(DateOnly Date, bool Known, string? City, string? Country, double? Lat, double? Lon);

/// <summary>Where the longest flight of the period left from and arrived at: the city, else the country, of the stays either side of it.</summary>
public sealed record RecapFlightEnds(string? From, string? To);

/// <summary>Reads what a recap of a stretch of local days is made of.</summary>
public sealed class RecapStore(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// The first and the last local date of the timeline (of any segment), or nulls when it has none: the span "all time" stands for.
    /// </summary>
    public async Task<(DateOnly? First, DateOnly? Last)> SpanAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleAsync<SpanRow>(new CommandDefinition(
            "select to_char(min(local_start_date), 'YYYY-MM-DD') as First, to_char(max(local_end_date), 'YYYY-MM-DD') as Last from segment",
            cancellationToken: ct));
        return (ParseNullable(row.First), ParseNullable(row.Last));
    }

    /// <summary>
    /// Everything of the timeline that a recap of <paramref name="from"/> to <paramref name="to"/> (local dates, both included) is made
    /// of, in one snapshot. The longest flight is not known before the moves are read, so the ends of it are looked up here, in the same
    /// snapshot, once they are.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <b>move</b> belongs to the period by the date it starts on, so that two periods side by side never count one twice. A <b>stay</b>
    /// belongs to it when its local dates overlap it (as in the range), and its seconds are clipped to the period on the clock of its own
    /// start zone. A <b>night</b> belongs to it by its date.
    /// </para>
    /// <para>
    /// "Before" is every stay that starts on a date before the period: the places, cities (<c>city|country</c>) and countries they were at,
    /// which is how a place of the period is told to be new.
    /// </para>
    /// </remarks>
    public async Task<RecapRows> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var parameters = new { From = from, To = to };
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        var span = await connection.QuerySingleAsync<SpanRow>(new CommandDefinition(
            "select to_char(min(local_start_date), 'YYYY-MM-DD') as First, to_char(max(local_end_date), 'YYYY-MM-DD') as Last from segment",
            transaction: transaction, cancellationToken: ct));

        var moves = await connection.QueryAsync<MoveRow>(new CommandDefinition(
            """
            select id as Id, mode as Mode, start_utc as StartUtc, end_utc as EndUtc, start_tz as StartZone,
                   to_char(local_start_date, 'YYYY-MM-DD') as LocalStartDate, coalesce(distance_m, 0) as DistanceM
            from segment
            where kind = 'move' and local_start_date between @From and @To
            order by start_utc, id
            """,
            parameters, transaction, cancellationToken: ct));

        var stays = await connection.QueryAsync<StayRow>(new CommandDefinition(
            $"""
            with recursive
            stays as (
                select place_id, start_utc, end_utc, start_tz, local_start_date, latitude, longitude
                from segment
                where kind = 'stay' and local_start_date <= @To and local_end_date >= @From
            ),
            named as (
                select place_id from stays where place_id is not null
            ),
            {PlaceStore.Survivors}
            select sv.id as PlaceId, coalesce(p.user_name, p.osm_name) as Name, p.city as City, p.country as Country,
                   p.latitude as PlaceLat, p.longitude as PlaceLon, st.latitude as Lat, st.longitude as Lon,
                   st.start_tz as StartZone, to_char(st.local_start_date, 'YYYY-MM-DD') as LocalStartDate,
                   extract(epoch from least(st.end_utc, (@To::date + 1)::timestamp at time zone st.start_tz)
                                    - greatest(st.start_utc, @From::date::timestamp at time zone st.start_tz))::double precision as Seconds
            from stays st
            left join survivor sv on sv.origin = st.place_id
            left join place p on p.id = sv.id
            order by st.start_utc
            """,
            parameters, transaction, cancellationToken: ct));

        var nights = await connection.QueryAsync<NightRow>(new CommandDefinition(
            $"""
            with recursive
            named as (
                select place_id from night where date between @From and @To and place_id is not null
            ),
            {PlaceStore.Survivors}
            select to_char(n.date, 'YYYY-MM-DD') as Date, (n.latitude is not null and n.longitude is not null) as Known,
                   p.city as City, p.country as Country, n.latitude as Lat, n.longitude as Lon
            from night n
            left join survivor sv on sv.origin = n.place_id
            left join place p on p.id = sv.id
            where n.date between @From and @To
            order by n.date
            """,
            parameters, transaction, cancellationToken: ct));

        var before = await connection.QueryAsync<BeforeRow>(new CommandDefinition(
            $"""
            with recursive
            named as (
                select distinct place_id from segment where kind = 'stay' and place_id is not null and local_start_date < @From
            ),
            {PlaceStore.Survivors}
            select distinct sv.id as PlaceId, p.city as City, p.country as Country
            from named
            join survivor sv on sv.origin = named.place_id
            join place p on p.id = sv.id
            """,
            parameters, transaction, cancellationToken: ct));

        var moveList = moves.Select(m => new RecapMove(
            m.Id, m.Mode, AsUtc(m.StartUtc), AsUtc(m.EndUtc), m.StartZone, Parse(m.LocalStartDate), m.DistanceM)).ToList();

        // The ends of the longest flight: the city of the stay that ended last before it took off, and of the first that began after it
        // landed. The place of a stay is its own here, not its survivor's: places merged together are next to each other, in one city.
        RecapFlightEnds? ends = null;
        if (moveList.Where(m => m.Mode == "flight").OrderByDescending(m => m.DistanceM).ThenBy(m => m.StartUtc).FirstOrDefault() is { } longest)
        {
            var row = await connection.QuerySingleAsync<EndsRow>(new CommandDefinition(
                """
                select
                    (select coalesce(p.city, p.country) from segment s join place p on p.id = s.place_id
                     where s.kind = 'stay' and s.end_utc <= @Start order by s.end_utc desc limit 1) as FromName,
                    (select coalesce(p.city, p.country) from segment s join place p on p.id = s.place_id
                     where s.kind = 'stay' and s.start_utc >= @End order by s.start_utc limit 1) as ToName
                """,
                new { Start = longest.StartUtc, End = longest.EndUtc }, transaction, cancellationToken: ct));
            ends = new RecapFlightEnds(row.FromName, row.ToName);
        }

        await transaction.CommitAsync(ct);

        var beforeList = before.ToList();
        return new RecapRows(
            ParseNullable(span.First),
            ParseNullable(span.Last),
            moveList,
            [
                .. stays.Select(s => new RecapStay(
                    s.PlaceId, s.Name, s.City, s.Country, s.PlaceLat, s.PlaceLon, s.Lat, s.Lon, s.StartZone, Parse(s.LocalStartDate),
                    (long)Math.Round(s.Seconds))),
            ],
            [.. nights.Select(n => new RecapNight(Parse(n.Date), n.Known, n.City, n.Country, n.Lat, n.Lon))],
            beforeList.Select(b => b.PlaceId).ToHashSet(),
            beforeList.Select(b => Recap.CityKey(b.City, b.Country)).OfType<string>().ToHashSet(StringComparer.Ordinal),
            beforeList.Select(b => Recap.Clean(b.Country)).OfType<string>().ToHashSet(StringComparer.Ordinal),
            ends);
    }

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateOnly Parse(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseNullable(string? text) => text is null ? null : Parse(text);

    // Classes with setters rather than records: Dapper matches a record's constructor by exact column types.
    private sealed class SpanRow
    {
        public string? First { get; set; }
        public string? Last { get; set; }
    }

    private sealed class MoveRow
    {
        public long Id { get; set; }
        public string? Mode { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public string StartZone { get; set; } = string.Empty;
        public string LocalStartDate { get; set; } = string.Empty;
        public double DistanceM { get; set; }
    }

    private sealed class StayRow
    {
        public long? PlaceId { get; set; }
        public string? Name { get; set; }
        public string? City { get; set; }
        public string? Country { get; set; }
        public double? PlaceLat { get; set; }
        public double? PlaceLon { get; set; }
        public double? Lat { get; set; }
        public double? Lon { get; set; }
        public string StartZone { get; set; } = string.Empty;
        public string LocalStartDate { get; set; } = string.Empty;
        public double Seconds { get; set; }
    }

    private sealed class NightRow
    {
        public string Date { get; set; } = string.Empty;
        public bool Known { get; set; }
        public string? City { get; set; }
        public string? Country { get; set; }
        public double? Lat { get; set; }
        public double? Lon { get; set; }
    }

    private sealed class BeforeRow
    {
        public long PlaceId { get; set; }
        public string? City { get; set; }
        public string? Country { get; set; }
    }

    private sealed class EndsRow
    {
        public string? FromName { get; set; }
        public string? ToName { get; set; }
    }
}
