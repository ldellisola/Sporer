namespace Sporer.Timeline;

/// <summary>What a stretch of a move was travelled on, as <see cref="LegSplitter"/> tells them apart.</summary>
public enum LegKind
{
    /// <summary>On foot.</summary>
    Walk,

    /// <summary>On wheels on a road: a bicycle, a car or a bus. Which of them is decided for the leg as a whole.</summary>
    Wheels,

    /// <summary>On a railway: a train, a metro or a tram.</summary>
    Rail,
}

/// <summary>
/// One leg of a move: the points <paramref name="FirstPoint"/> to <paramref name="LastPoint"/> of the move (both included; the point
/// between two legs is the last of one and the first of the next), travelled as <paramref name="Kind"/>.
/// </summary>
public readonly record struct MoveLeg(LegKind Kind, int FirstPoint, int LastPoint);

/// <summary>
/// Cuts a move where the way of travelling changes (transit spec section 2.3): a walk to the station, the metro, and the walk from it
/// are three legs, not one move with one mode.
/// <para>
/// Every hop between two points is given a cost for each <see cref="LegKind"/> from what is known about it: the motion the phone
/// reported at its end, its speed, and whether it runs along a railway. Changing kind between two hops costs too, so a single odd fix
/// does not cut a leg. The cheapest way of giving every hop a kind is found (the Viterbi algorithm), and each run of hops of one kind
/// is a leg. Legs too short to be real (a "walk" of a minute between two rides on the same kind, a "ride" of a few metres) are then
/// given back to their neighbours.
/// </para>
/// <para>
/// Pure and deterministic: the same points and the same lines give the same legs.
/// </para>
/// </summary>
public static class LegSplitter
{
    /// <summary>Each hop is sampled every this many metres to see how much of it is near a railway, both ends included.</summary>
    private const double SampleMeters = 25;

    /// <summary>A hop's reported accuracy widens what counts as near a line, up to this many metres.</summary>
    private const double AccuracyCapMeters = 75;

    /// <summary>A hop is on a railway when at least this share of its samples is near one.</summary>
    private const double OnRailShare = 0.5;

    /// <summary>
    /// A hop through a tunnel is at least this fast, the wait on the platform and a change of trains included (the first fix after a
    /// ride underground can come many minutes after the last one before it).
    /// </summary>
    public const double TunnelMinKmh = 5;

    /// <summary>The cost of a hop is weighed by how long it took, in units of this many seconds (the usual time between two fixes).</summary>
    private const double HopSeconds = 10;

    /// <summary>The most a single hop weighs: a long silence is one observation, not many.</summary>
    private const double MaxHopWeight = 8;

    private const double MinHopWeight = 0.3;

    /// <summary>Below this speed nothing can be told: someone standing, or a vehicle at a stop.</summary>
    private const double StandingKmh = 1.5;

    /// <summary>
    /// What standing costs a vehicle: next to nothing, so a stop in a ride changes nothing, but enough that the wait before a ride
    /// belongs to the walk to it, and the time after a ride until the first step to the walk from it.
    /// </summary>
    private const double StandingCost = 0.001;

    /// <summary>The fastest anyone runs for long.</summary>
    private const double RunMaxKmh = 12;

    /// <summary>The cost of going between walking and a vehicle.</summary>
    private const double BoardCost = 2;

    /// <summary>The cost of going from one kind of vehicle to another with no walk seen between them.</summary>
    private const double ChangeCost = 8;

    /// <summary>What the phone's motion costs a kind it speaks against.</summary>
    private const double MotionCost = 1.5;

    /// <summary>What following a railway costs the road (per hop): a vehicle that keeps to the rails is taken for a train.</summary>
    private const double BesideRailCost = 0.25;

    /// <summary>
    /// What a hop off the rails costs a train. Low, and weighed by no more than <see cref="MaxOffRailWeight"/>: a fix or two that
    /// strays (at a tunnel mouth, under a roof) must not end the ride, and a car that leaves the railway keeps paying it.
    /// </summary>
    private const double OffRailCost = 0.75;

    private const double MaxOffRailWeight = 3;

    /// <summary>What a tunnel hop costs the road: cars lose their fix in tunnels too, but seldom between two points on a railway.</summary>
    private const double RoadTunnelCost = 1;

    /// <summary>A walk shorter than this between two rides of the same kind is part of the ride (a stop, a jam, a change of carriage).</summary>
    private static readonly TimeSpan MinWalkBetweenRides = TimeSpan.FromSeconds(120);

    /// <summary>A ride on wheels shorter than this is not one (a jump of the fix, a short run).</summary>
    private const double MinRideMeters = 150;

    private const double KmhPerMps = 3.6;
    private const int Kinds = 3;

    /// <summary>
    /// The legs of <paramref name="move"/>, in order, covering all its points. <paramref name="rail"/> holds the railways around the
    /// move, or is null when they are not known: no leg is then a <see cref="LegKind.Rail"/>. A move of fewer than two points, or with
    /// no hop of any length, is one <see cref="LegKind.Walk"/> leg.
    /// </summary>
    public static IReadOnlyList<MoveLeg> Split(MoveSegment move, DetectionOptions o, TransitLineIndex? rail)
    {
        ArgumentNullException.ThrowIfNull(move);
        ArgumentNullException.ThrowIfNull(o);

        var points = move.Points;
        if (points.Count < 2)
            return [new MoveLeg(LegKind.Walk, 0, Math.Max(0, points.Count - 1))];

        var hops = Hops(move, o, rail);
        var kinds = Cheapest(hops, rail is not null, o.WalkMaxKmh);
        var runs = Runs(kinds, hops);
        Tidy(runs, o);

        var legs = new List<MoveLeg>(runs.Count);
        foreach (var run in runs)
            legs.Add(new MoveLeg(run.Kind, run.FirstHop, run.LastHop + 1)); // hop h joins point h to point h + 1
        return legs;
    }

    /// <summary>
    /// Whether <paramref name="meters"/> covered at <paramref name="kmh"/> between two points that are both within
    /// <see cref="DetectionOptions.TunnelEndMeters"/> of a railway can be a ride through a tunnel: long enough, and at a train's speed.
    /// </summary>
    public static bool IsTunnelLength(double meters, double kmh, DetectionOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return meters >= o.TunnelMinMeters && kmh >= TunnelMinKmh && kmh <= o.TrainMaxKmh;
    }

    // ---- what is known about each hop ------------------------------------------------------------------------------

    private readonly record struct Hop(double Meters, double Seconds, double Kmh, LegKind? Motion, bool OnRail, bool Tunnel)
    {
        public double Weight => Math.Clamp(Seconds / HopSeconds, MinHopWeight, MaxHopWeight);
    }

    private static Hop[] Hops(MoveSegment move, DetectionOptions o, TransitLineIndex? rail)
    {
        var points = move.Points;
        var hops = new Hop[points.Count - 1];
        for (var h = 0; h < hops.Length; h++)
        {
            var from = points[h];
            var to = points[h + 1];
            var meters = Geo.DistanceMeters(from.Position, to.Position);
            if (!double.IsFinite(meters))
                meters = 0;

            // The move starts when the stay before it ended, which can be after its first point (the stay's last).
            var start = h == 0 && move.StartUtc > from.TimeUtc ? move.StartUtc : from.TimeUtc;
            var seconds = Math.Max(0, (to.TimeUtc - start).TotalSeconds);
            var kmh = seconds > 0 ? meters / seconds * KmhPerMps : meters > 0 ? double.PositiveInfinity : 0;

            var tunnel = false;
            var onRail = false;
            if (rail is not null && meters > 0)
            {
                tunnel = IsTunnelLength(meters, kmh, o)
                    && rail.IsWithin(from.Position, o.TunnelEndMeters) && rail.IsWithin(to.Position, o.TunnelEndMeters);
                onRail = tunnel || NearShare(from, to, meters, rail, o) >= OnRailShare;
            }
            hops[h] = new Hop(meters, seconds, kmh, MotionOf(to), onRail, tunnel);
        }
        return hops;
    }

    /// <summary>The share of the hop's samples (every <see cref="SampleMeters"/>, both ends included) that are near a railway.</summary>
    private static double NearShare(TrackPoint from, TrackPoint to, double meters, TransitLineIndex rail, DetectionOptions o)
    {
        var near = Math.Max(o.TransitNearMeters, Math.Min(Math.Max(Accuracy(from), Accuracy(to)), AccuracyCapMeters));
        var steps = (int)Math.Ceiling(meters / SampleMeters);
        var count = 0;
        for (var j = 0; j <= steps; j++)
        {
            var sample = j == 0 ? from.Position : j == steps ? to.Position : Geo.Interpolate(from.Position, to.Position, (double)j / steps);
            if (rail.IsWithin(sample, near))
                count++;
        }
        return (double)count / (steps + 1);
    }

    private static double Accuracy(TrackPoint p) => p.AccuracyMeters is { } m && double.IsFinite(m) && m > 0 ? m : 0;

    /// <summary>
    /// What the phone's motion at a point says: on foot, or in or on a vehicle. Null when it says nothing (no motion, only
    /// "stationary"), or both.
    /// </summary>
    private static LegKind? MotionOf(TrackPoint p)
    {
        var foot = false;
        var vehicle = false;
        foreach (var value in p.Motion ?? [])
        {
            switch (value?.ToLowerInvariant())
            {
                case "walking" or "running": foot = true; break;
                case "driving" or "automotive" or "cycling": vehicle = true; break;
            }
        }
        return foot == vehicle ? null : foot ? LegKind.Walk : LegKind.Wheels;
    }

    // ---- the cheapest kinds ----------------------------------------------------------------------------------------

    /// <summary>What it costs to call <paramref name="hop"/> a <paramref name="kind"/>.</summary>
    private static double Cost(Hop hop, LegKind kind, double walkMaxKmh)
    {
        var cost = 0.0;

        // The motion is about the instant of the fix, not the whole hop: it weighs the same however long the hop took.
        if (hop.Motion is { } motion && (motion == LegKind.Walk) != (kind == LegKind.Walk))
            cost += MotionCost;

        var kmh = hop.Kmh;
        var speed = kind switch
        {
            LegKind.Walk when kmh < StandingKmh => 0,
            _ when kmh < StandingKmh => StandingCost,
            LegKind.Walk => kmh <= walkMaxKmh ? 0 : kmh <= RunMaxKmh ? 1 : 4,
            LegKind.Rail when hop.Tunnel => 0, // its speed is an average over the ride and the waiting
            _ => kmh <= walkMaxKmh ? 0.5 : kmh <= RunMaxKmh ? 0.2 : 0,
        };

        cost += speed * hop.Weight;
        cost += kind switch
        {
            LegKind.Rail => hop.OnRail ? 0 : OffRailCost * Math.Min(hop.Weight, MaxOffRailWeight),
            LegKind.Wheels => (hop.Tunnel ? RoadTunnelCost : hop.OnRail && kmh > RunMaxKmh ? BesideRailCost : 0) * hop.Weight,
            _ => 0,
        };
        return cost;
    }

    private static double Switch(LegKind from, LegKind to)
        => from == to ? 0 : from == LegKind.Walk || to == LegKind.Walk ? BoardCost : ChangeCost;

    /// <summary>
    /// The kind of every hop that costs least in all. Where two ways cost the same, the one that changes kind earlier wins (staying
    /// is looked at first at every hop), which keeps the answer the same from run to run.
    /// </summary>
    private static LegKind[] Cheapest(Hop[] hops, bool withRail, double walkMaxKmh)
    {
        var count = withRail ? Kinds : Kinds - 1;
        var best = new double[hops.Length, count];
        var cameFrom = new int[hops.Length, count];
        for (var k = 0; k < count; k++)
            best[0, k] = Cost(hops[0], (LegKind)k, walkMaxKmh);

        for (var h = 1; h < hops.Length; h++)
        {
            for (var k = 0; k < count; k++)
            {
                // Staying is looked at first and only a strictly cheaper way replaces it.
                var from = k;
                var least = best[h - 1, k];
                for (var j = 0; j < count; j++)
                {
                    var through = best[h - 1, j] + Switch((LegKind)j, (LegKind)k);
                    if (through < least)
                        (least, from) = (through, j);
                }
                best[h, k] = least + Cost(hops[h], (LegKind)k, walkMaxKmh);
                cameFrom[h, k] = from;
            }
        }

        var last = 0;
        for (var k = 1; k < count; k++)
        {
            if (best[hops.Length - 1, k] < best[hops.Length - 1, last])
                last = k;
        }

        var kinds = new LegKind[hops.Length];
        for (var h = hops.Length - 1; h >= 0; h--)
        {
            kinds[h] = (LegKind)last;
            last = cameFrom[h, last];
        }
        return kinds;
    }

    // ---- runs and tidying ------------------------------------------------------------------------------------------

    private sealed class Run(LegKind kind, int firstHop, int lastHop, double meters, double seconds)
    {
        public LegKind Kind { get; set; } = kind;
        public int FirstHop { get; } = firstHop;
        public int LastHop { get; set; } = lastHop;
        public double Meters { get; set; } = meters;
        public double Seconds { get; set; } = seconds;
    }

    private static List<Run> Runs(LegKind[] kinds, Hop[] hops)
    {
        var runs = new List<Run>();
        for (var h = 0; h < kinds.Length; h++)
        {
            if (runs.Count > 0 && runs[^1].Kind == kinds[h])
            {
                runs[^1].LastHop = h;
                runs[^1].Meters += hops[h].Meters;
                runs[^1].Seconds += hops[h].Seconds;
            }
            else
            {
                runs.Add(new Run(kinds[h], h, h, hops[h].Meters, hops[h].Seconds));
            }
        }
        return runs;
    }

    /// <summary>
    /// Gives back the legs that are too short to be real, until none is left: a railway leg shorter than
    /// <see cref="DetectionOptions.TrainMinDistanceKm"/> is on wheels, a walk shorter than <see cref="MinWalkBetweenRides"/> between two
    /// rides of the same kind is part of the ride, a walk at either end of the move that stays within
    /// <see cref="DetectionOptions.StayRadiusMeters"/> is part of the ride next to it (the steps out of the place the move leaves, or
    /// into the one it reaches: the first fix after a stay often comes a minute late), a ride on wheels shorter than
    /// <see cref="MinRideMeters"/> is a walk, and a leg that takes no time (two fixes of the same instant) belongs to the one before it.
    /// </summary>
    private static void Tidy(List<Run> runs, DetectionOptions o)
    {
        for (var changed = true; changed;)
        {
            changed = false;
            for (var r = 0; r < runs.Count && !changed; r++)
            {
                var run = runs[r];
                LegKind? becomes = run.Kind switch
                {
                    _ when run.Seconds <= 0 && runs.Count > 1 => runs[r > 0 ? r - 1 : r + 1].Kind, // takes no time: no leg of its own
                    LegKind.Rail when run.Meters < o.TrainMinDistanceKm * 1000 => LegKind.Wheels,
                    LegKind.Walk when r > 0 && r + 1 < runs.Count && runs[r - 1].Kind == runs[r + 1].Kind
                        && run.Seconds < MinWalkBetweenRides.TotalSeconds => runs[r - 1].Kind,
                    LegKind.Walk when (r == 0 || r + 1 == runs.Count) && runs.Count > 1
                        && run.Meters < o.StayRadiusMeters => runs[r == 0 ? 1 : r - 1].Kind,
                    LegKind.Wheels when run.Meters < MinRideMeters && runs.Count > 1 => LegKind.Walk,
                    _ => null,
                };
                if (becomes is not { } kind)
                    continue;

                run.Kind = kind;
                Join(runs);
                changed = true;
            }
        }
    }

    /// <summary>Joins neighbours of the same kind.</summary>
    private static void Join(List<Run> runs)
    {
        for (var r = runs.Count - 1; r > 0; r--)
        {
            if (runs[r - 1].Kind != runs[r].Kind)
                continue;
            runs[r - 1].LastHop = runs[r].LastHop;
            runs[r - 1].Meters += runs[r].Meters;
            runs[r - 1].Seconds += runs[r].Seconds;
            runs.RemoveAt(r);
        }
    }
}
