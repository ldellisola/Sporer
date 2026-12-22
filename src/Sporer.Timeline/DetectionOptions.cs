namespace Sporer.Timeline;

/// <summary>
/// Thresholds for point cleaning, stay/move segmentation, mode classification, place matching and the home and trip
/// rules (spec section 6), and for the legs of a move and the train and bus rules (transit spec section 7). Bound from configuration section
/// <c>Detection</c>; the defaults are the specs'.
/// </summary>
public sealed record DetectionOptions
{
    /// <summary>Points with a reported horizontal accuracy worse than this are dropped.</summary>
    public double MaxAccuracyMeters { get; init; } = 100;

    /// <summary>An out-and-back jump implying more than this speed is treated as a GPS glitch.</summary>
    public double GlitchSpeedKmh { get; init; } = 300;

    /// <summary>Points within this distance of a stay's first point belong to the stay.</summary>
    public double StayRadiusMeters { get; init; } = 100;

    /// <summary>Minimum time within <see cref="StayRadiusMeters"/> to count as a stay.</summary>
    public TimeSpan StayMinDuration { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>A silent gap whose implied speed is below this still counts as stationary.</summary>
    public double StationaryGapMaxSpeedMps { get; init; } = 1.0;

    /// <summary>Speed assumed when the person left after a silent stay (end of stay = next point minus distance / this).</summary>
    public double WalkingSpeedMps { get; init; } = 1.4;

    /// <summary>A pause in logging at least this long, outside a stay, is a gap segment.</summary>
    public TimeSpan GapMinDuration { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>A hop at least this fast may be part of a flight.</summary>
    public double FlightSpeedKmh { get; init; } = 200;

    /// <summary>A run of fast hops must cover at least this distance to be a flight.</summary>
    public double FlightMinDistanceKm { get; init; } = 100;

    /// <summary>A hop no faster than this can be walked (see <see cref="LegSplitter"/>).</summary>
    public double WalkMaxKmh { get; init; } = 7;

    /// <summary>A leg on wheels that moves slower than this nine tenths of the time is cycling; a faster one is driving.</summary>
    public double CycleMaxKmh { get; init; } = 25;

    /// <summary>A stay within this distance of a known place is matched to it.</summary>
    public double PlaceRadiusMeters { get; init; } = 75;

    /// <summary>Line simplification tolerance for the detailed track.</summary>
    public double DetailToleranceMeters { get; init; } = 5;

    /// <summary>Line simplification tolerance for the coarse track.</summary>
    public double CoarseToleranceMeters { get; init; } = 50;

    /// <summary>
    /// The hour of local time (24-hour clock) a night is located at: the night of a date is placed at this hour on the
    /// next day, in the zone the person was in then (spec 6.6, 03:00).
    /// </summary>
    public int NightHour { get; init; } = 3;

    /// <summary>
    /// When no stay covers a night's instant, the nearest raw point within this long of it locates the night; if there
    /// is none, the night is unknown.
    /// </summary>
    public TimeSpan NightPointWindow { get; init; } = TimeSpan.FromHours(12);

    /// <summary>A new home is judged over this many consecutive calendar nights.</summary>
    public int HomeWindowNights { get; init; } = 90;

    /// <summary>
    /// A place becomes home once it, with the places within <see cref="HomeRadiusMeters"/> of it, is the night location on at
    /// least this many of the last <see cref="HomeWindowNights"/> nights; unknown nights count against it. Keep it above half
    /// the window, so that only one home can qualify at a time.
    /// </summary>
    public int HomeMinNights { get; init; } = 60;

    /// <summary>
    /// Places within this distance of each other count as one home, because GPS drift can split a home into several places
    /// a hundred metres or so apart (a stay matches a place within <see cref="PlaceRadiusMeters"/> or makes its own). Two
    /// homes closer than this are one home, and so can two homes up to about twice this apart, when a place of the new one
    /// lies within this distance of the old one: a move next door is not detected. That is harmless for trips, because it
    /// is far below <see cref="TripMinDistanceKm"/>.
    /// </summary>
    public double HomeRadiusMeters { get; init; } = 250;

    /// <summary>A night is away when its location is at least this far from the home in effect that night.</summary>
    public double TripMinDistanceKm { get; init; } = 50;

    /// <summary>
    /// A point this close to a railway or a bus route is on it. A hop whose points report a worse accuracy widens it to that
    /// accuracy, up to 75 m (transit spec 2.1).
    /// </summary>
    public double TransitNearMeters { get; init; } = 30;

    /// <summary>
    /// The share of a path (0 to 1) that must be on a railway for a "flight" to be a train, and on a bus route for a long leg on wheels
    /// to be a bus while the bus stops at its ends are not known.
    /// </summary>
    public double TransitMinShare { get; init; } = 0.8;

    /// <summary>
    /// A train ride covers at least this much railway: a shorter leg on a railway is not a train. A shorter stretch between
    /// two parts of a train ride (where a fast train slowed down for a moment) is part of that ride (see <see cref="TrainMerger"/>).
    /// </summary>
    public double TrainMinDistanceKm { get; init; } = 1;

    /// <summary>
    /// A "flight" whose hops are mostly (nine in ten) no faster than this, and that follows a railway, is a train. It is also the
    /// fastest a ride through a tunnel can be.
    /// </summary>
    public double TrainMaxKmh { get; init; } = 350;

    /// <summary>A hop at least this long between two points near a railway counts as a ride through a tunnel.</summary>
    public double TunnelMinMeters { get; init; } = 500;

    /// <summary>
    /// How close to a railway both ends of a tunnel hop must be. It is also how far around a move the railway and bus lines are
    /// looked for (the largest distance any rule needs).
    /// </summary>
    public double TunnelEndMeters { get; init; } = 150;

    /// <summary>
    /// While the bus stops at its ends are not known, a leg on wheels shorter than this that is not a cycle is a bus; a longer one is a
    /// bus only on a bus route. Once they are known, a bus is a leg from a stop to a stop along a bus route, whatever its length.
    /// </summary>
    public double BusMaxKm { get; init; } = 20;
}
