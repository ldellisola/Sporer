using System.Net;
using System.Text.Json;
using Sporer.Timeline;
using static Sporer.Api.Tests.TimelineSeeder;

namespace Sporer.Api.Tests;

[Collection("db")]
public class RecapEndpointTests(DatabaseFixture db)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0)
        => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static readonly GeoPoint HomeAt = new(59.92, 10.75);
    private static readonly GeoPoint HotelAt = new(38.72, -9.14);
    private static readonly GeoPoint MuseumAt = new(38.70, -9.20);

    /// <summary>The places and the trip of <see cref="SeedAsync"/>.</summary>
    private sealed record World(long Home, long Cafe, long Bergen, long Hotel, long Museum, long Porto);

    /// <summary>
    /// December 2025: a stay in Bergen, then home from New Year's Eve. January 2026: a walk to a café and back on the 2nd; on the 5th a
    /// flight to Lisbon (a hotel, a museum between two walks on the 6th), a train to Porto on the 7th and a flight home on the 8th; home
    /// for the rest of the month. The trip is the nights of the 5th to the 7th; the night of the 31st has no position.
    /// </summary>
    private static async Task<World> SeedAsync(string cs)
    {
        var home = await InsertPlaceAsync(cs, osmName: "Home", city: "Oslo", country: "Norway", lat: HomeAt.Latitude, lon: HomeAt.Longitude);
        var cafe = await InsertPlaceAsync(cs, osmName: "Café", city: "Oslo", country: "Norway", lat: 59.921, lon: 10.76);
        var bergen = await InsertPlaceAsync(cs, osmName: "Bryggen", city: "Bergen", country: "Norway", lat: 60.39, lon: 5.32);
        var hotel = await InsertPlaceAsync(cs, osmName: "Hotel", city: "Lisbon", country: "Portugal", lat: HotelAt.Latitude, lon: HotelAt.Longitude);
        var museum = await InsertPlaceAsync(cs, osmName: "Museum", city: "Lisbon", country: "Portugal", lat: MuseumAt.Latitude, lon: MuseumAt.Longitude);
        var porto = await InsertPlaceAsync(cs, osmName: "Ribeira", city: "Porto", country: "Portugal", lat: 41.14, lon: -8.61);

        async Task Stay(long place, DateTime start, DateTime end, DateOnly localStart, DateOnly localEnd, string zone = "Europe/Oslo")
            => await InsertSegmentAsync(cs, "stay", start, end, localStart, localEnd, startTz: zone, placeId: place);
        async Task Move(string mode, double meters, DateTime start, DateTime end, DateOnly local, string zone = "Europe/Oslo", string? endZone = null)
            => await InsertSegmentAsync(cs, "move", start, end, local, local, startTz: zone, endTz: endZone, mode: mode, distance: meters);

        await Stay(bergen, Utc(2025, 12, 20, 10), Utc(2025, 12, 20, 15), D(2025, 12, 20), D(2025, 12, 20));
        await Stay(home, Utc(2025, 12, 31, 18), Utc(2026, 1, 2, 8), D(2025, 12, 31), D(2026, 1, 2));
        await Move("walk", 2000, Utc(2026, 1, 2, 8), Utc(2026, 1, 2, 8, 20), D(2026, 1, 2));
        await Stay(cafe, Utc(2026, 1, 2, 8, 20), Utc(2026, 1, 2, 9), D(2026, 1, 2), D(2026, 1, 2));
        await Move("walk", 1500, Utc(2026, 1, 2, 9), Utc(2026, 1, 2, 9, 15), D(2026, 1, 2));
        await Stay(home, Utc(2026, 1, 2, 9, 15), Utc(2026, 1, 5, 6), D(2026, 1, 2), D(2026, 1, 5));
        await Move("flight", 2_700_000, Utc(2026, 1, 5, 8), Utc(2026, 1, 5, 12), D(2026, 1, 5), endZone: "Europe/Lisbon");
        await Stay(hotel, Utc(2026, 1, 5, 12), Utc(2026, 1, 6, 10), D(2026, 1, 5), D(2026, 1, 6), "Europe/Lisbon");
        await Move("walk", 3000, Utc(2026, 1, 6, 10), Utc(2026, 1, 6, 10, 30), D(2026, 1, 6), "Europe/Lisbon");
        await Stay(museum, Utc(2026, 1, 6, 10, 30), Utc(2026, 1, 6, 14), D(2026, 1, 6), D(2026, 1, 6), "Europe/Lisbon");
        await Move("walk", 3000, Utc(2026, 1, 6, 14), Utc(2026, 1, 6, 14, 30), D(2026, 1, 6), "Europe/Lisbon");
        await Stay(hotel, Utc(2026, 1, 6, 14, 30), Utc(2026, 1, 7, 9), D(2026, 1, 6), D(2026, 1, 7), "Europe/Lisbon");
        await Move("train", 300_000, Utc(2026, 1, 7, 9), Utc(2026, 1, 7, 12), D(2026, 1, 7), "Europe/Lisbon");
        await Stay(porto, Utc(2026, 1, 7, 12), Utc(2026, 1, 8, 8), D(2026, 1, 7), D(2026, 1, 8), "Europe/Lisbon");
        await Move("flight", 2_600_000, Utc(2026, 1, 8, 9), Utc(2026, 1, 8, 13), D(2026, 1, 8), "Europe/Lisbon", "Europe/Oslo");
        await Stay(home, Utc(2026, 1, 8, 13, 30), Utc(2026, 1, 31, 22), D(2026, 1, 8), D(2026, 1, 31));

        for (var day = D(2026, 1, 1); day <= D(2026, 1, 30); day = day.AddDays(1))
        {
            var place = day.Day switch { 5 or 6 => hotel, 7 => porto, _ => home };
            await Sql.ExecAsync(cs,
                """
                insert into night (date, instant_utc, zone, source, place_id, latitude, longitude)
                select @day, (@day + 1)::timestamp at time zone 'UTC' + interval '2 hours', 'Europe/Oslo', 'stay', id, latitude, longitude
                from place where id = @place
                """, new { day, place }, Ct);
        }

        await Sql.ExecAsync(cs,
            """
            insert into night (date, instant_utc, zone, source) values ('2026-01-31', '2026-02-01T02:00:00Z', 'Europe/Oslo', 'none');
            insert into home_period (place_id, from_date, to_date, source) values (@home, '2025-01-01', null, 'detected');
            insert into trip (id, last_night, nights, start_utc, end_utc, start_tz, end_tz, local_start_date, local_end_date)
            values ('2026-01-05', '2026-01-07', 3, '2026-01-05T06:00:00Z', '2026-01-08T13:30:00Z', 'Europe/Oslo', 'Europe/Oslo', '2026-01-05', '2026-01-08');
            """, new { home }, Ct);

        return new World(home, cafe, bergen, hotel, museum, porto);
    }

    private static async Task<JsonDocument> GetAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/recap?{query}", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET /api/recap?{query} returned {(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text);
    }

    [Fact]
    public async Task Recap_of_a_month_adds_up_trips_nights_distance_cities_places_and_records()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using var api = new ApiFactory(cs);
        var client = api.CreateClient();
        var w = await SeedAsync(cs);

        using var body = await GetAsync(client, "from=2026-01-01&to=2026-01-31");
        var r = body.RootElement;

        Assert.Equal("2026-01-01", r.GetProperty("from").GetString());
        Assert.Equal("2026-01-31", r.GetProperty("to").GetString());
        Assert.Equal("done", r.GetProperty("state").GetString());
        Assert.Equal("2025-12-20", r.GetProperty("firstDate").GetString());
        Assert.Equal("2026-01-31", r.GetProperty("lastDate").GetString());

        // Days: the five dates a stay or move starts on (the stay at home from New Year's Eve starts before the month).
        Assert.Equal(31, r.GetProperty("days").GetProperty("total").GetInt32());
        Assert.Equal(5, r.GetProperty("days").GetProperty("withData").GetInt32());

        var nights = r.GetProperty("nights");
        Assert.Equal(31, nights.GetProperty("total").GetInt32());
        Assert.Equal(3, nights.GetProperty("away").GetInt32());
        Assert.Equal(27, nights.GetProperty("home").GetInt32());
        Assert.Equal(1, nights.GetProperty("unknown").GetInt32());

        var trips = r.GetProperty("trips");
        Assert.Equal(1, trips.GetProperty("count").GetInt32());
        var longest = trips.GetProperty("longest");
        Assert.Equal("2026-01-05", longest.GetProperty("id").GetString());
        Assert.Equal("Lisbon & Porto", longest.GetProperty("name").GetString());
        Assert.Equal(3, longest.GetProperty("nights").GetInt32());
        Assert.Equal(3, longest.GetProperty("nightsInRange").GetInt32());
        Assert.Equal(2, longest.GetProperty("cities").GetInt32());

        var distance = r.GetProperty("distance");
        Assert.Equal(5_609_500, distance.GetProperty("totalMeters").GetDouble());
        Assert.Equal(7, distance.GetProperty("moves").GetInt32());
        var modes = distance.GetProperty("byMode").EnumerateArray().ToList();
        Assert.Equal(new[] { "flight", "train", "walk" }, modes.Select(m => m.GetProperty("mode").GetString()));
        Assert.Equal(new[] { 5_300_000d, 300_000, 9_500 }, modes.Select(m => m.GetProperty("meters").GetDouble()));
        Assert.Equal(new[] { 2, 1, 4 }, modes.Select(m => m.GetProperty("moves").GetInt32()));
        Assert.Equal(8 * 3600 + 3 * 3600 + 20 * 60 + 15 * 60 + 30 * 60 + 30 * 60, distance.GetProperty("movingSeconds").GetInt64());

        var flights = r.GetProperty("flights");
        Assert.Equal(2, flights.GetProperty("count").GetInt32());
        Assert.Equal("2026-01-05", flights.GetProperty("longest").GetProperty("date").GetString());
        Assert.Equal(2_700_000, flights.GetProperty("longest").GetProperty("meters").GetDouble());
        Assert.Equal("Oslo", flights.GetProperty("longest").GetProperty("from").GetString());
        Assert.Equal("Lisbon", flights.GetProperty("longest").GetProperty("to").GetString());

        // Oslo was visited before the month (the stay at home of New Year's Eve), Lisbon and Porto are new.
        var cities = r.GetProperty("cities");
        Assert.Equal(3, cities.GetProperty("visited").GetInt32());
        Assert.Equal(3, cities.GetProperty("slept").GetInt32());
        Assert.Equal(2, cities.GetProperty("new").GetInt32());
        Assert.Equal(new[] { ("Lisbon", 2), ("Porto", 1) },
            cities.GetProperty("top").EnumerateArray().Select(c => (c.GetProperty("name").GetString()!, c.GetProperty("nights").GetInt32())));

        var countries = r.GetProperty("countries");
        Assert.Equal(2, countries.GetProperty("count").GetInt32());
        Assert.Equal(1, countries.GetProperty("new").GetInt32());
        Assert.Equal(new[] { ("Norway", 3, false), ("Portugal", 3, true) },
            countries.GetProperty("list").EnumerateArray().Select(c =>
                (c.GetProperty("name").GetString()!, c.GetProperty("days").GetInt32(), c.GetProperty("new").GetBoolean())));

        // Places: home is never in the lists. The hotel had two stays: 22 h and 18.5 h.
        var places = r.GetProperty("places");
        Assert.Equal(5, places.GetProperty("count").GetInt32());
        Assert.Equal(4, places.GetProperty("new").GetInt32());
        Assert.Equal(new[] { w.Hotel, w.Porto, w.Museum, w.Cafe },
            places.GetProperty("top").EnumerateArray().Select(p => p.GetProperty("id").GetInt64()));
        Assert.Equal((long)(40.5 * 3600), places.GetProperty("top")[0].GetProperty("seconds").GetInt64());
        Assert.Equal(w.Hotel, places.GetProperty("mostVisited").GetProperty("id").GetInt64());
        Assert.Equal(2, places.GetProperty("mostVisited").GetProperty("visits").GetInt32());
        // Home from the start of the month in Oslo (31 Dec 23:00 UTC) to 2 Jan 08:00, 2 Jan 09:15 to 5 Jan 06:00, 8 Jan 13:30 to 31 Jan 22:00.
        var homeSeconds = (33 + 68.75 + 24 * 23 + 8.5) * 3600;
        Assert.Equal((long)homeSeconds, places.GetProperty("homeSeconds").GetInt64());

        var records = r.GetProperty("records");
        Assert.Equal("2026-01-05", records.GetProperty("biggestDay").GetProperty("date").GetString());
        Assert.Equal("2026-01-06", records.GetProperty("mostWalked").GetProperty("date").GetString());
        Assert.Equal(6000, records.GetProperty("mostWalked").GetProperty("meters").GetDouble());
        var furthest = records.GetProperty("furthest");
        Assert.Equal(w.Museum, furthest.GetProperty("placeId").GetInt64()); // the museum lies further west than the hotel
        Assert.Equal(Geo.DistanceMeters(MuseumAt, HomeAt), furthest.GetProperty("meters").GetDouble(), 3);
        Assert.Equal(w.Cafe, records.GetProperty("north").GetProperty("placeId").GetInt64());
        Assert.Equal(w.Museum, records.GetProperty("south").GetProperty("placeId").GetInt64());
        Assert.Equal(w.Cafe, records.GetProperty("east").GetProperty("placeId").GetInt64());
        Assert.Equal(w.Museum, records.GetProperty("west").GetProperty("placeId").GetInt64());

        Assert.Equal(new[] { "Europe/Oslo", "Europe/Lisbon" }, r.GetProperty("timeZones").EnumerateArray().Select(z => z.GetString()));

        var weekdays = r.GetProperty("weekdays").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(1, 7), weekdays.Select(d => d.GetProperty("day").GetInt32()));
        Assert.Equal(new[] { 2_700_000d, 6000, 300_000, 2_600_000, 3500, 0, 0 }, weekdays.Select(d => d.GetProperty("meters").GetDouble()));

        var month = Assert.Single(r.GetProperty("months").EnumerateArray());
        Assert.Equal("2026-01", month.GetProperty("month").GetString());
        Assert.Equal(5_609_500, month.GetProperty("meters").GetDouble());
        Assert.Equal(3, month.GetProperty("nightsAway").GetInt32());
    }

    [Fact]
    public async Task Recap_of_all_time_covers_the_whole_timeline_and_nothing_is_new_before_it()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using var api = new ApiFactory(cs);
        var client = api.CreateClient();
        await SeedAsync(cs);

        using var body = await GetAsync(client, "all=true");
        var r = body.RootElement;

        Assert.Equal("2025-12-20", r.GetProperty("from").GetString());
        Assert.Equal("2026-01-31", r.GetProperty("to").GetString());
        Assert.Equal(43, r.GetProperty("days").GetProperty("total").GetInt32());
        Assert.Equal(6, r.GetProperty("places").GetProperty("count").GetInt32());
        Assert.Equal(6, r.GetProperty("places").GetProperty("new").GetInt32());
        Assert.Equal(4, r.GetProperty("cities").GetProperty("visited").GetInt32());
        Assert.Equal(4, r.GetProperty("cities").GetProperty("new").GetInt32());
        Assert.Equal(new[] { "2025-12", "2026-01" }, r.GetProperty("months").EnumerateArray().Select(m => m.GetProperty("month").GetString()));
    }

    [Fact]
    public async Task Recap_counts_a_merged_place_as_the_place_it_was_merged_into()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using var api = new ApiFactory(cs);
        var client = api.CreateClient();
        var w = await SeedAsync(cs);
        await Sql.ExecAsync(cs, "update place set merged_into_id = @hotel where id = @museum", new { hotel = w.Hotel, museum = w.Museum }, Ct);

        using var body = await GetAsync(client, "from=2026-01-01&to=2026-01-31");
        var places = body.RootElement.GetProperty("places");

        Assert.Equal(4, places.GetProperty("count").GetInt32());
        Assert.Equal(3, places.GetProperty("mostVisited").GetProperty("visits").GetInt32());
        Assert.Equal(w.Hotel, places.GetProperty("top")[0].GetProperty("id").GetInt64());
        Assert.Equal((long)(44 * 3600), places.GetProperty("top")[0].GetProperty("seconds").GetInt64());
    }

    [Fact]
    public async Task Recap_of_an_empty_timeline_is_all_zeros()
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using var api = new ApiFactory(cs);
        var client = api.CreateClient();

        using var body = await GetAsync(client, "all=true");
        var r = body.RootElement;

        Assert.Equal(JsonValueKind.Null, r.GetProperty("firstDate").ValueKind);
        Assert.Equal(0, r.GetProperty("days").GetProperty("total").GetInt32());
        Assert.Equal(0, r.GetProperty("trips").GetProperty("count").GetInt32());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("trips").GetProperty("longest").ValueKind);
        Assert.Equal(0, r.GetProperty("distance").GetProperty("totalMeters").GetDouble());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("records").GetProperty("furthest").ValueKind);
        Assert.Empty(r.GetProperty("months").EnumerateArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("from=2026-01-01")]
    [InlineData("from=2026-1-1&to=2026-01-31")]
    [InlineData("from=2026-02-01&to=2026-01-31")]
    [InlineData("from=1969-12-31&to=2026-01-31")]
    [InlineData("all=yes")]
    public async Task Recap_refuses_a_period_that_is_not_one(string query)
    {
        var cs = await db.CreateDatabaseAsync(Ct);
        await using var api = new ApiFactory(cs);
        var client = api.CreateClient();

        var response = await client.GetAsync($"/api/recap?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
