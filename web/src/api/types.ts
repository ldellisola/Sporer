// The JSON of the API, as the C# records under src/Sporer.Api/Features/ write it: camelCase, `null` written out (never left
// out) wherever a record says so, times as ISO-8601 UTC strings with a `Z`, dates as plain `yyyy-MM-dd`.

/** `done`, or `pending` while points of the period wait to be processed, so that it may still change. */
export type LoadState = "done" | "pending";

/** How a move was made. Every kind of rail (trains, the metro, trams) is `train`; buses and coaches are `bus`. */
export type Mode = "walk" | "cycle" | "drive" | "bus" | "train" | "flight";

/** A position the way GeoJSON writes it: longitude first. */
export type LonLat = [lon: number, lat: number];

export interface LatLon {
  lat: number;
  lon: number;
}

// --- GET /api/day/{date} (Features/Day/DayResponse.cs) ---

export interface DayResponse {
  date: string;
  /** The IANA zone of the day. Each segment carries the zones it starts and ends in; show times in those. */
  timeZone: string;
  state: LoadState;
  summary: DaySummary;
  segments: DaySegment[];
}

export interface DaySummary {
  /** Distinct places among the stays. */
  places: number;
  distanceMeters: number;
  movingSeconds: number;
}

interface SegmentBase {
  id: number;
  start: string;
  end: string;
  startTimeZone: string;
  endTimeZone: string;
}

/** The place of a stay, or of a place-bearing response: the id is the one that survives a merge. */
export interface PlaceRef {
  id: number;
  name: string | null;
  city: string | null;
  country: string | null;
  lat: number;
  lon: number;
}

/**
 * Time spent in one place; `place` is null for a stay at a position that matched no place. `home` is true when the place is the home in
 * effect on the day served, and false for every other stay (one with no place too); the server always writes it.
 */
export interface StaySegment extends SegmentBase {
  kind: "stay";
  place: PlaceRef | null;
  home: boolean;
}

/**
 * Travel between two stays; `geometry` is the stored (detail) line. A mode the server could not tell is left out of the JSON, as null is.
 * `modeEdited` is true when the owner set the mode (`PUT /api/moves/{id}/mode`); a server from before that is left out of the JSON, which
 * is false.
 */
export interface MoveSegment extends SegmentBase {
  kind: "move";
  mode?: Mode | null;
  modeEdited?: boolean;
  distanceMeters: number;
  geometry: LonLat[];
}

/** Time with no data, from the last position known before it to the first one after it. */
export interface GapSegment extends SegmentBase {
  kind: "gap";
  from: LatLon | null;
  to: LatLon | null;
}

/** Told apart by `kind`; what is particular to a kind is absent from the others. */
export type DaySegment = StaySegment | MoveSegment | GapSegment;

// --- GET /api/range?from=&to= (Features/Range/RangeResponse.cs) ---

export interface RangeResponse {
  /** The dates asked for, both included. */
  from: string;
  to: string;
  state: LoadState;
  summary: RangeSummary;
  moves: RangeMove[];
  places: RangePlace[];
  days: RangeDay[];
}

export interface RangeSummary {
  places: number;
  distanceMeters: number;
  movingSeconds: number;
  moves: number;
}

/** A move to draw; `geometry` is the coarse line. A mode the server could not tell is left out of the JSON, as null is. */
export interface RangeMove {
  id: number;
  mode?: Mode | null;
  start: string;
  end: string;
  geometry: LonLat[];
}

export interface RangePlace extends PlaceRef {
  /** Time spent there within the range. */
  seconds: number;
  /** The number of stays that time was spent in. */
  visits: number;
}

/** A local day on which a segment starts. */
export interface RangeDay {
  date: string;
  distanceMeters: number;
  movingSeconds: number;
  places: number;
}

// --- GET /api/day/{date}/points (Features/Points) and the removal of points ---

/**
 * One raw point of a day: `[t, lon, lat, device, status]`. `t` is the exact time in epoch microseconds, a whole number that a JavaScript number holds exactly:
 * it is never rounded or turned into milliseconds, and is sent back as it came, for it is what the point is told from the others by. `device` is
 * the index into `devices` of the answer. `status` is whether the timeline uses the point: 0 used, 1 poor accuracy, 2 glitch, 3 duplicate (the last three are ignored).
 */
export type RawPoint = [t: number, lon: number, lat: number, device: number, status: PointStatus];

/** What the server made of a point of a day: 0 is used by the timeline; 1 (poor accuracy), 2 (a glitch) and 3 (a repeat of an earlier point) are ignored. */
export type PointStatus = 0 | 1 | 2 | 3;

/** The points of a day in time order, those removed earlier left out. A point may be on the neighbouring day too: a day spans the zones of its segments. */
export interface DayPointsResponse {
  date: string;
  devices: string[];
  points: RawPoint[];
}

/** A point to remove, as the server tells it: by the device and the exact time (epoch microseconds). */
export interface PointRef {
  device: string;
  t: number;
}

/** Why the card says a point is as it is: the timeline uses it (`used`), ignores it (the next three) or the owner removed it (`removed`). */
export type PointDetailStatus = "used" | "poorAccuracy" | "glitch" | "duplicate" | "removed";

/** The nearest point before or after a point (of any device, not removed): when, how far away in time and space, and the speed that makes. */
export interface PointNeighbour {
  /** Epoch microseconds, as everywhere. */
  t: number;
  gapSeconds: number;
  distanceM: number;
  speedKmh: number;
}

/** The stay, move or gap that covers a point. A stay has its place (the name is null while it has none), a move its mode. */
export interface PointSegment {
  kind: "stay" | "move" | "gap";
  startUtc: string;
  endUtc: string;
  place?: { id: number; name: string | null };
  mode?: string;
}

/**
 * One point in full, from `GET /api/points/detail?device=…&t=…`. `localTime` is `yyyy-MM-ddTHH:mm:ss` on the clock of `zone` (an IANA name); `timeUtc` is
 * the same instant. What the device did not send is null (`accuracyM`, `speedMps`, `motion`); `speedMps` is metres a second.
 */
export interface PointDetailResponse {
  device: string;
  t: number;
  timeUtc: string;
  localTime: string;
  zone: string;
  lat: number;
  lon: number;
  accuracyM: number | null;
  speedMps: number | null;
  altitudeM: number;
  motion: string[] | null;
  status: PointDetailStatus;
  /** The accuracy (metres) above which the timeline ignores a point: the server's setting, which a `poorAccuracy` status is judged against. */
  maxAccuracyM: number;
  previous: PointNeighbour | null;
  next: PointNeighbour | null;
  segment: PointSegment | null;
}

/** The point of the day that edit mode shows the card of: what names it (`PointRef`), where it is, for the card to be put there, and its status in the day's list. */
export interface InspectedPoint extends PointRef {
  lon: number;
  lat: number;
  /** What the day's list says of the point that was tapped: 3 for the later of two stored rows of one device and time (the card is of the first). */
  status: PointStatus;
}

/** The answer to `POST /api/points/remove`: the batch to restore it by, or null when nothing was removed (the points were removed already), and how many points it holds. */
export interface RemovePointsResponse {
  batch: string | null;
  count: number;
}

// --- GET /api/heat?from=&to= (Features/Heat/HeatResponse.cs) ---

/** `[lon, lat, seconds]`: the centre of a grid cell and the time spent in it. */
export type HeatCell = [lon: number, lat: number, seconds: number];

export interface HeatResponse {
  /** The seconds of the first cell, to scale the others by; 0 when there are none. */
  maxSeconds: number;
  /** The most time first. */
  cells: HeatCell[];
}

// --- GET /api/places/{id} (Features/Places/PlaceResponse.cs) ---

export interface PlaceResponse {
  id: number;
  name: string | null;
  address: string | null;
  city: string | null;
  country: string | null;
  lat: number;
  lon: number;
  totalSeconds: number;
  visits: number;
  /** When the earliest and the latest stay began. */
  firstVisit: string;
  lastVisit: string;
  /** The latest 50 stays, newest first. */
  recentVisits: PlaceVisit[];
  /** The places merged directly into this one, by name (a place with none last); each can be separated again. Empty when there are none. */
  merged: MergedPlace[];
}

/** A place that was merged into the one served: its own id (the one to separate it by) and its name, the owner's or else OpenStreetMap's, or null. */
export interface MergedPlace {
  id: number;
  name: string | null;
}

// --- GET /api/places/{id}/candidates?q= (Features/Places/PlaceResponse.cs, PlaceCandidateDto) ---

/**
 * A place that a place can be merged with: the answer is a bare array of at most 20, nearest first, and never the place itself or one
 * merged into it. `name` is null for a place with none (shown as "Unnamed place"), `address` until the place is named, `distanceM` is
 * the distance in metres from the place asked about and `visits` the stays at it and at the places merged into it.
 */
export interface PlaceCandidate {
  id: number;
  name: string | null;
  address: string | null;
  distanceM: number;
  visits: number;
}

// --- GET /api/places/search?q= (Features/Places/PlaceResponse.cs, PlaceSearchDto) ---

/**
 * A place in use, as the search with no place to start from finds it: the answer is a bare array of at most 20, the most visited first. `name` is null for a
 * place with none (shown as "Unnamed place"), `address` until the place is named, and `visits` the stays at it and at the places merged into it.
 */
export interface PlaceSearchResult {
  id: number;
  name: string | null;
  address: string | null;
  visits: number;
}

// --- GET /api/places (Features/Places/PlaceResponse.cs, PlacesResponse) ---

/** Every place in use, the most time first: what the map of all of them draws (the Places view, and the map of a place). */
export interface PlacesResponse {
  places: MapPlace[];
}

/**
 * A place of `GET /api/places`: where it is, the time spent at it and its stays, over the places merged into it as well. `name` is null for a place with
 * none (shown as "Unnamed place").
 */
export interface MapPlace {
  id: number;
  name: string | null;
  lat: number;
  lon: number;
  seconds: number;
  visits: number;
}

export interface PlaceVisit {
  start: string;
  end: string;
  /** The local date the stay began on, in `timeZone`. */
  date: string;
  /** The IANA zone the stay began in; show its times on that clock. */
  timeZone: string;
}

// --- GET /api/trips and GET /api/trips/{id} (Features/Trips/TripsResponse.cs, TripResponse.cs) ---

/** The trips of the timeline, newest first; empty when there are none. */
export interface TripsResponse {
  trips: TripListItem[];
}

/**
 * What a trip is described by wherever it is served: the list and the trip's own page both have it. `id` is the date of the first away
 * night (`yyyy-MM-dd`), which is the same after every rebuild for as long as the trip starts the same night; `firstNight` and `lastNight`
 * are the dates of the evenings of its first and last away night, and `nights` counts every night between, those with no known position too.
 */
export interface TripSummary {
  id: string;
  /** Made up when asked for: "Lisbon", "Lisbon & Porto", "Portugal & Spain"; "Trip" when nothing is known of where the nights were. */
  name: string;
  firstNight: string;
  lastNight: string;
  nights: number;
  /** When the person left and came back; `end` is null while the trip is `ongoing`. */
  start: string;
  end: string | null;
  startTimeZone: string;
  endTimeZone: string;
  /** The dates of `start` and `end` on the clocks of their zones; for an ongoing trip the end date is the day after its last night. */
  localStartDate: string;
  localEndDate: string;
  ongoing: boolean;
  cities: TripCity[];
  /** Whether the owner has edited the trip: given it a name, or changed its dates (which is why its `id` may not be the night that detection found it on). */
  edited: boolean;
  /**
   * The name the owner gave the trip, or null when they gave none (the field is there, and null): `name` is the owner's when this is not null and the
   * made-up one when it is. A form that sends a name back sends this, so that a made-up name is never made the owner's.
   */
  ownName: string | null;
  /**
   * Whether the owner's edit of the trip has a start date, and an end date, each of its own: `edited` is true for a name alone too, and does not say this.
   * A date that is not an edit is detection's and moves on (the end of a trip that is still going on does, every night), so a form sends back only the dates
   * that are the owner's; and a trip that has either can be put back to the dates that detection found it with.
   */
  startEdited: boolean;
  endEdited: boolean;
}

/** A trip of the list: its summary and the line to draw for it, home, the places it slept at, home (an ongoing trip has not come back, so it stops at the last place). */
export interface TripListItem extends TripSummary {
  thumbnail: LonLat[];
}

/** A city a trip stayed in: its name (the country, for nights whose place has no city), its known nights, and the mean of their positions. */
export interface TripCity {
  name: string;
  country: string | null;
  nights: number;
  lat: number;
  lon: number;
}

/** One trip with all its page is drawn from: its summary (not the list's thumbnail), what it adds up to, its moves and its days. */
export interface TripResponse extends TripSummary {
  stats: TripStats;
  moves: TripMove[];
  days: TripDay[];
}

/** What the trip adds up to: flights, distinct cities and places, and the distance of the moves that are not flights. */
export interface TripStats {
  flights: number;
  cities: number;
  places: number;
  groundDistanceMeters: number;
}

/** A move of the trip to draw; `geometry` is its coarse line. A mode that could not be told is written out as null. */
export interface TripMove {
  id: number;
  mode: Mode | null;
  distanceMeters: number;
  geometry: LonLat[];
}

/** A local day of the trip: where it was spent ("Oslo → Lisbon"), up to three named places with the most time, and the day's moves. */
export interface TripDay {
  date: string;
  description: string;
  highlights: string[];
  groundDistanceMeters: number;
  flights: number;
}

// --- PUT and DELETE /api/moves/{id}/mode (the owner's mode of a move) ---

/**
 * The answer to the owner setting the mode of a move: the move (by the id it was asked for by, which a rebuild changes), its mode now, and that the
 * owner set it. Taking the mode back (`DELETE`) is answered with no body: the mode detected is the move's again once its stretch is rebuilt.
 */
export interface MoveModeResponse {
  id: number;
  mode: Mode;
  modeEdited: true;
}

// --- PUT /api/trips/{id}, GET /api/trips/deleted (Features/Trips/EditTripEndpoint.cs, DeletedTripsEndpoints.cs) ---

/** The answer to the edit of a trip: its id now, which is the date of its first night and moves with its start date. */
export interface EditTripResponse {
  id: string;
}

/** A trip that the owner deleted, as the list of them has it: the `key` that restores it, what it was called and when it was (`yyyy-MM-dd`, "Lisbon · 12 – 16 Sep 2026", ISO-8601 UTC). */
export interface DeletedTrip {
  key: string;
  label: string;
  deletedAt: string;
}

// --- GET /api/homes, POST /api/homes, GET /api/settings, PUT /api/settings (Features/Homes, Features/Settings) ---

/** Where a home period came from: found from the nights, or set by the owner. */
export type HomeSource = "detected" | "user";

/** A home period: the place that survives merges, and the night dates (`yyyy-MM-dd`) it was home from and to, both included; `to` is null for a period that goes on. */
export interface HomePeriod {
  /** What `DELETE /api/homes/{id}` takes: only the periods that are `user` can be deleted. */
  id: number;
  placeId: number;
  placeName: string | null;
  from: string;
  to: string | null;
  source: HomeSource;
}

/** The home periods that are stored, the detected and the owner's, in date order. */
export interface HomesResponse {
  periods: HomePeriod[];
}

/** The body of `POST /api/homes`: all three are there, and a null `to` is a home that goes on. */
export interface AddHomeRequest {
  placeId: number;
  from: string;
  to: string | null;
}

/**
 * The settings: `tripMinDistanceKm` is the distance in kilometres from home that a night must be to be away, which makes a trip, as it is in effect
 * (the owner's, else the default), and `tripMinDistanceKmDefault` the one that is configured, which a reset goes back to.
 */
export interface SettingsResponse {
  tripMinDistanceKm: number;
  tripMinDistanceKmDefault: number;
}

// --- GET /api/points/removed (Features/Points/GetRemovedPointsEndpoint.cs) ---

/** A removal of points that was not restored: the `batch` that restores it, when it was made, how many points it holds, and the local dates they are on (oldest first). */
export interface RemovedBatch {
  batch: string;
  removedAt: string;
  count: number;
  /** The times of the first and the last of the points. */
  from: string;
  to: string;
  /** The dates `yyyy-MM-dd` of the days the points can be seen on; on a day of travel a point can be on two adjacent ones. */
  localDates: string[];
}

// --- GET /api/status (Features/Status/StatusResponse.cs) ---

export interface StatusResponse {
  algorithmVersion: string | null;
  backfill: BackfillStatus;
  /** Dirty ranges that wait to be processed, the failed ones included. */
  pendingRanges: number;
  failedRanges: FailedRange[];
  lastRunAt: string | null;
  lastError: string | null;
  places: PlaceStatus;
  warnings: string[];
}

export interface BackfillStatus {
  from: string | null;
  to: string | null;
  cursor: string | null;
  /** 0 to 100, rounded down; 100 only for a backfill that is done, and when there is nothing to backfill. */
  percent: number;
  paused: boolean;
}

export interface FailedRange {
  from: string;
  to: string;
  attempts: number;
  lastError: string | null;
}

/** The answer to `POST /api/status/retry` (Features/Status/RetryFailedEndpoint.cs): how many failed ranges were made due, 0 when none had failed. */
export interface RetryFailedResponse {
  retried: number;
}

export interface PlaceStatus {
  total: number;
  unnamed: number;
  failed: number;
}

// --- GET /api/config (Features/Config/GetConfigEndpoint.cs) ---

export interface ConfigResponse {
  /** URL of the MapLibre style document for the light colour scheme. */
  mapStyleLight: string;
  mapStyleDark: string;
}

// ---- the recap (`GET /api/recap`) -------------------------------------------------------------------------------------------

/** A trip as the recap lists it: `nights` are all of its nights, `nightsInRange` those in the period, `cities` the number it slept in. */
export interface RecapTrip {
  id: string;
  name: string;
  nights: number;
  nightsInRange: number;
  localStartDate: string;
  localEndDate: string;
  cities: number;
}

/** The distance, time and number of the moves of one mode; `mode` is null for moves whose mode was never told. */
export interface RecapMode {
  mode: Mode | null;
  meters: number;
  seconds: number;
  moves: number;
}

/** A flight: the local date it took off on, its distance, and the city (else the country) it left from and arrived at, null when not known. */
export interface RecapFlight {
  date: string;
  meters: number;
  from: string | null;
  to: string | null;
}

/** A city of the nights away, with its nights and where it is. */
export interface RecapCity {
  name: string;
  country: string | null;
  nights: number;
  lat: number;
  lon: number;
}

export interface RecapCountry {
  name: string;
  days: number;
  new: boolean;
}

/** A place that is not home, with the time spent at it in the period and its number of stays. */
export interface RecapPlace {
  id: number;
  name: string | null;
  city: string | null;
  country: string | null;
  lat: number;
  lon: number;
  seconds: number;
  visits: number;
}

/** A date and a distance: the biggest day of travel, or of walking. */
export interface RecapDay {
  date: string;
  meters: number;
}

/** Where a stay was, and when; `meters` is its distance from home for the furthest, and 0 for the others. */
export interface RecapSpot {
  placeId: number | null;
  name: string | null;
  city: string | null;
  country: string | null;
  lat: number;
  lon: number;
  date: string;
  meters: number;
}

/**
 * What a period adds up to (`GET /api/recap`): `from` and `to` are the dates it covers (for all time, the timeline's first and last), and
 * `firstDate` and `lastDate` those of the whole timeline, null when it is empty.
 */
export interface RecapResponse {
  from: string;
  to: string;
  state: "done" | "pending";
  firstDate: string | null;
  lastDate: string | null;
  days: { total: number; withData: number };
  nights: { total: number; away: number; home: number; unknown: number };
  trips: { count: number; longest: RecapTrip | null; list: RecapTrip[] };
  distance: { totalMeters: number; movingSeconds: number; moves: number; byMode: RecapMode[] };
  flights: { count: number; meters: number; longest: RecapFlight | null };
  cities: { visited: number; slept: number; new: number; top: RecapCity[] };
  countries: { count: number; new: number; list: RecapCountry[] };
  places: { count: number; new: number; homeSeconds: number; totalSeconds: number; top: RecapPlace[]; mostVisited: RecapPlace | null };
  records: {
    biggestDay: RecapDay | null;
    mostWalked: RecapDay | null;
    furthest: RecapSpot | null;
    north: RecapSpot | null;
    south: RecapSpot | null;
    east: RecapSpot | null;
    west: RecapSpot | null;
  };
  timeZones: string[];
  /** Monday (1) to Sunday (7), all seven. */
  weekdays: { day: number; meters: number; seconds: number }[];
  months: { month: string; meters: number; nightsAway: number }[];
}
