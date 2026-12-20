using System.Globalization;
using Sporer.Api.Features.Trips;
using Sporer.Timeline;

namespace Sporer.Api.Features.Recap;

/// <summary>
/// Works out a recap from the rows of its period (<see cref="RecapRows"/>), the stored trips and the homes: everything here is arithmetic
/// over what was read, so that what a number means is written down in one place.
/// </summary>
internal static class Recap
{
    /// <summary>How many places and cities the lists of the recap hold.</summary>
    public const int TopCount = 10;

    /// <summary>
    /// The recap of <paramref name="from"/> to <paramref name="to"/>, both included, but for its state (which the endpoint asks the queue
    /// for). <paramref name="homes"/> are in order of precedence (see <see cref="TripStore.HomeOn"/>), and a place is home when it is the
    /// place of any of them, or within <paramref name="homeRadiusMeters"/> of one: the places GPS drift made of a home.
    /// </summary>
    public static RecapResponse Build(
        DateOnly from, DateOnly to, string state, RecapRows rows, IReadOnlyList<StoredTrip> trips,
        IReadOnlyList<TripStore.HomeAt> homes, double homeRadiusMeters)
    {
        var stays = rows.Stays.Where(s => s.Seconds > 0).ToList();

        // Trips: those with a night in the period. A trip's nights run from its first to its last, the unknown ones too.
        var inRange = trips
            .Select(t => (Stored: t, Overlap: Overlap(t.Trip.FirstNight, t.Trip.LastNight, from, to)))
            .Where(t => t.Overlap > 0)
            .OrderBy(t => t.Stored.Trip.FirstNight)
            .ToList();
        var tripDtos = inRange.Select(t => ToTrip(t.Stored, t.Overlap)).ToList();
        var longest = inRange.Count == 0
            ? null
            : tripDtos[inRange.Select((t, k) => (t.Stored.Trip.Nights, k)).OrderByDescending(x => x.Nights).ThenBy(x => x.k).First().k];

        var away = new HashSet<DateOnly>();
        foreach (var (stored, _) in inRange)
            for (var night = Max(stored.Trip.FirstNight, from); night <= Min(stored.Trip.LastNight, to); night = night.AddDays(1))
                away.Add(night);

        // Nights: a trip's night is away whatever is stored of it; any other stored night is home when its position is known.
        var homeNights = rows.Nights.Count(n => n.Known && !away.Contains(n.Date));
        var unknownNights = rows.Nights.Count(n => !n.Known && !away.Contains(n.Date));
        var nights = new RecapNightsDto(away.Count + homeNights + unknownNights, away.Count, homeNights, unknownNights);

        // Cities and countries.
        var visitedCities = stays.Select(s => CityKey(s.City, s.Country)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var sleptCities = rows.Nights.Where(n => n.Known).Select(n => CityKey(n.City, n.Country)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var awayNights = rows.Nights
            .Where(n => n.Known && away.Contains(n.Date) && n.Lat is not null && n.Lon is not null)
            .Select(n => new TripNight(n.Date, n.City, n.Country, new GeoPoint(n.Lat!.Value, n.Lon!.Value)))
            .ToList();
        var topCities = TripNaming.Cities(awayNights)
            .Take(TopCount)
            .Select(c => new RecapCityDto(c.Name, c.Country, c.Nights, c.Latitude, c.Longitude))
            .ToList();
        var cities = new RecapCitiesDto(
            visitedCities.Count, sleptCities.Count, visitedCities.Count(c => !rows.CitiesBefore.Contains(c)), topCities);

        var countryList = stays
            .Select(s => (Country: Clean(s.Country), LocalStartDate: Max(s.LocalStartDate, from)))
            .Where(s => s.Country is not null)
            .GroupBy(s => s.Country!, StringComparer.Ordinal)
            .Select(g => new RecapCountryDto(g.Key, g.Select(s => s.LocalStartDate).Distinct().Count(), !rows.CountriesBefore.Contains(g.Key)))
            .OrderByDescending(c => c.Days).ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
        var countries = new RecapCountriesDto(countryList.Count, countryList.Count(c => c.New), countryList);

        // Places.
        bool IsHome(long id, double lat, double lon) => homes.Any(h =>
            h.PlaceId == id || Geo.DistanceMeters(new GeoPoint(lat, lon), h.Position) <= homeRadiusMeters);
        var placeList = stays
            .Where(s => s.PlaceId is not null)
            .GroupBy(s => s.PlaceId!.Value)
            .Select(g =>
            {
                var first = g.First();
                return new RecapPlaceDto(
                    g.Key, first.Name, first.City, first.Country, first.PlaceLat ?? first.Lat ?? 0, first.PlaceLon ?? first.Lon ?? 0,
                    g.Sum(s => s.Seconds), g.Count());
            })
            .ToList();
        var homeIds = placeList.Where(p => IsHome(p.Id, p.Lat, p.Lon)).Select(p => p.Id).ToHashSet();
        var notHome = placeList.Where(p => !homeIds.Contains(p.Id)).ToList();
        var places = new RecapPlacesDto(
            placeList.Count,
            placeList.Count(p => !rows.PlacesBefore.Contains(p.Id)),
            placeList.Where(p => homeIds.Contains(p.Id)).Sum(p => p.Seconds),
            stays.Sum(s => s.Seconds),
            [.. notHome.OrderByDescending(p => p.Seconds).ThenBy(p => p.Id).Take(TopCount)],
            notHome.OrderByDescending(p => p.Visits).ThenByDescending(p => p.Seconds).ThenBy(p => p.Id).FirstOrDefault());

        // Distance.
        var moves = rows.Moves;
        var byMode = moves
            .GroupBy(m => m.Mode)
            .Select(g => new RecapModeDto(g.Key, g.Sum(m => m.DistanceM), Seconds(g), g.Count()))
            .OrderByDescending(m => m.Meters).ThenBy(m => m.Mode, StringComparer.Ordinal)
            .ToList();
        var distance = new RecapDistanceDto(moves.Sum(m => m.DistanceM), Seconds(moves), moves.Count, byMode);

        var flightList = moves.Where(m => m.Mode == "flight").ToList();
        var longestFlight = flightList.OrderByDescending(m => m.DistanceM).ThenBy(m => m.StartUtc).FirstOrDefault();
        var flights = new RecapFlightsDto(
            flightList.Count,
            flightList.Sum(m => m.DistanceM),
            longestFlight is null
                ? null
                : new RecapFlightDto(Text(longestFlight.LocalStartDate), longestFlight.DistanceM, rows.LongestFlightEnds?.From, rows.LongestFlightEnds?.To));

        // Records.
        var spots = stays
            .Select(s => (Stay: s, Lat: s.Lat ?? s.PlaceLat, Lon: s.Lon ?? s.PlaceLon))
            .Where(s => s.Lat is >= -90 and <= 90 && s.Lon is >= -180 and <= 180)
            .Select(s => (s.Stay, Position: new GeoPoint(s.Lat!.Value, s.Lon!.Value)))
            .ToList();
        RecapSpotDto Spot(RecapStay stay, GeoPoint at, double meters) => new(
            stay.PlaceId, stay.Name, stay.City, stay.Country, at.Latitude, at.Longitude, Text(stay.LocalStartDate), meters);
        RecapSpotDto? Extreme(Func<GeoPoint, double> key) =>
            spots.Count == 0 ? null : spots.OrderByDescending(s => key(s.Position)).Select(s => Spot(s.Stay, s.Position, 0)).First();

        RecapSpotDto? furthest = null;
        foreach (var (stay, position) in spots)
        {
            if (TripStore.HomeOn(stay.LocalStartDate, homes) is not { } home)
                continue;
            var meters = Geo.DistanceMeters(position, home.Position);
            if (meters > homeRadiusMeters && (furthest is null || meters > furthest.Meters))
                furthest = Spot(stay, position, meters);
        }

        var records = new RecapRecordsDto(
            BiggestDay(moves),
            BiggestDay([.. moves.Where(m => m.Mode == "walk")]),
            furthest,
            Extreme(p => p.Latitude),
            Extreme(p => -p.Latitude),
            Extreme(p => p.Longitude),
            Extreme(p => -p.Longitude));

        var zones = stays.Select(s => (s.LocalStartDate, Zone: s.StartZone))
            .Concat(moves.Select(m => (m.LocalStartDate, Zone: m.StartZone)))
            .OrderBy(z => z.LocalStartDate)
            .Select(z => z.Zone)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var weekdays = Enumerable.Range(1, 7)
            .Select(day =>
            {
                var of = moves.Where(m => Weekday(m.LocalStartDate) == day).ToList();
                return new RecapWeekdayDto(day, of.Sum(m => m.DistanceM), Seconds(of));
            })
            .ToList();

        // The timeline so far: a period that runs past the last date it has is counted up to that date.
        var end = rows.LastDate is { } last ? Min(to, last) : from.AddDays(-1);
        var months = new List<RecapMonthDto>();
        for (var month = new DateOnly(from.Year, from.Month, 1); end >= from && month <= end; month = month.AddMonths(1))
        {
            var key = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            months.Add(new RecapMonthDto(
                key,
                moves.Where(m => m.LocalStartDate.Year == month.Year && m.LocalStartDate.Month == month.Month).Sum(m => m.DistanceM),
                away.Count(n => n.Year == month.Year && n.Month == month.Month)));
        }

        var days = new RecapDaysDto(
            Math.Max(0, end.DayNumber - from.DayNumber + 1),
            stays.Select(s => s.LocalStartDate).Concat(moves.Select(m => m.LocalStartDate))
                .Where(d => d >= from && d <= to).Distinct().Count());

        return new RecapResponse(
            Text(from), Text(to), state,
            rows.FirstDate is { } f ? Text(f) : null,
            rows.LastDate is { } l ? Text(l) : null,
            days, nights,
            new RecapTripsDto(tripDtos.Count, longest, tripDtos),
            distance, flights, cities, countries, places, records, zones, weekdays, months);
    }

    /// <summary>A name as it is compared: trimmed, and null when empty.</summary>
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>What tells one city from another: its name and its country (two Springfields are two cities). Null for no city.</summary>
    public static string? CityKey(string? city, string? country)
        => Clean(city) is { } name ? $"{name}|{Clean(country)}" : null;

    private static RecapTripDto ToTrip(StoredTrip stored, int nightsInRange) => new(
        Text(stored.Trip.FirstNight),
        TripMapping.DisplayName(stored.Name, stored.Nights),
        stored.Trip.Nights,
        nightsInRange,
        Text(stored.Trip.LocalStartDate),
        Text(stored.Trip.LocalEndDate),
        TripNaming.Cities(stored.Nights).Count);

    private static RecapDayDto? BiggestDay(IReadOnlyList<RecapMove> moves) => moves
        .GroupBy(m => m.LocalStartDate)
        .Select(g => new RecapDayDto(Text(g.Key), g.Sum(m => m.DistanceM)))
        .Where(d => d.Meters > 0)
        .OrderByDescending(d => d.Meters).ThenBy(d => d.Date, StringComparer.Ordinal)
        .FirstOrDefault();

    private static long Seconds(IEnumerable<RecapMove> moves)
        => (long)Math.Round(moves.Sum(m => (m.EndUtc - m.StartUtc).TotalSeconds));

    /// <summary>The number of nights from <paramref name="first"/> to <paramref name="last"/> that are in the period, both ends counted.</summary>
    private static int Overlap(DateOnly first, DateOnly last, DateOnly from, DateOnly to)
        => Math.Max(0, Min(last, to).DayNumber - Max(first, from).DayNumber + 1);

    private static int Weekday(DateOnly date) => date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    private static DateOnly Min(DateOnly a, DateOnly b) => a <= b ? a : b;

    private static DateOnly Max(DateOnly a, DateOnly b) => a >= b ? a : b;

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
