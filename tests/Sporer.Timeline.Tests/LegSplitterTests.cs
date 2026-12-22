using Sporer.Testing;

namespace Sporer.Timeline.Tests;

public class LegSplitterTests
{
    private static readonly DateTime Day = new(2026, 12, 9, 7, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Every10s = TimeSpan.FromSeconds(10);
    private static readonly DetectionOptions Defaults = new();

    private static GeoPoint East(double meters) => Geo.Offset(Spots.Home, 0, meters);

    private static GeoPoint North(GeoPoint p, double meters) => Geo.Offset(p, meters, 0);

    private static MoveSegment MoveOf(IReadOnlyList<TrackPoint> points) => new(points[0].TimeUtc, points[^1].TimeUtc, points, false);

    private static TransitLineIndex RailOf(params GeoPoint[][] lines)
    {
        var map = new TransitMap();
        foreach (var line in lines)
            map.Rail(line);
        return new TransitLineIndex(TransitKind.Rail, map.Tiles(TransitKind.Rail));
    }

    private static TransitLineIndex NoRail => new(TransitKind.Rail, []);

    private static LegKind[] Kinds(IReadOnlyList<MoveLeg> legs) => [.. legs.Select(l => l.Kind)];

    /// <summary>The index of the point of <paramref name="move"/> at <paramref name="at"/>.</summary>
    private static int PointAt(MoveSegment move, GeoPoint at)
        => Enumerable.Range(0, move.Points.Count).First(k => Geo.DistanceMeters(move.Points[k].Position, at) < 0.5);

    // ---- one way of travelling -------------------------------------------------------------------------------------

    [Theory]
    [InlineData("walking", 5, LegKind.Walk)]
    [InlineData("driving", 50, LegKind.Wheels)]
    [InlineData("cycling", 18, LegKind.Wheels)]
    [InlineData(null, 5, LegKind.Walk)]
    [InlineData(null, 50, LegKind.Wheels)]
    public void A_move_travelled_one_way_is_one_leg_over_all_its_points(string? motion, double kmh, LegKind expected)
    {
        var builder = new TrackBuilder(Day, Spots.Home);
        if (motion is not null)
            builder.WithMotion(motion);
        var move = MoveOf(builder.Travel(East(2_000), kmh, Every10s).Build());

        var leg = Assert.Single(LegSplitter.Split(move, Defaults, NoRail));

        Assert.Equal(new MoveLeg(expected, 0, move.Points.Count - 1), leg);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_move_of_fewer_than_two_points_is_one_walk(int count)
    {
        var points = new TrackBuilder(Day, Spots.Home).Build().Take(count).ToList();

        var leg = Assert.Single(LegSplitter.Split(new MoveSegment(Day, Day.AddMinutes(1), points, false), Defaults, NoRail));

        Assert.Equal(new MoveLeg(LegKind.Walk, 0, Math.Max(0, count - 1)), leg);
    }

    // ---- where the way of travelling changes -----------------------------------------------------------------------

    [Theory] // with the phone's motion, and with nothing but the speed (a history from before the phone sent it)
    [InlineData(true)]
    [InlineData(false)]
    public void A_walk_a_ride_and_a_walk_are_three_legs_that_meet_at_the_points_between_them(bool withMotion)
    {
        var (stop, far) = (East(400), East(5_400));
        var builder = new TrackBuilder(Day, Spots.Home);
        if (withMotion) builder.WithMotion("walking");
        builder.Travel(stop, 5, Every10s);
        if (withMotion) builder.WithMotion("driving");
        builder.Travel(far, 50, Every10s);
        if (withMotion) builder.WithMotion("walking");
        var move = MoveOf(builder.Travel(North(far, 300), 5, Every10s).Build());

        var legs = LegSplitter.Split(move, Defaults, NoRail);

        Assert.Equal([LegKind.Walk, LegKind.Wheels, LegKind.Walk], Kinds(legs));
        Assert.Equal(0, legs[0].FirstPoint);
        Assert.Equal(PointAt(move, stop), legs[0].LastPoint);
        Assert.Equal(legs[0].LastPoint, legs[1].FirstPoint);
        Assert.Equal(PointAt(move, far), legs[1].LastPoint);
        Assert.Equal(legs[1].LastPoint, legs[2].FirstPoint);
        Assert.Equal(move.Points.Count - 1, legs[2].LastPoint);
    }

    [Fact]
    public void A_vehicle_that_stands_at_a_stop_is_still_one_leg()
    {
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(East(2_000), 40, Every10s)
            .Stay(TimeSpan.FromSeconds(40), Every10s)
            .Travel(East(4_000), 40, Every10s)
            .Build());

        Assert.Equal([LegKind.Wheels], Kinds(LegSplitter.Split(move, Defaults, NoRail)));
    }

    [Fact]
    public void The_wait_before_a_ride_belongs_to_the_walk_to_it()
    {
        var stop = East(300);
        var move = MoveOf(new TrackBuilder(Day, Spots.Home)
            .Travel(stop, 5, Every10s)
            .Stay(TimeSpan.FromMinutes(3), Every10s)
            .Travel(East(5_000), 50, Every10s)
            .Build());

        var legs = LegSplitter.Split(move, Defaults, NoRail);

        Assert.Equal([LegKind.Walk, LegKind.Wheels], Kinds(legs));
        Assert.Equal(Day.AddSeconds(300 / (5 / 3.6)).AddMinutes(3), move.Points[legs[0].LastPoint].TimeUtc, TimeSpan.FromSeconds(1));
    }

    [Theory] // a minute of walking speed in the middle of a ride is the ride (a stop, a jam); three minutes are a walk between two rides
    [InlineData(60, new[] { LegKind.Wheels })]
    [InlineData(180, new[] { LegKind.Wheels, LegKind.Walk, LegKind.Wheels })]
    public void A_walk_between_two_rides_of_the_same_kind_takes_two_minutes(int seconds, LegKind[] expected)
    {
        var walked = seconds * 4 / 3.6;
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(East(3_000), 40, Every10s)
            .WithMotion("walking").Travel(East(3_000 + walked), 4, Every10s)
            .WithMotion("driving").Travel(East(6_000), 40, Every10s)
            .Build());

        Assert.Equal(expected, Kinds(LegSplitter.Split(move, Defaults, NoRail)));
    }

    [Theory] // StayRadiusMeters: the steps out of the place a move leaves (or into the one it reaches) are part of the ride
    [InlineData(60, new[] { LegKind.Wheels })]
    [InlineData(140, new[] { LegKind.Walk, LegKind.Wheels, LegKind.Walk })]
    public void A_walk_at_an_end_of_a_move_shorter_than_the_stay_radius_is_part_of_the_ride(double meters, LegKind[] expected)
    {
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("walking")
            .Travel(East(meters), 4, Every10s)
            .WithMotion("driving").Travel(East(3_000), 40, Every10s)
            .WithMotion("walking").Travel(East(3_000 + meters), 4, Every10s)
            .Build());

        Assert.Equal(expected, Kinds(LegSplitter.Split(move, Defaults, NoRail)));
        Assert.Equal([LegKind.Walk, LegKind.Wheels, LegKind.Walk], Kinds(LegSplitter.Split(move, new DetectionOptions { StayRadiusMeters = 50 }, NoRail)));
    }

    [Fact]
    public void A_fast_hop_or_two_in_a_walk_is_not_a_ride()
    {
        // A fix that jumps 120 m ahead and the walk that goes on from there: 120 m "on wheels" is no ride.
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("walking")
            .Travel(East(500), 5, Every10s)
            .Teleport(East(620), Every10s)
            .Travel(East(1_200), 5, Every10s)
            .Build());

        Assert.Equal([LegKind.Walk], Kinds(LegSplitter.Split(move, Defaults, NoRail)));
    }

    // ---- railways --------------------------------------------------------------------------------------------------

    [Fact]
    public void A_ride_along_a_railway_is_on_rails_and_one_beside_it_is_on_wheels()
    {
        var rail = RailOf(TransitMap.Along(Spots.Home, East(5_000), northMeters: 10));
        var along = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving").Travel(East(5_000), 60, Every10s).Build());
        var beside = MoveOf(new TrackBuilder(Day, North(Spots.Home, 80)).WithMotion("driving").Travel(North(East(5_000), 80), 60, Every10s).Build());

        Assert.Equal([LegKind.Rail], Kinds(LegSplitter.Split(along, Defaults, rail)));
        Assert.Equal([LegKind.Wheels], Kinds(LegSplitter.Split(beside, Defaults, rail)));
    }

    [Fact]
    public void Without_the_railways_no_leg_is_on_rails()
    {
        var along = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving").Travel(East(5_000), 60, Every10s).Build());

        Assert.Equal([LegKind.Wheels], Kinds(LegSplitter.Split(along, Defaults, rail: null)));
    }

    [Theory] // a railway leg covers at least TrainMinDistanceKm
    [InlineData(900, LegKind.Wheels)]
    [InlineData(1_100, LegKind.Rail)]
    public void A_ride_on_rails_shorter_than_a_train_ride_is_on_wheels(double meters, LegKind expected)
    {
        var rail = RailOf(TransitMap.Along(Spots.Home, East(meters), northMeters: 10));
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving").Travel(East(meters), 40, Every10s).Build());

        Assert.Equal([expected], Kinds(LegSplitter.Split(move, Defaults, rail)));
        Assert.Equal([meters < 2_000 ? LegKind.Wheels : LegKind.Rail],
            Kinds(LegSplitter.Split(move, new DetectionOptions { TrainMinDistanceKm = 2 }, rail)));
    }

    [Fact]
    public void A_fix_that_strays_from_the_railway_does_not_end_the_train()
    {
        var end = North(Spots.Home, 6_000);
        var rail = RailOf(TransitMap.Along(Spots.Home, end, eastMeters: 10));
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(North(Spots.Home, 3_000), 60, Every10s)
            .Spike(250)
            .Travel(end, 60, Every10s)
            .Build());

        Assert.Equal([LegKind.Rail], Kinds(LegSplitter.Split(move, Defaults, rail)));
    }

    [Fact]
    public void A_bus_and_then_a_metro_with_a_few_steps_between_them_are_three_legs()
    {
        // 2 km of bus going east on a street with no rails, twenty seconds on foot, and 4 km of metro going north.
        var change = East(2_000);
        var end = North(change, 4_000);
        var rail = RailOf(TransitMap.Along(change, end, eastMeters: 10));
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(change, 30, Every10s)
            .WithMotion("walking").Travel(North(change, 25), 4.5, Every10s)
            .WithMotion("driving").Travel(end, 50, Every10s)
            .Build());

        var legs = LegSplitter.Split(move, Defaults, rail);

        Assert.Equal([LegKind.Wheels, LegKind.Walk, LegKind.Rail], Kinds(legs));
        Assert.Equal(PointAt(move, change), legs[0].LastPoint);
    }

    // ---- tunnels ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A walk of 300 m to a station, <paramref name="meters"/> underground in <paramref name="underground"/> with no fix, and a walk of
    /// 300 m from the other station. The railway runs from station to station.
    /// </summary>
    private static (MoveSegment Move, TransitLineIndex Rail) Underground(double meters, TimeSpan underground, double secondStationOffRail = 0)
    {
        var first = North(Spots.Home, 300);
        var second = Geo.Offset(first, secondStationOffRail, meters);
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("walking")
            .Travel(first, 5, Every10s)
            .Teleport(second, underground)
            .Travel(North(second, 300), 5, Every10s)
            .Build());
        return (move, RailOf(TransitMap.Along(first, Geo.Offset(first, 0, meters))));
    }

    [Fact]
    public void A_ride_underground_between_two_walks_is_a_leg_on_rails_from_the_last_fix_before_it_to_the_first_after()
    {
        var (move, rail) = Underground(3_000, TimeSpan.FromMinutes(4));

        var legs = LegSplitter.Split(move, Defaults, rail);

        Assert.Equal([LegKind.Walk, LegKind.Rail, LegKind.Walk], Kinds(legs));
        Assert.Equal(legs[1].FirstPoint + 1, legs[1].LastPoint); // the one hop with no fix
        Assert.Equal(3_000, Geo.DistanceMeters(move.Points[legs[1].FirstPoint].Position, move.Points[legs[1].LastPoint].Position), 1.0);
    }

    [Theory] // a change of trains underground: 1.1 km with no fix, the waiting included, at 6 km/h is still the ride; at 4 it is a walk
    [InlineData(6, new[] { LegKind.Rail })]
    [InlineData(4, new[] { LegKind.Rail, LegKind.Walk, LegKind.Rail })]
    public void A_slow_hop_with_no_fix_between_two_trains_is_a_tunnel_from_5_km_h(double kmh, LegKind[] expected)
    {
        // The railway goes 4 km east, turns, and goes 4 km north; the hop with no fix cuts the corner, 800 m before it to 800 m after.
        var corner = East(4_000);
        var end = North(corner, 4_000);
        var (into, outOf) = (East(3_200), North(corner, 800));
        var rail = RailOf(TransitMap.Along(Spots.Home, corner, northMeters: 10), TransitMap.Along(corner, end, eastMeters: 10));
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("driving")
            .Travel(into, 50, Every10s)
            .Teleport(outOf, TimeSpan.FromHours(Geo.DistanceMeters(into, outOf) / 1000 / kmh))
            .Travel(end, 50, Every10s)
            .Build());

        Assert.Equal(expected, Kinds(LegSplitter.Split(move, Defaults, rail)));
    }

    [Theory] // TunnelMinMeters: a shorter hop with no fix is no tunnel, and its straight line here runs along the railway anyway
    [InlineData(1_200, 100, LegKind.Rail)]
    [InlineData(1_200, 200, LegKind.Wheels)] // the far end is 200 m from the railway: not a tunnel (TunnelEndMeters), and off the rails
    public void Both_ends_of_a_tunnel_hop_are_within_150_m_of_a_railway(double meters, double secondStationOffRail, LegKind middle)
    {
        // 1.2 km in 2 minutes: the straight line of the hop leaves the railway towards a far end north of it.
        var (move, rail) = Underground(meters, TimeSpan.FromMinutes(2), secondStationOffRail);

        Assert.Equal([LegKind.Walk, middle, LegKind.Walk], Kinds(LegSplitter.Split(move, Defaults, rail)));
    }

    [Fact]
    public void The_tunnel_lengths_and_speeds_come_from_the_options()
    {
        Assert.True(LegSplitter.IsTunnelLength(500, 30, Defaults));
        Assert.False(LegSplitter.IsTunnelLength(499, 30, Defaults));
        Assert.False(LegSplitter.IsTunnelLength(5_000, 4.9, Defaults));
        Assert.True(LegSplitter.IsTunnelLength(5_000, 350, Defaults));
        Assert.False(LegSplitter.IsTunnelLength(5_000, 351, Defaults));
        Assert.True(LegSplitter.IsTunnelLength(300, 30, new DetectionOptions { TunnelMinMeters = 300 }));
        Assert.False(LegSplitter.IsTunnelLength(5_000, 300, new DetectionOptions { TrainMaxKmh = 250 }));
    }

    // ---- all of it -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_legs_cover_every_point_in_order_and_the_same_points_give_the_same_legs()
    {
        var change = East(2_000);
        var end = North(change, 4_000);
        var rail = RailOf(TransitMap.Along(change, end, eastMeters: 10));
        var move = MoveOf(new TrackBuilder(Day, Spots.Home).WithMotion("walking")
            .Travel(East(300), 5, Every10s)
            .WithMotion("driving").Travel(change, 30, Every10s)
            .WithMotion("walking").Travel(North(change, 50), 4.5, Every10s)
            .WithMotion().Stay(TimeSpan.FromMinutes(2), Every10s)
            .WithMotion("driving").Travel(end, 50, Every10s)
            .WithMotion("walking").Travel(Geo.Offset(end, 0, 400), 5, Every10s)
            .Build());

        var legs = LegSplitter.Split(move, Defaults, rail);

        Assert.Equal([LegKind.Walk, LegKind.Wheels, LegKind.Walk, LegKind.Rail, LegKind.Walk], Kinds(legs));
        Assert.Equal(0, legs[0].FirstPoint);
        Assert.Equal(move.Points.Count - 1, legs[^1].LastPoint);
        for (var k = 1; k < legs.Count; k++)
        {
            Assert.Equal(legs[k - 1].LastPoint, legs[k].FirstPoint);
            Assert.True(legs[k].LastPoint > legs[k].FirstPoint);
        }
        Assert.Equal(legs, LegSplitter.Split(move, Defaults, rail));
    }

    [Fact]
    public void Two_fixes_of_the_same_instant_make_no_leg_of_their_own()
    {
        // A second device logs the same instant 300 m away: a hop of no time between two walks.
        var points = new TrackBuilder(Day, Spots.Home).WithMotion("walking").Travel(East(300), 5, Every10s).Build();
        var last = points[^1];
        points.Add(last with { Device = "watch", Longitude = East(600).Longitude });
        points.AddRange(new TrackBuilder(last.TimeUtc, East(600)).WithMotion("walking").Travel(East(900), 5, Every10s).Build());

        Assert.Equal([LegKind.Walk], Kinds(LegSplitter.Split(MoveOf(points), Defaults, NoRail)));
    }
}
