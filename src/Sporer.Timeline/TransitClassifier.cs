namespace Sporer.Timeline;

/// <summary>One leg of a move with the mode it was travelled in. A move with one mode is one leg, and that leg is the move itself.</summary>
public sealed record TransitLeg(MoveSegment Segment, TravelMode Mode);

/// <summary>
/// What the rules made of a move: its <paramref name="Legs"/> in order, each starting where the one before it ends, and the tiles
/// whose lines or stops were needed but are not cached yet (<paramref name="Missing"/>, ordered, each carrying its kind). Only tiles
/// that could change a mode are listed: once they are cached, classifying the move again may give other legs.
/// </summary>
public sealed record TransitResult(IReadOnlyList<TransitLeg> Legs, IReadOnlyList<TransitTile> Missing);

/// <summary>
/// How a move was travelled (transit spec section 2). A move is first cut into legs where the way of travelling changes
/// (<see cref="LegSplitter"/>: on foot, on wheels, on a railway), and each leg then gets its mode:
/// <list type="bullet">
/// <item>A leg on foot is a walk, and a leg on a railway is a train.</item>
/// <item>A leg on wheels is a bus when it starts and ends at a bus stop and at least <see cref="BusStopRouteShare"/> of it is
/// near a bus route. It starts at a stop when its first point is within <see cref="StopNearMeters"/> of one, or when it starts where
/// a stay ends and the centre of that stay is; and the same for its end.</item>
/// <item>Otherwise it is a cycle when it is slow: nine tenths of its moving time below
/// <see cref="DetectionOptions.CycleMaxKmh"/> (below <see cref="CyclingMotionMaxKmh"/> when the phone says cycling more often than
/// driving).</item>
/// <item>Otherwise it is a drive.</item>
/// <item>While the bus stops around its ends are not known, a leg on wheels that is not a cycle is a bus when it is shorter than
/// <see cref="DetectionOptions.BusMaxKm"/> or at least <see cref="DetectionOptions.TransitMinShare"/> of it is near a bus route, and a
/// drive otherwise.</item>
/// <item>A flight is a train when it looks like ground travel (at least one point per 2 km of its path, and nine hops in ten no
/// faster than <see cref="DetectionOptions.TrainMaxKmh"/>) and at least <see cref="DetectionOptions.TransitMinShare"/> of its path
/// is near a railway. A flight is never cut into legs.</item>
/// </list>
/// <para>
/// Lines and stops are read through an <see cref="ITransitLineSource"/>, a tile at a time, and only where the answer could change a
/// mode: railways for a move with at least <see cref="DetectionOptions.TrainMinDistanceKm"/> travelled faster than a walk, or a flight
/// that looks like ground travel; bus stops around the two ends of a leg on wheels; bus routes along a leg whose ends are both at a
/// stop, or that is <see cref="DetectionOptions.BusMaxKm"/> or longer while its stops are not known. A kind is used only when every
/// tile of it that is needed is cached; otherwise the rules go on without it, and the tiles are listed in
/// <see cref="TransitResult.Missing"/>. Bus stops and routes are asked for only once the railways are known (or were not needed). An
/// owner's choice of mode is not seen here: the caller puts it over the result.
/// </para>
/// <para>
/// Pure and deterministic: the same points and the same cached tiles give the same result.
/// </para>
/// </summary>
public static class TransitClassifier
{
    /// <summary>Each hop of the path is sampled every this many metres, both ends included.</summary>
    public const double SampleMeters = 25;

    /// <summary>A hop's reported accuracy widens what counts as near a line or a stop, up to this many metres.</summary>
    public const double AccuracyCapMeters = 75;

    /// <summary>A flight that looks like ground travel has at least one point per this many metres of its path.</summary>
    public const double GroundMetersPerPoint = 2000;

    /// <summary>An end of a leg this close to a bus stop is at it (widened to the point's accuracy, up to <see cref="AccuracyCapMeters"/>).</summary>
    public const double StopNearMeters = 50;

    /// <summary>
    /// The share of a leg that must be near a bus route for it to be a bus, when it starts and ends at a bus stop. Lower than
    /// <see cref="DetectionOptions.TransitMinShare"/>: the stops are the stronger sign, and a route is not always mapped all the way.
    /// </summary>
    public const double BusStopRouteShare = 0.6;

    /// <summary>A leg on wheels is a cycle below this speed when the phone says cycling more often than driving.</summary>
    public const double CyclingMotionMaxKmh = 40;

    /// <summary>The share of a leg's moving time that must be slower than a cycle's top speed for it to be a cycle.</summary>
    private const double SlowShare = 0.9;

    /// <summary>A hop slower than this is standing still, and says nothing about how fast the leg is.</summary>
    private const double StandingKmh = 1.5;

    /// <summary>The percentile of a flight's hop speeds that must be no faster than a train.</summary>
    private const double GroundSpeedPercentile = 0.9;

    private const double KmhPerMps = 3.6;

    /// <summary>
    /// How far around each sample of a move the tiles are needed: the largest distance any rule looks at
    /// (<see cref="DetectionOptions.TunnelEndMeters"/>, 150 m by default).
    /// </summary>
    public static double SearchMeters(DetectionOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return Math.Max(o.TunnelEndMeters, Math.Max(o.TransitNearMeters, AccuracyCapMeters));
    }

    /// <summary>
    /// Every tile of <paramref name="kind"/> that <see cref="Classify"/> could ask for about <paramref name="move"/>: those within
    /// <see cref="SearchMeters"/> of a sample of its path, in order. <see cref="Classify"/> asks for them only when they could change
    /// a mode (see the class); this is for a caller that loads the cached tiles before classifying.
    /// </summary>
    public static IReadOnlyList<TransitTile> TilesNear(MoveSegment move, TransitKind kind, DetectionOptions o)
    {
        ArgumentNullException.ThrowIfNull(move);
        ArgumentNullException.ThrowIfNull(o);

        return [.. new TransitPath(move.Points).Tiles(SearchMeters(o)).Select(t => new TransitTile(kind, t.Lat, t.Lon))];
    }

    /// <summary>
    /// The legs of <paramref name="move"/> and their modes, with the lines and stops of <paramref name="lines"/>. See the class for the
    /// rules. <paramref name="from"/> and <paramref name="to"/> are the centres of the stays the move leaves and reaches, when it does:
    /// a ride that starts where a stay ends starts at a bus stop when the stay was at one (the stay keeps the first fixes of the ride,
    /// up to its radius away, so the ride's own first point can be a hundred metres down the road), and the same at its end.
    /// </summary>
    public static TransitResult Classify(MoveSegment move, DetectionOptions o, ITransitLineSource lines, GeoPoint? from = null, GeoPoint? to = null)
    {
        ArgumentNullException.ThrowIfNull(move);
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(lines);

        return move.IsFlight ? Flight(move, o, lines) : Ground(move, o, lines, from, to);
    }

    // ---- the rules -----------------------------------------------------------------------------------------------

    private static TransitResult Ground(MoveSegment move, DetectionOptions o, ITransitLineSource source, GeoPoint? from, GeoPoint? to)
    {
        var missing = new List<TransitTile>();
        var path = new TransitPath(move.Points);

        // No railway can change anything unless enough of the move is faster than a walk.
        TransitLineIndex? rail = null;
        var railKnown = true; // the railways could not change a mode, or their tiles are all cached
        if (path.MetersFasterThan(o.WalkMaxKmh) >= o.TrainMinDistanceKm * 1000)
        {
            rail = Lines(path, TransitKind.Rail, SearchMeters(o), source, missing);
            railKnown = rail is not null;
        }

        var split = LegSplitter.Split(move, o, rail);
        var legs = new List<TransitLeg>(split.Count);
        for (var k = 0; k < split.Count; k++)
        {
            var segment = split.Count == 1 ? move : Slice(move, split[k], first: k == 0, last: k == split.Count - 1);
            var mode = split[k].Kind switch
            {
                LegKind.Walk => TravelMode.Walk,
                LegKind.Rail => TravelMode.Train,
                _ => OnWheels(segment, o, source, railKnown, missing, k == 0 ? from : null, k == split.Count - 1 ? to : null),
            };
            legs.Add(new TransitLeg(segment, mode));
        }
        return new TransitResult(legs, missing);
    }

    /// <summary>
    /// A leg on wheels: a bus, a cycle or a drive. <paramref name="from"/> is the centre of the stay the leg starts at, when it starts
    /// at one, and <paramref name="to"/> that of the stay it ends at.
    /// </summary>
    private static TravelMode OnWheels(
        MoveSegment leg, DetectionOptions o, ITransitLineSource source, bool railKnown, List<TransitTile> missing, GeoPoint? from, GeoPoint? to)
    {
        var path = new TransitPath(leg.Points);

        // Bus stops and routes are asked for only once the railways are known: until then the leg may yet turn out to be a train.
        var asked = railKnown ? missing : [];
        var stopsKnown = false;
        if (railKnown && leg.Points.Count >= 2)
        {
            var first = leg.Points[0];
            var last = leg.Points[^1];
            var ends = new List<GeoPoint> { first.Position, last.Position };
            if (from is { } left && TransitTile.IsPosition(left)) ends.Add(left);
            if (to is { } reached && TransitTile.IsPosition(reached)) ends.Add(reached);
            var stops = Lines(new TransitPath(ends), TransitKind.BusStop, AccuracyCapMeters, source, asked);
            if (stops is not null)
            {
                var starts = stops.IsWithin(first.Position, StopReach(first)) || (from is { } a && stops.IsWithin(a, StopNearMeters));
                var arrives = stops.IsWithin(last.Position, StopReach(last)) || (to is { } b && stops.IsWithin(b, StopNearMeters));
                if (!starts || !arrives)
                {
                    stopsKnown = true; // not from a stop to a stop: no bus
                }
                else if (Lines(path, TransitKind.Bus, SearchMeters(o), source, asked) is { } routes)
                {
                    if (MatchLines(path, routes, o) >= BusStopRouteShare)
                        return TravelMode.Bus;
                    stopsKnown = true;
                }
            }
        }

        if (IsCycle(leg, path, o))
            return TravelMode.Cycle;
        if (stopsKnown)
            return TravelMode.Drive;

        // The stops are not known (yet): a short ride is taken for a bus, a long one only along a bus route.
        if (path.Meters < o.BusMaxKm * 1000)
            return TravelMode.Bus;
        return Lines(path, TransitKind.Bus, SearchMeters(o), source, asked) is { } known && MatchLines(path, known, o) >= o.TransitMinShare
            ? TravelMode.Bus
            : TravelMode.Drive;
    }

    private static double StopReach(TrackPoint p) => Math.Max(StopNearMeters, Math.Min(TransitPath.Accuracy(p), AccuracyCapMeters));

    /// <summary>
    /// Whether a leg on wheels is slow enough for a cycle: <see cref="SlowShare"/> of the time it moves is below
    /// <see cref="DetectionOptions.CycleMaxKmh"/>, or below <see cref="CyclingMotionMaxKmh"/> when more of its points say cycling
    /// than driving. The phone's driving alone does not make it a drive: it says driving on an electric scooter
    /// and on a steady bicycle too. A scooter is a cycle: it has no mode of its own.
    /// </summary>
    private static bool IsCycle(MoveSegment leg, TransitPath path, DetectionOptions o)
    {
        var cycling = 0;
        var driving = 0;
        foreach (var point in leg.Points)
        {
            foreach (var value in point.Motion ?? [])
            {
                switch (value?.ToLowerInvariant())
                {
                    case "cycling": cycling++; break;
                    case "driving" or "automotive": driving++; break;
                }
            }
        }
        return path.KmhMostlyBelow(SlowShare, StandingKmh) is { } kmh && kmh < (cycling > driving ? CyclingMotionMaxKmh : o.CycleMaxKmh);
    }

    private static TransitResult Flight(MoveSegment move, DetectionOptions o, ITransitLineSource source)
    {
        var path = new TransitPath(move.Points);
        if (!LooksLikeGroundTravel(path, o))
            return One(move, TravelMode.Flight, []);

        var missing = new List<TransitTile>();
        var rail = Lines(path, TransitKind.Rail, SearchMeters(o), source, missing);
        if (rail is null)
            return One(move, TravelMode.Flight, missing);

        return One(move, MatchLines(path, rail, o, tunnels: true) >= o.TransitMinShare ? TravelMode.Train : TravelMode.Flight, missing);
    }

    private static TransitResult One(MoveSegment move, TravelMode mode, IReadOnlyList<TransitTile> missing)
        => new([new TransitLeg(move, mode)], missing);

    /// <summary>
    /// At least one point per <see cref="GroundMetersPerPoint"/> of path, and the 90th percentile of the hop speeds (nearest rank,
    /// over the hops that have a length) no faster than <see cref="DetectionOptions.TrainMaxKmh"/>.
    /// </summary>
    private static bool LooksLikeGroundTravel(TransitPath path, DetectionOptions o)
    {
        if (path.Hops.Count == 0 || path.PointCount * GroundMetersPerPoint < path.Meters)
            return false;

        var speeds = path.Hops.Select(h => h.Kmh).ToList();
        speeds.Sort();
        var rank = (int)Math.Ceiling(GroundSpeedPercentile * speeds.Count) - 1;
        return speeds[Math.Clamp(rank, 0, speeds.Count - 1)] <= o.TrainMaxKmh;
    }

    /// <summary>
    /// The leg as a move of its own: the points of <paramref name="leg"/>, from the time of its first point to the time of its last.
    /// The first leg starts when the move starts and the last ends when it ends (a move can start after its first point: see
    /// <see cref="Segmenter"/>).
    /// </summary>
    private static MoveSegment Slice(MoveSegment move, MoveLeg leg, bool first, bool last)
    {
        var points = new TrackPoint[leg.LastPoint - leg.FirstPoint + 1];
        for (var k = 0; k < points.Length; k++)
            points[k] = move.Points[leg.FirstPoint + k];
        return new MoveSegment(first ? move.StartUtc : points[0].TimeUtc, last ? move.EndUtc : points[^1].TimeUtc, points, IsFlight: false);
    }

    // ---- matching --------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lines of <paramref name="kind"/> within <paramref name="meters"/> of every sample of the path, or null when a tile of
    /// them is not cached; the tiles that are not are then added to <paramref name="missing"/>.
    /// </summary>
    private static TransitLineIndex? Lines(TransitPath path, TransitKind kind, double meters, ITransitLineSource source, List<TransitTile> missing)
    {
        var found = new List<KeyValuePair<TransitTile, TransitLines>>();
        var notCached = new List<TransitTile>();
        foreach (var (lat, lon) in path.Tiles(meters))
        {
            var tile = new TransitTile(kind, lat, lon);
            if (source.TryGetLines(tile, out var lines))
                found.Add(new(tile, lines));
            else
                notCached.Add(tile);
        }

        if (notCached.Count > 0)
        {
            foreach (var tile in notCached)
            {
                if (!missing.Contains(tile))
                    missing.Add(tile);
            }
            return null;
        }
        return new TransitLineIndex(kind, found);
    }

    /// <summary>
    /// The share of the path that is near the lines: each hop counts its length times the share of its samples within
    /// <c>max(TransitNearMeters, min(accuracy, 75 m))</c> of a line, where the accuracy is the worse one the hop's two points report
    /// (none counts as 0). With <paramref name="tunnels"/>, a tunnel hop (long and fast enough, with both ends within
    /// <see cref="DetectionOptions.TunnelEndMeters"/> of a line) counts in full.
    /// </summary>
    private static double MatchLines(TransitPath path, TransitLineIndex lines, DetectionOptions o, bool tunnels = false)
    {
        var matched = 0.0;
        var samples = path.Samples;
        for (var h = 0; h < path.Hops.Count; h++)
        {
            var hop = path.Hops[h];
            if (tunnels && LegSplitter.IsTunnelLength(hop.Meters, hop.Kmh, o)
                && lines.IsWithin(samples[hop.FirstSample], o.TunnelEndMeters)
                && lines.IsWithin(samples[hop.FirstSample + hop.SampleCount - 1], o.TunnelEndMeters))
            {
                matched += hop.Meters;
                continue;
            }

            var near = Math.Max(o.TransitNearMeters, Math.Min(hop.AccuracyMeters, AccuracyCapMeters));
            var count = 0;
            for (var s = hop.FirstSample; s < hop.FirstSample + hop.SampleCount; s++)
            {
                if (lines.IsWithin(samples[s], near))
                    count++;
            }
            matched += hop.Meters * count / hop.SampleCount;
        }
        return path.Meters > 0 ? matched / path.Meters : 0;
    }

    /// <summary>
    /// One step of the path, between two consecutive points: its length, how long it took, its implied speed (infinite for a step
    /// that takes no time) and worse reported accuracy, and where its samples are in <see cref="TransitPath.Samples"/>.
    /// </summary>
    private readonly record struct Hop(GeoPoint From, GeoPoint To, double Meters, double Seconds, double Kmh, double AccuracyMeters, int FirstSample, int SampleCount);

    /// <summary>
    /// A move's path as the rules see it: the hops between its points in time order, leaving out those of no length, and their
    /// samples every <see cref="SampleMeters"/>, both ends included (a point between two hops is a sample of each). Samples are
    /// worked out when first needed. Made from positions, they are taken one by one and nothing joins them: the samples are the
    /// positions themselves.
    /// </summary>
    private sealed class TransitPath
    {
        private readonly IReadOnlyList<GeoPoint>? _apart;
        private GeoPoint[]? _samples;
        private List<(int Lat, int Lon)>? _tiles;
        private double _tilesMeters = double.NaN;

        public TransitPath(IReadOnlyList<GeoPoint> apart)
        {
            PointCount = apart.Count;
            _apart = apart;
            Hops = [];
        }

        public TransitPath(IReadOnlyList<TrackPoint> points)
        {
            PointCount = points.Count;
            var list = new List<Hop>(Math.Max(0, points.Count - 1));
            var first = 0;
            for (var k = 1; k < points.Count; k++)
            {
                var from = points[k - 1].Position;
                var to = points[k].Position;
                var meters = Geo.DistanceMeters(from, to);
                if (!(meters > 0))
                    continue; // no length (or not a position): left out

                var seconds = (points[k].TimeUtc - points[k - 1].TimeUtc).TotalSeconds;
                var kmh = seconds > 0 ? meters / seconds * KmhPerMps : double.PositiveInfinity;
                var accuracy = Math.Max(Accuracy(points[k - 1]), Accuracy(points[k]));
                var count = (int)Math.Ceiling(meters / SampleMeters) + 1;
                list.Add(new Hop(from, to, meters, Math.Max(0, seconds), kmh, accuracy, first, count));
                first += count;
                Meters += meters;
            }
            Hops = list;
            SampleTotal = first;
        }

        public int PointCount { get; }

        /// <summary>The length of the path: the sum of its hops.</summary>
        public double Meters { get; }

        public IReadOnlyList<Hop> Hops { get; }

        private int SampleTotal { get; }

        public GeoPoint[] Samples => _samples ??= Sample();

        /// <summary>The length of the hops that are faster than <paramref name="kmh"/>.</summary>
        public double MetersFasterThan(double kmh)
        {
            var meters = 0.0;
            foreach (var hop in Hops)
            {
                if (hop.Kmh > kmh)
                    meters += hop.Meters;
            }
            return meters;
        }

        /// <summary>
        /// The speed that <paramref name="share"/> of the moving time is no faster than: the hops at <paramref name="standingKmh"/>
        /// or faster, each weighing the time it took. Null when no hop moves (or none takes any time).
        /// </summary>
        public double? KmhMostlyBelow(double share, double standingKmh)
        {
            var moving = Hops.Where(h => h.Kmh >= standingKmh && h.Seconds > 0).OrderBy(h => h.Kmh).ToList();
            var total = moving.Sum(h => h.Seconds);
            if (!(total > 0))
                return null;

            var seen = 0.0;
            foreach (var hop in moving)
            {
                seen += hop.Seconds;
                if (seen >= share * total)
                    return hop.Kmh;
            }
            return moving[^1].Kmh;
        }

        /// <summary>The tiles (latitude and longitude index) within <paramref name="meters"/> of any sample, in order.</summary>
        public List<(int Lat, int Lon)> Tiles(double meters)
        {
            if (_tiles is null || _tilesMeters != meters)
            {
                _tiles = [.. TransitTile.Near(TransitKind.Rail, Samples, meters).Select(t => (t.LatIndex, t.LonIndex))];
                _tilesMeters = meters;
            }
            return _tiles;
        }

        private GeoPoint[] Sample()
        {
            if (_apart is not null)
                return [.. _apart];

            var samples = new GeoPoint[SampleTotal];
            foreach (var hop in Hops)
            {
                // Straight in latitude and longitude, the short way round: at 25 m steps that is the great circle to millimetres.
                var dLat = hop.To.Latitude - hop.From.Latitude;
                var dLon = Math.IEEERemainder(hop.To.Longitude - hop.From.Longitude, 360);
                var steps = hop.SampleCount - 1;
                for (var j = 0; j <= steps; j++)
                {
                    samples[hop.FirstSample + j] = j == 0 ? hop.From : j == steps ? hop.To : new GeoPoint(
                        hop.From.Latitude + dLat * j / steps,
                        Geo.NormalizeLongitude(hop.From.Longitude + dLon * j / steps));
                }
            }
            return samples;
        }

        public static double Accuracy(TrackPoint p)
            => p.AccuracyMeters is { } m && double.IsFinite(m) && m > 0 ? m : 0;
    }
}
