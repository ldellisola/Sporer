using Sporer.Testing;

namespace Sporer.Timeline.Tests;

public class TransitClassifierTests
{
    private static readonly DateTime Day = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Every10s = TimeSpan.FromSeconds(10);
    private static readonly DetectionOptions Defaults = new();

    /// <summary>The point <paramref name="meters"/> east of Home.</summary>
    private static GeoPoint East(double meters) => Geo.Offset(Spots.Home, 0, meters);

    private static GeoPoint North(GeoPoint p, double meters) => Geo.Offset(p, meters, 0);

    private static MoveSegment MoveOf(IReadOnlyList<TrackPoint> points, bool isFlight = false)
        => new(points[0].TimeUtc, points[^1].TimeUtc, points, isFlight);

    /// <summary>A drive (Overland says driving) from Home straight east, logged every 10 s.</summary>
    private static MoveSegment DriveEast(double meters, double kmh = 60, double? accuracy = null)
        => MoveOf(new TrackBuilder(Day, Spots.Home).WithAccuracy(accuracy).WithMotion("driving").Travel(East(meters), kmh, Every10s).Build());

    /// <summary>A railway (or bus route) beside the drive east of Home, <paramref name="north"/> metres to its north.</summary>
    private static GeoPoint[] BesideEast(double meters, double north = 10) => TransitMap.Along(Spots.Home, East(meters), north);

    /// <summary>
    /// A "flight" of <paramref name="hops"/> equal hops of <paramref name="hopMeters"/> along the great circle east of Home, hop k
    /// at <paramref name="kmh"/>(k).
    /// </summary>
    private static MoveSegment FlightEast(int hops, double hopMeters, Func<int, double> kmh)
    {
        var end = East(hops * hopMeters);
        var points = new List<TrackPoint>(hops + 1);
        var time = Day;
        for (var k = 0; k <= hops; k++)
        {
            if (k > 0)
                time += TimeSpan.FromSeconds(hopMeters / (kmh(k - 1) / 3.6));
            var at = Geo.Interpolate(Spots.Home, end, k / (double)hops);
            points.Add(new TrackPoint(time, "phone", at.Latitude, at.Longitude, null, null, null));
        }
        return MoveOf(points, isFlight: true);
    }

    private static TransitTile Rail(int lat, int lon) => new(TransitKind.Rail, lat, lon);

    private static TransitTile Bus(int lat, int lon) => new(TransitKind.Bus, lat, lon);

    private static TransitTile Stops(GeoPoint at) => TransitTile.At(TransitKind.BusStop, at);

    /// <summary>The mode of a move that is one leg.</summary>
    private static TravelMode Mode(TransitResult result) => Assert.Single(result.Legs).Mode;

    private static TravelMode[] Modes(TransitResult result) => [.. result.Legs.Select(l => l.Mode)];

    /// <summary>A ride from Home straight east at <paramref name="kmh"/> with the phone's <paramref name="motion"/>, logged every 10 s.</summary>
    private static MoveSegment RideEast(double meters, double kmh, string? motion = "driving", double? accuracy = null)
    {
        var builder = new TrackBuilder(Day, Spots.Home).WithAccuracy(accuracy);
        if (motion is not null)
            builder.WithMotion(motion);
        return MoveOf(builder.Travel(East(meters), kmh, Every10s).Build());
    }

    /// <summary>A map with a bus stop at each end of a ride east of Home and a bus route beside the first <paramref name="routeMeters"/> of it.</summary>
    private static TransitMap BusLine(double meters, double? routeMeters = null)
        => new TransitMap().Stop(Spots.Home).Stop(East(meters)).Bus(BesideEast(routeMeters ?? meters));

    // ---- legs ------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_walk_is_one_leg_that_is_the_move_itself_and_asks_for_nothing()
    {
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("walking").Travel(East(3_000), 5, Every10s).Build());
        var map = new TransitMap();

        var result = TransitClassifier.Classify(move, Defaults, map);

        Assert.Equal(TravelMode.Walk, Mode(result));
        Assert.Same(move, result.Legs[0].Segment);
        Assert.Empty(result.Missing);
        Assert.Empty(map.Asked);
    }

    [Fact]
    public void A_walk_to_the_metro_the_ride_and_the_walk_from_it_are_three_legs()
    {
        // 400 m on foot, 6 km of metro above ground, 300 m on foot; the move starts a minute after its first point (the end of a stay).
        var (station, arrival) = (East(400), North(East(400), 6_000));
        var points = new TrackBuilder(Day, Spots.Home).WithMotion("walking")
            .Travel(station, 5, Every10s)
            .WithMotion("driving").Travel(arrival, 50, Every10s)
            .WithMotion("walking").Travel(Geo.Offset(arrival, 0, 300), 5, Every10s)
            .Build();
        var move = new MoveSegment(Day.AddSeconds(5), points[^1].TimeUtc, points, false);
        var map = new TransitMap().Rail(TransitMap.Along(station, arrival, eastMeters: 10));

        var result = TransitClassifier.Classify(move, Defaults, map);

        Assert.Equal([TravelMode.Walk, TravelMode.Train, TravelMode.Walk], Modes(result));
        Assert.Empty(result.Missing);
        var legs = result.Legs.Select(l => l.Segment).ToList();
        Assert.Equal(move.StartUtc, legs[0].StartUtc);
        Assert.Equal(move.EndUtc, legs[^1].EndUtc);
        Assert.All(legs, l => Assert.False(l.IsFlight));
        for (var k = 1; k < legs.Count; k++)
        {
            Assert.Equal(legs[k - 1].EndUtc, legs[k].StartUtc); // each starts where the one before it ends
            Assert.Same(legs[k - 1].Points[^1], legs[k].Points[0]); // and they share the point between them
        }
        Assert.Equal(station, legs[1].Points[0].Position);
        Assert.InRange(MoveGeometry.DistanceMeters(legs[1], TravelMode.Train), 5_990, 6_010);
        Assert.Equal(points.Count, legs.Sum(l => l.Points.Count) - 2);
    }

    [Fact]
    public void A_walk_with_a_metro_ride_underground_is_a_walk_a_train_and_a_walk()
    {
        // 200 m to a station, 3 km underground in 4 minutes (no fix), 200 m from the other station: the phone says walking throughout.
        var (first, second) = (North(Spots.Home, 200), Geo.Offset(Spots.Home, 200, 3_000));
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("walking")
            .Travel(first, 5, Every10s)
            .Teleport(second, TimeSpan.FromMinutes(4))
            .Travel(North(second, 200), 5, Every10s)
            .Build());

        var result = TransitClassifier.Classify(move, Defaults, new TransitMap().Rail(TransitMap.Along(first, second)));
        var notCached = TransitClassifier.Classify(move, Defaults, new TransitMap().NotCached(TransitKind.Rail));

        Assert.Equal([TravelMode.Walk, TravelMode.Train, TravelMode.Walk], Modes(result));
        Assert.InRange(MoveGeometry.DistanceMeters(result.Legs[1].Segment, TravelMode.Train), 2_999, 3_001);

        // Until the railways are known the hop is a ride on wheels, a bus for being short, and only railways are asked for.
        Assert.Equal([TravelMode.Walk, TravelMode.Bus, TravelMode.Walk], Modes(notCached));
        Assert.NotEmpty(notCached.Missing);
        Assert.All(notCached.Missing, t => Assert.Equal(TransitKind.Rail, t.Kind));
    }

    // ---- trains ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_ride_along_a_railway_is_a_train_and_needs_no_bus_stops()
    {
        var map = new TransitMap().Rail(BesideEast(5_000));

        var result = TransitClassifier.Classify(DriveEast(5_000), Defaults, map);

        Assert.Equal(TravelMode.Train, Mode(result));
        Assert.Empty(result.Missing);
        Assert.All(map.Asked, t => Assert.Equal(TransitKind.Rail, t.Kind));
    }

    [Theory] // the railway is 40 or 70 m north of the path; a point is near it within max(30 m, min(accuracy, 75 m))
    [InlineData(40, null, TravelMode.Drive)]
    [InlineData(40, 50.0, TravelMode.Train)]
    [InlineData(70, 100.0, TravelMode.Train)]
    [InlineData(80, 100.0, TravelMode.Drive)]
    public void A_poor_accuracy_widens_near_a_railway_up_to_75_m(double railNorth, double? accuracy, TravelMode expected)
    {
        var map = new TransitMap().Rail(BesideEast(5_000, railNorth));

        Assert.Equal(expected, Mode(TransitClassifier.Classify(DriveEast(5_000, accuracy: accuracy), Defaults, map)));
    }

    [Fact]
    public void The_near_distance_and_the_shortest_train_come_from_the_options()
    {
        var map = new TransitMap().Rail(BesideEast(5_000, north: 40));

        Assert.Equal(TravelMode.Drive, Mode(TransitClassifier.Classify(DriveEast(5_000), Defaults, map)));
        Assert.Equal(TravelMode.Train, Mode(TransitClassifier.Classify(DriveEast(5_000), new DetectionOptions { TransitNearMeters = 45 }, map)));
        Assert.Equal(TravelMode.Drive, Mode(TransitClassifier.Classify(DriveEast(5_000), new DetectionOptions { TransitNearMeters = 45, TrainMinDistanceKm = 6 }, map)));
    }

    [Theory] // a move with less than TrainMinDistanceKm faster than a walk cannot hold a train: no railway is asked for
    [InlineData(900, false)]
    [InlineData(1_100, true)]
    public void Railways_are_asked_for_from_1_km_travelled_faster_than_a_walk(double meters, bool asks)
    {
        var map = new TransitMap();

        TransitClassifier.Classify(DriveEast(meters), Defaults, map);

        Assert.Equal(asks, map.Asked.Any(t => t.Kind == TransitKind.Rail));
    }

    // ---- buses, cycles and drives ----------------------------------------------------------------------------------

    [Fact]
    public void A_ride_from_a_bus_stop_to_a_bus_stop_along_a_bus_route_is_a_bus()
    {
        var map = BusLine(4_000);

        var result = TransitClassifier.Classify(DriveEast(4_000, kmh: 35), Defaults, map);

        Assert.Equal(TravelMode.Bus, Mode(result));
        Assert.Empty(result.Missing);
    }

    [Theory] // the same ride with a stop at one end only, or at neither
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_ride_that_does_not_start_and_end_at_a_bus_stop_is_a_drive_however_short(bool stopAtStart, bool stopAtEnd)
    {
        var map = new TransitMap().Bus(BesideEast(4_000));
        if (stopAtStart) map.Stop(Spots.Home);
        if (stopAtEnd) map.Stop(East(4_000));

        var result = TransitClassifier.Classify(DriveEast(4_000, kmh: 35), Defaults, map);

        Assert.Equal(TravelMode.Drive, Mode(result));
        Assert.Empty(result.Missing);
        Assert.DoesNotContain(map.Asked, t => t.Kind == TransitKind.Bus); // no stops, no need for the routes
    }

    [Theory] // BusStopRouteShare: the route runs beside the first 55 % or 65 % of the ride
    [InlineData(2_200, TravelMode.Drive)]
    [InlineData(2_600, TravelMode.Bus)]
    public void A_bus_follows_a_bus_route_for_at_least_60_percent_of_its_ride(double routeMeters, TravelMode expected)
    {
        Assert.Equal(expected, Mode(TransitClassifier.Classify(DriveEast(4_000, kmh: 35), Defaults, BusLine(4_000, routeMeters))));
    }

    [Theory] // the stop is 40, 60 or 80 m past the end of the ride; an end is at a stop within max(50 m, min(accuracy, 75 m))
    [InlineData(40, null, TravelMode.Bus)]
    [InlineData(60, null, TravelMode.Drive)]
    [InlineData(60, 70.0, TravelMode.Bus)]
    [InlineData(80, 100.0, TravelMode.Drive)]
    public void An_end_is_at_a_bus_stop_within_50_m_widened_by_its_accuracy(double stopPast, double? accuracy, TravelMode expected)
    {
        var map = new TransitMap().Stop(Spots.Home).Stop(East(4_000 + stopPast)).Bus(BesideEast(4_000));

        Assert.Equal(expected, Mode(TransitClassifier.Classify(DriveEast(4_000, kmh: 35, accuracy: accuracy), Defaults, map)));
    }

    [Theory] // nine tenths of the moving time below CycleMaxKmh (25): the phone's "driving" does not make a steady 20 km/h a drive
    [InlineData("driving", 20, TravelMode.Cycle)]
    [InlineData("driving", 30, TravelMode.Drive)]
    [InlineData(null, 20, TravelMode.Cycle)]
    [InlineData(null, 30, TravelMode.Drive)]
    [InlineData("cycling", 35, TravelMode.Cycle)] // the phone says cycling: up to CyclingMotionMaxKmh (40)
    [InlineData("cycling", 45, TravelMode.Drive)]
    public void A_slow_ride_is_a_cycle(string? motion, double kmh, TravelMode expected)
    {
        Assert.Equal(expected, Mode(TransitClassifier.Classify(RideEast(3_000, kmh, motion), Defaults, new TransitMap())));
    }

    [Fact]
    public void A_cycle_s_top_speed_comes_from_the_options()
    {
        Assert.Equal(TravelMode.Drive, Mode(TransitClassifier.Classify(RideEast(3_000, 20), new DetectionOptions { CycleMaxKmh = 15 }, new TransitMap())));
    }

    [Fact]
    public void A_ride_that_is_fast_for_more_than_a_tenth_of_its_time_is_no_cycle()
    {
        // 20 km/h for 8 minutes and 50 km/h for 2: a fifth of the time is fast.
        var mostlySlow = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(East(2_667), 20, Every10s).Travel(East(4_334), 50, Every10s).Build());
        // 20 km/h for 9.5 minutes and 50 km/h for 30 s: a twentieth.
        var nearlyAllSlow = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(East(3_167), 20, Every10s).Travel(East(3_584), 50, Every10s).Build());

        Assert.Equal(TravelMode.Drive, Mode(TransitClassifier.Classify(mostlySlow, Defaults, new TransitMap())));
        Assert.Equal(TravelMode.Cycle, Mode(TransitClassifier.Classify(nearlyAllSlow, Defaults, new TransitMap())));
    }

    [Fact]
    public void A_slow_ride_from_stop_to_stop_on_a_bus_route_is_a_bus_not_a_cycle()
    {
        Assert.Equal(TravelMode.Bus, Mode(TransitClassifier.Classify(DriveEast(4_000, kmh: 20), Defaults, BusLine(4_000))));
    }

    [Fact]
    public void A_bus_a_few_steps_and_a_metro_are_a_bus_a_walk_and_a_train()
    {
        var change = East(2_000);
        var end = North(change, 4_000);
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(change, 30, Every10s)
            .WithMotion("walking").Travel(North(change, 25), 4.5, Every10s)
            .WithMotion("driving").Travel(end, 50, Every10s)
            .Build());
        var map = new TransitMap().Stop(Spots.Home).Stop(change).Bus(TransitMap.Along(Spots.Home, change, northMeters: 10))
            .Rail(TransitMap.Along(change, end, eastMeters: 10));

        Assert.Equal([TravelMode.Bus, TravelMode.Walk, TravelMode.Train], Modes(TransitClassifier.Classify(move, Defaults, map)));
    }

    // ---- while the bus stops are not known -------------------------------------------------------------------------

    [Theory] // BusMaxKm: a short ride is taken for a bus, a long one for a drive, until the stops at its ends are known
    [InlineData(19_900, TravelMode.Bus)]
    [InlineData(20_100, TravelMode.Drive)]
    public void A_ride_whose_bus_stops_are_not_cached_is_a_bus_when_short_and_lists_the_stop_tiles_of_its_ends(double meters, TravelMode expected)
    {
        var map = new TransitMap().NotCached(TransitKind.BusStop);

        var result = TransitClassifier.Classify(DriveEast(meters), Defaults, map);

        Assert.Equal(expected, Mode(result));
        Assert.Equal(new[] { Stops(Spots.Home), Stops(East(meters)) }.Distinct(), result.Missing);
        Assert.Equal(expected == TravelMode.Drive, map.Asked.Any(t => t.Kind == TransitKind.Bus)); // a long ride may still follow a bus route
    }

    [Theory] // TransitMinShare of a long ride near a bus route makes it a bus while its stops are not known
    [InlineData(19_000, TravelMode.Drive)]
    [InlineData(21_000, TravelMode.Bus)]
    public void A_long_ride_whose_bus_stops_are_not_cached_is_a_bus_along_a_bus_route(double routeMeters, TravelMode expected)
    {
        var map = new TransitMap().NotCached(TransitKind.BusStop).Bus(BesideEast(routeMeters));

        Assert.Equal(expected, Mode(TransitClassifier.Classify(DriveEast(25_000), Defaults, map)));
    }

    [Fact]
    public void A_slow_ride_is_a_cycle_whether_or_not_the_bus_stops_are_known()
    {
        var result = TransitClassifier.Classify(RideEast(3_000, 20), Defaults, new TransitMap().NotCached(TransitKind.BusStop));

        Assert.Equal(TravelMode.Cycle, Mode(result));
        Assert.NotEmpty(result.Missing); // once they are known it may turn out to be a bus
    }

    [Fact]
    public void The_bus_thresholds_come_from_the_options()
    {
        var unknown = new TransitMap().NotCached(TransitKind.BusStop);

        Assert.Equal(TravelMode.Bus, Mode(TransitClassifier.Classify(DriveEast(5_000), Defaults, unknown)));
        Assert.Equal(TravelMode.Drive, Mode(TransitClassifier.Classify(DriveEast(5_000), new DetectionOptions { BusMaxKm = 4 }, unknown)));
    }

    // ---- tiles that are not cached ---------------------------------------------------------------------------------

    [Fact]
    public void Rail_tiles_not_cached_leave_a_ride_to_the_bus_rules_and_only_they_are_listed()
    {
        var map = BusLine(5_000).NotCached(TransitKind.Rail);

        var result = TransitClassifier.Classify(DriveEast(5_000), Defaults, map);

        Assert.Equal(TravelMode.Bus, Mode(result)); // short, and not known to be a train
        Assert.Equal([Rail(599, 107), Rail(599, 108)], result.Missing);
        Assert.All(map.Asked, t => Assert.Equal(TransitKind.Rail, t.Kind)); // the stops and routes wait for the railways
    }

    [Fact]
    public void One_tile_not_cached_holds_a_kind_back_and_only_that_tile_is_listed()
    {
        var map = new TransitMap().Rail(BesideEast(5_000)).NotCached(Rail(599, 108));

        var result = TransitClassifier.Classify(DriveEast(5_000), Defaults, map);

        Assert.Equal(TravelMode.Bus, Mode(result));
        Assert.Equal([Rail(599, 108)], result.Missing);
    }

    [Fact]
    public void A_cached_tile_with_nothing_in_it_is_not_missing()
    {
        var map = new TransitMap();

        var result = TransitClassifier.Classify(DriveEast(25_000), Defaults, map);

        Assert.Equal(TravelMode.Drive, Mode(result));
        Assert.Empty(result.Missing);
    }

    [Fact]
    public void Bus_routes_are_asked_for_only_between_two_stops_and_each_missing_tile_is_listed_once()
    {
        var map = BusLine(4_000).NotCached(TransitKind.Bus);

        var result = TransitClassifier.Classify(DriveEast(4_000, kmh: 35), Defaults, map);

        Assert.Equal(TravelMode.Bus, Mode(result)); // from stop to stop, short, and the routes not known yet
        Assert.Equal([Bus(599, 107), Bus(599, 108)], result.Missing);
    }

    [Theory] // a drive along a parallel 100 m or 200 m south of the edge between tile rows 599 and 600
    [InlineData(100, true)]
    [InlineData(200, false)]
    public void Tiles_are_needed_within_150_m_of_the_path(double southOfEdge, bool needsNextRow)
    {
        var start = Geo.Offset(new GeoPoint(60.0, 10.75), -southOfEdge, 0);
        var points = new TrackBuilder(Day, start).WithMotion("driving").Travel(Geo.Offset(start, 0, 2_000), 60, Every10s).Build();

        var result = TransitClassifier.Classify(MoveOf(points), Defaults, new TransitMap().NotCached(TransitKind.Rail));

        Assert.Equal(needsNextRow, result.Missing.Contains(Rail(600, 107)));
        Assert.Contains(Rail(599, 107), result.Missing);
    }

    [Fact]
    public void The_tiles_near_a_move_are_every_tile_classifying_it_could_ask_for()
    {
        var move = DriveEast(25_000);
        var map = BusLine(25_000);

        TransitClassifier.Classify(move, Defaults, map);
        var rail = TransitClassifier.TilesNear(move, TransitKind.Rail, Defaults);
        var bus = TransitClassifier.TilesNear(move, TransitKind.Bus, Defaults);

        Assert.Equal([Rail(599, 107), Rail(599, 108), Rail(599, 109), Rail(599, 110), Rail(599, 111), Rail(599, 112)], rail);
        Assert.Equal(rail.Select(t => t with { Kind = TransitKind.Bus }), bus);
        // The railways along it, the bus stops around its two ends, and (from stop to stop) the bus routes along it; each tile once.
        Assert.Equal(rail.Concat([Stops(Spots.Home), Stops(East(25_000))]).Concat(bus), map.Asked);
    }

    // ---- a "flight" that is a fast train -----------------------------------------------------------------------------

    [Fact]
    public void A_fast_train_that_the_segmenter_takes_for_a_flight_is_a_train_drawn_and_measured_along_its_path()
    {
        // 100 km east then 50 km north at 250 km/h, logged every 10 s, between two stays: fast and long enough to be a "flight".
        var corner = East(100_000);
        var end = North(corner, 50_000);
        var track = new TrackBuilder(Day, Spots.Home)
            .Stay(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1))
            .Travel(corner, 250, Every10s)
            .Travel(end, 250, Every10s)
            .Stay(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1))
            .Build();
        var move = Assert.Single(Segmenter.Split(PointCleaner.Clean(track, Defaults), Defaults).OfType<MoveSegment>());
        var map = new TransitMap()
            .Rail(TransitMap.Along(Spots.Home, corner, northMeters: 10))
            .Rail(TransitMap.Along(corner, end, eastMeters: 10));

        var result = TransitClassifier.Classify(move, Defaults, map);

        Assert.True(move.IsFlight);
        var mode = Mode(result);
        Assert.Equal(TravelMode.Train, mode);
        Assert.Same(move, result.Legs[0].Segment); // a flight is never cut into legs
        Assert.Empty(result.Missing);

        // Its line goes through its points and its distance adds up its hops (150 km), where a flight's is the arc (112 km).
        Assert.Equal(move.Points.Select(p => p.Position), MoveGeometry.Line(move, mode));
        Assert.InRange(MoveGeometry.DistanceMeters(move, mode), 149_900, 150_100);
        Assert.InRange(MoveGeometry.DistanceMeters(move, TravelMode.Flight), 111_000, 112_500);
        var (detail, coarse) = MoveGeometry.Lines(move, mode, Defaults);
        Assert.Contains(detail, p => Geo.DistanceMeters(p, corner) < 1); // the turn is kept, which no arc would have
        Assert.Contains(coarse, p => Geo.DistanceMeters(p, corner) < 1);
    }

    [Fact]
    public void A_flight_logged_sparsely_stays_a_flight_and_asks_for_nothing()
    {
        var track = new TrackBuilder(Day, Spots.Home).Travel(Spots.Lisbon, 800, TimeSpan.FromMinutes(10)).Build();
        var move = Assert.IsType<MoveSegment>(Assert.Single(Segmenter.Split(PointCleaner.Clean(track, Defaults), Defaults)));
        var map = new TransitMap();

        var result = TransitClassifier.Classify(move, Defaults, map);

        Assert.Equal(TravelMode.Flight, Mode(result));
        Assert.Empty(result.Missing);
        Assert.Empty(map.Asked);
    }

    [Theory] // hops of 1 km along a railway: the 90th percentile of their speeds must be no faster than 350 km/h
    [InlineData(349, TravelMode.Train)]
    [InlineData(351, TravelMode.Flight)]
    public void A_flight_faster_than_a_train_stays_a_flight_even_along_a_railway(double kmh, TravelMode expected)
    {
        var map = new TransitMap().Rail(BesideEast(120_000));

        var result = TransitClassifier.Classify(FlightEast(120, 1_000, _ => kmh), Defaults, map);

        Assert.Equal(expected, Mode(result));
        if (expected == TravelMode.Flight)
            Assert.Empty(map.Asked);
    }

    [Theory] // 100 hops: 90 at 300 km/h and 10 at 400 put the 90th percentile at 300; one more fast hop puts it at 400
    [InlineData(90, TravelMode.Train)]
    [InlineData(89, TravelMode.Flight)]
    public void The_90th_percentile_of_the_hop_speeds_decides(int slowHops, TravelMode expected)
    {
        var map = new TransitMap().Rail(BesideEast(100_000));

        var result = TransitClassifier.Classify(FlightEast(100, 1_000, k => k < slowHops ? 300 : 400), Defaults, map);

        Assert.Equal(expected, Mode(result));
    }

    [Theory] // 50 hops, 51 points: ground travel up to 102 km of path
    [InlineData(2_020, TravelMode.Train)]
    [InlineData(2_060, TravelMode.Flight)]
    public void A_flight_with_less_than_one_point_per_2_km_is_not_ground_travel(double hopMeters, TravelMode expected)
    {
        var map = new TransitMap().Rail(BesideEast(50 * hopMeters));

        var result = TransitClassifier.Classify(FlightEast(50, hopMeters, _ => 300), Defaults, map);

        Assert.Equal(expected, Mode(result));
        if (expected == TravelMode.Flight)
            Assert.Empty(map.Asked);
    }

    [Fact]
    public void A_flight_like_ground_travel_but_off_any_railway_stays_a_flight()
    {
        var move = FlightEast(120, 1_000, _ => 300);

        var noRailway = TransitClassifier.Classify(move, Defaults, new TransitMap());
        var notCached = TransitClassifier.Classify(move, Defaults, new TransitMap().NotCached(TransitKind.Rail));

        Assert.Equal(TravelMode.Flight, Mode(noRailway));
        Assert.Empty(noRailway.Missing);
        Assert.Equal(TravelMode.Flight, Mode(notCached));
        Assert.NotEmpty(notCached.Missing);
        Assert.All(notCached.Missing, t => Assert.Equal(TransitKind.Rail, t.Kind));
    }

    // ---- the options --------------------------------------------------------------------------------------------------

    [Fact]
    public void The_search_reaches_as_far_as_the_widest_rule()
    {
        Assert.Equal(150, TransitClassifier.SearchMeters(Defaults));
        Assert.Equal(100, TransitClassifier.SearchMeters(new DetectionOptions { TunnelEndMeters = 100 }));
        Assert.Equal(75, TransitClassifier.SearchMeters(new DetectionOptions { TunnelEndMeters = 10 }));
        Assert.Equal(200, TransitClassifier.SearchMeters(new DetectionOptions { TransitNearMeters = 200 }));
    }

    [Fact]
    public void A_flight_s_top_speed_as_a_train_comes_from_the_options()
    {
        Assert.Equal(TravelMode.Flight, Mode(TransitClassifier.Classify(FlightEast(120, 1_000, _ => 300), new DetectionOptions { TrainMaxKmh = 250 }, new TransitMap().Rail(BesideEast(120_000)))));
    }

    // ---- determinism ---------------------------------------------------------------------------------------------------

    [Fact]
    public void The_same_points_and_lines_give_the_same_answer_whatever_order_the_lines_come_in()
    {
        var move = DriveEast(25_000, accuracy: 20);
        GeoPoint[][] lines =
        [
            BesideEast(25_000, north: 25).Take(150).ToArray(),
            BesideEast(25_000, north: -40).Skip(120).ToArray(),
            [North(East(3_000), 500), North(East(9_000), -500)],
        ];
        var forwards = new TransitMap().Stop(Spots.Home).Stop(East(25_000));
        foreach (var line in lines)
            forwards.Rail(line).Bus(line);
        var backwards = new TransitMap().Stop(East(25_000)).Stop(Spots.Home);
        foreach (var line in Enumerable.Reverse(lines))
            backwards.Bus([.. Enumerable.Reverse(line)]).Rail([.. Enumerable.Reverse(line)]);

        var first = TransitClassifier.Classify(move, Defaults, forwards);
        var again = TransitClassifier.Classify(move, Defaults, forwards);
        var reordered = TransitClassifier.Classify(move, Defaults, backwards);

        Assert.True(first.Legs.Count > 1, "the railway beside part of the ride cuts it into legs");
        foreach (var other in new[] { again, reordered })
        {
            Assert.Equal(Modes(first), Modes(other));
            Assert.Equal(first.Legs.Select(l => (l.Segment.StartUtc, l.Segment.EndUtc, l.Segment.Points.Count)), other.Legs.Select(l => (l.Segment.StartUtc, l.Segment.EndUtc, l.Segment.Points.Count)));
            Assert.Equal(first.Missing, other.Missing);
        }
    }

    // ---- speed ---------------------------------------------------------------------------------------------------------

    [Fact] // a coarse guard, not a benchmark
    public void A_100_km_move_against_a_dense_network_is_classified_in_milliseconds()
    {
        // 100 km at 100 km/h logged every 5 s (720 hops, about 4,700 samples), beside a railway with 19 more running parallel to
        // it 100 m to 1 km away: 20 lines of 1,000 straight pieces each, in 19 tiles.
        var every5s = TimeSpan.FromSeconds(5);
        var end = East(100_000);
        var map = new TransitMap().Rail(TransitMap.Along(Spots.Home, end, 10));
        for (var k = 1; k <= 19; k++)
            map.Rail(TransitMap.Along(Spots.Home, end, k == 19 ? 1_000 : (k % 2 == 0 ? 1 : -1) * 100 * ((k + 1) / 2)));
        var build = System.Diagnostics.Stopwatch.StartNew();
        var tiles = map.Tiles(TransitKind.Rail); // the cache would hold these built
        build.Stop();

        var along = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving").Travel(end, 100, every5s).Build());
        var beside = MoveOf(new TrackBuilder(Day, North(Spots.Home, 55)).WithMotion("driving").Travel(North(end, 55), 100, every5s).Build());

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var train = TransitClassifier.Classify(along, Defaults, map);
        var first = watch.Elapsed;
        var drive = TransitClassifier.Classify(beside, Defaults, map);
        var second = watch.Elapsed - first;

        Assert.Equal(19, tiles.Count);
        Assert.Equal(TravelMode.Train, Mode(train));
        Assert.Equal(TravelMode.Drive, Mode(drive)); // 45 m from the nearest line all the way, and no bus route
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Built 19 tiles in {build.Elapsed.TotalMilliseconds:F1} ms; classified a train in {first.TotalMilliseconds:F1} ms (cold) and a drive beside it in {second.TotalMilliseconds:F1} ms.");
        Assert.True(first < TimeSpan.FromMilliseconds(500), $"the train took {first.TotalMilliseconds:F0} ms");
        Assert.True(second < TimeSpan.FromMilliseconds(500), $"the drive took {second.TotalMilliseconds:F0} ms");
    }
}
