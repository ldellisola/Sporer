using System.Text.Json.Serialization;

namespace Sporer.Api.Features.Recap;

/// <summary>
/// What a stretch of local days adds up to, as served by <c>GET /api/recap</c>: the numbers of the recap ("Wrapped") view, and nothing to
/// draw. <paramref name="From"/> and <paramref name="To"/> are the dates it covers (<c>yyyy-MM-dd</c>, both included): those asked for, or
/// for all time the first and the last local date of the timeline. <paramref name="FirstDate"/> and <paramref name="LastDate"/> are those
/// of the whole timeline (null when it is empty), for the client to offer the years there are. <paramref name="State"/> is <c>done</c>, or
/// <c>pending</c> while points of the period wait to be processed.
/// </summary>
public sealed record RecapResponse(
    string From,
    string To,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? FirstDate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LastDate,
    RecapDaysDto Days,
    RecapNightsDto Nights,
    RecapTripsDto Trips,
    RecapDistanceDto Distance,
    RecapFlightsDto Flights,
    RecapCitiesDto Cities,
    RecapCountriesDto Countries,
    RecapPlacesDto Places,
    RecapRecordsDto Records,
    IReadOnlyList<string> TimeZones,
    IReadOnlyList<RecapWeekdayDto> Weekdays,
    IReadOnlyList<RecapMonthDto> Months);

/// <summary>
/// <paramref name="Total"/> is the number of days of the period that the timeline has reached (up to the last local date it has), and
/// <paramref name="WithData"/> those of them that some stay or move starts on.
/// </summary>
public sealed record RecapDaysDto(int Total, int WithData);

/// <summary>
/// The stored nights of the period (<paramref name="Total"/>; a date before the first night the timeline has is not one), split into those
/// <paramref name="Away"/> (a night of a trip), at <paramref name="Home"/> (any other night with a known position) and
/// <paramref name="Unknown"/> (no position, outside a trip).
/// </summary>
public sealed record RecapNightsDto(int Total, int Away, int Home, int Unknown);

/// <summary>
/// The trips with a night in the period, earliest first, and the one with the most nights (as a whole, not only those in the period).
/// </summary>
public sealed record RecapTripsDto(
    int Count,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapTripDto? Longest,
    IReadOnlyList<RecapTripDto> List);

/// <summary>
/// A trip: <paramref name="Id"/> is its first night (what <c>/api/trips/{id}</c> takes), <paramref name="Nights"/> all its nights and
/// <paramref name="NightsInRange"/> those in the period, and <paramref name="Cities"/> the number of cities it slept in.
/// </summary>
public sealed record RecapTripDto(
    string Id, string Name, int Nights, int NightsInRange, string LocalStartDate, string LocalEndDate, int Cities);

/// <summary>
/// The moves that start on a date of the period, each counted once and whole: their distance, time and number, and the same per mode,
/// the most distance first. A move whose mode was never told is under <c>null</c>.
/// </summary>
public sealed record RecapDistanceDto(double TotalMeters, long MovingSeconds, int Moves, IReadOnlyList<RecapModeDto> ByMode);

public sealed record RecapModeDto(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Mode, double Meters, long Seconds, int Moves);

/// <summary>The flights of the period, and the longest of them.</summary>
public sealed record RecapFlightsDto(
    int Count, double Meters, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapFlightDto? Longest);

/// <summary>
/// A flight: the local date it took off on, its distance, and the city (else the country) of the stay before it and of the stay after it,
/// null where there is none or it has no name yet.
/// </summary>
public sealed record RecapFlightDto(
    string Date,
    double Meters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? To);

/// <summary>
/// <paramref name="Visited"/> is the number of cities that a stay of the period was in, <paramref name="Slept"/> of those a night was spent
/// in, and <paramref name="New"/> of the visited ones that no stay before the period was in. <paramref name="Top"/> are the cities of the
/// nights away, the most nights first (at most 10): home is never among them.
/// </summary>
public sealed record RecapCitiesDto(int Visited, int Slept, int New, IReadOnlyList<RecapCityDto> Top);

public sealed record RecapCityDto(
    string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Country, int Nights, double Lat, double Lon);

/// <summary>The countries a stay of the period was in, the most days first, and how many of them no stay before the period was in.</summary>
public sealed record RecapCountriesDto(int Count, int New, IReadOnlyList<RecapCountryDto> List);

/// <summary>A country, the number of local dates a stay in it started on, and whether no stay before the period was in it.</summary>
public sealed record RecapCountryDto(string Name, int Days, bool New);

/// <summary>
/// The places of the period's stays (the ones that survive merges), how many of them are <paramref name="New"/> (no stay before the period
/// was at them), the time spent at home, and the places that are not home: the most time first (at most 10), and the one of the most
/// visits.
/// </summary>
public sealed record RecapPlacesDto(
    int Count,
    int New,
    long HomeSeconds,
    long TotalSeconds,
    IReadOnlyList<RecapPlaceDto> Top,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapPlaceDto? MostVisited);

public sealed record RecapPlaceDto(
    long Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? City,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Country,
    double Lat,
    double Lon,
    long Seconds,
    int Visits);

/// <summary>The records of the period; each is null when there is nothing to make it from.</summary>
public sealed record RecapRecordsDto(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapDayDto? BiggestDay,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapDayDto? MostWalked,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapSpotDto? Furthest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapSpotDto? North,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapSpotDto? South,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapSpotDto? East,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] RecapSpotDto? West);

/// <summary>A local date and the distance of its moves (of all of them, or of the walks).</summary>
public sealed record RecapDayDto(string Date, double Meters);

/// <summary>
/// Where a stay was: its position, its place (null for a stay that matched none) and the local date it started on.
/// <paramref name="Meters"/> is the distance from the home in effect that date, for the furthest; 0 for the others.
/// </summary>
public sealed record RecapSpotDto(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? PlaceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? City,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Country,
    double Lat,
    double Lon,
    string Date,
    double Meters);

/// <summary>A day of the week (1 Monday to 7 Sunday) and the distance and time of the moves that start on it.</summary>
public sealed record RecapWeekdayDto(int Day, double Meters, long Seconds);

/// <summary>A month of the period (<c>yyyy-MM</c>), the distance of the moves that start in it and its nights away.</summary>
public sealed record RecapMonthDto(string Month, double Meters, int NightsAway);
