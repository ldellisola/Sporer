import type {
  DayResponse,
  HeatResponse,
  LonLat,
  MapPlace,
  Mode,
  PlaceRef,
  RangeResponse,
  RecapResponse,
  RawPoint,
  TripResponse,
  TripsResponse,
} from "../api/types";
import { formatCount } from "../time/format";
import { boundsOf } from "./bounds";
import { HOME_IMAGE } from "./house";
import type { StyleSpecification } from "./style";

// --- GeoJSON ---
// Only what the map draws: points and lines, with the properties the layers below read. `maplibre-gl` takes these as they are.

export type Point = { type: "Point"; coordinates: LonLat };
export type LineString = { type: "LineString"; coordinates: LonLat[] };
export type Geometry = Point | LineString;
export type Feature<G extends Geometry, P> = { type: "Feature"; geometry: G; properties: P };
/** What the map can be brought to: the features, of any kind, whose positions are to be brought into view (see `MapView`'s `fitTo`). */
export type FitFeatures = readonly Feature<Geometry, unknown>[];
export type FeatureCollection<G extends Geometry, P> = { type: "FeatureCollection"; features: Feature<G, P>[] };

/** The mode of a move, or `unknown` for one the server could not tell. */
export type RouteMode = Mode | "unknown";

export type RouteProperties = { id: number; mode: RouteMode };
/**
 * A pin is one place of the day, however many of its stays there are. `order` is the number of the first of them (counted from 1,
 * see `stopOrders`) and `id` its id; `label` lists the numbers of all of them ("1 · 4" for a day that starts at the café and ends there),
 * and is what the pin shows; `name` is null for a place that has none (yet). `placeId` is the place the pin is, which a tap on it opens:
 * it is not `id`, which is a stay's, and one place for a pin that merges several stays.
 *
 * The pin of home, the place that is home on the day, has `home: true` and shows a house in place of its number: it has no number (its `order`
 * is 0, which puts its name first) and its `label` is empty, however many of its stays there are. A pin that is not home says nothing of it.
 */
export type StopProperties = { order: number; label: string; name: string | null; id: number; placeId: number; home?: true };
/** Which side of the middle of the drawing a dot is on, by longitude: its label is put on the other one, toward the inside of the drawing. */
export type LabelSide = "west" | "east";

/**
 * `id` is the place, which a tap on its dot opens (0 for a dot that is no place, the city of a trip: a tap on it opens nothing); `radius` is
 * in pixels; `label` is only there for the places that are named on the map, and so is `side`, which says where the label goes (see `withSides`).
 * `selected` is on the places picked to be merged into the place on show (see `allPlacesGeoJson`), which are drawn larger and in another colour.
 */
export type PlaceProperties = { id: number; radius: number; label?: string; side?: LabelSide; selected?: true };
export type HeatProperties = { weight: number };

/**
 * What a point says of itself in edit mode: nothing for a point that the timeline uses, and `ignored: true` for one that it does not (its status is not 0).
 * Those are the only properties: the time and the device stay in the day's points.
 */
export type EditPointProperties = Record<string, never> | { ignored: true };

/**
 * A raw point of the day in edit mode: where it is, whether the timeline ignores it, and its `id`, which is its index into the day's points
 * (`editPointsGeoJson`) and is what a selection is made of. The map's feature state is keyed by it, and a tap finds it as the `id` of the feature.
 */
export type EditPointFeature = Feature<Point, EditPointProperties> & { id: number };
export type EditPointCollection = { type: "FeatureCollection"; features: EditPointFeature[] };

export type RouteCollection = FeatureCollection<LineString, RouteProperties>;
export type StopCollection = FeatureCollection<Point, StopProperties>;
export type PlaceCollection = FeatureCollection<Point, PlaceProperties>;
export type HeatCollection = FeatureCollection<Point, HeatProperties>;

// --- Colours (the mockups) ---

/**
 * The colour of each mode, on the map and in the timeline, in both schemes. Bus and train are the transit spec's (§6): the train is the mockup's
 * purple, and the bus is the spec's brown, #A2845E, made darker here (the same hue, at a lightness of 47.7 % for 50.2 %) so that its routes keep
 * 3:1 against the light map (P6-R4): the spec's brown has 2.9:1 on a park and 2.8:1 on the flat map of the tests, this one 3.2:1 and 3.1:1 (and
 * 3.5:1 on the bare ground of the map). The purple has 3.4:1, 3.3:1 and 3.8:1 as it is.
 */
export const MODE_COLORS: Record<Mode, string> = {
  walk: "#34C759",
  cycle: "#30B0C7",
  drive: "#007AFF",
  bus: "#9A7D59",
  train: "#AF52DE",
  flight: "#FF9500",
};
/** The modes, in the order the menu of a move lists them. */
export const MODES: readonly Mode[] = ["walk", "cycle", "drive", "bus", "train", "flight"];
/** The word for each mode of a move, as the app writes it ("Walk · 1.2 km"); an unknown mode is just a "Move". */
export const MODE_WORDS = { walk: "Walk", cycle: "Cycle", drive: "Drive", bus: "Bus", train: "Train", flight: "Flight", unknown: "Move" } as const;
const UNKNOWN_MODE_COLOR = "#8E8E93";
export const PIN_COLOR = "#FF375F";
/** What a selected point of edit mode is drawn in. */
export const EDIT_SELECTED_COLOR = "#FF3B30";
/** The colour of a place picked to be merged: the blue of a selection, which no route or pin is. */
export const MERGE_SELECTED_COLOR = "#0A84FF";
const WHITE = "#FFFFFF";

/**
 * The mode a move is drawn and named by: its own, or `unknown` for a move whose mode the server could not tell (null, or left out of the JSON) and
 * for a mode this app does not know, which a server newer than the app may send: it is a "Move", in grey, and not a word or a colour that is missing.
 */
export const routeMode = (mode: string | null | undefined): RouteMode =>
  mode !== null && mode !== undefined && Object.hasOwn(MODE_COLORS, mode) ? (mode as Mode) : "unknown";

/** The colour a move is drawn in on the map and in the timeline; a move whose mode the server could not tell is grey. */
export const modeColor = (mode: RouteMode): string => (mode === "unknown" ? UNKNOWN_MODE_COLOR : MODE_COLORS[mode]);

// --- Data for the sources ---

function point<P>(lon: number, lat: number, properties: P): Feature<Point, P> {
  return { type: "Feature", properties, geometry: { type: "Point", coordinates: [lon, lat] } };
}

/** A move is a line only with two positions or more; the server never sends fewer, and the map would refuse them. */
function route(id: number, mode: Mode | null | undefined, geometry: LonLat[]): Feature<LineString, RouteProperties>[] {
  if (geometry.length < 2) return [];
  return [{ type: "Feature", properties: { id, mode: routeMode(mode) }, geometry: { type: "LineString", coordinates: geometry } }];
}

/**
 * The number of each stay of a day that has a pin and is not home, by the id of the stay: counted from 1 in the order of the day. A stay at a
 * position that matched no place has no position to draw, so it has no pin and no number; a stay at home has a pin that shows a house, and no
 * number: the numbers are those of the other stops. The pins of the map are labelled from this and the rows of the timeline are numbered from
 * it, so that the two always agree.
 */
export function stopOrders(day: DayResponse): Map<number, number> {
  const orders = new Map<number, number>();
  for (const segment of day.segments) {
    if (segment.kind === "stay" && segment.place !== null && !segment.home) orders.set(segment.id, orders.size + 1);
  }
  return orders;
}

/**
 * Says for each labelled dot of a drawing which side of its middle the dot is on, so that its label goes toward the inside of it: the map
 * does not move a label back onto the screen once it has put it beyond the edge, so the outermost dots would lose their names to it, while a
 * label that points inward has the whole of the drawing to lie in. The middle is that of the longitudes of everything the map is brought to
 * (the routes and the dots), where the fit puts the middle of what is free; a dot in the middle itself is of the west, and a drawing that is a
 * single dot has its label at its right, as every label had. The longitudes are on a circle: a drawing across the antimeridian has its middle
 * halfway between its two ends the short way round. Dots with no label say nothing. It sets `side` on the dots it is given, which the caller has just made.
 */
function withSides(routes: RouteCollection, places: PlaceCollection): PlaceCollection {
  const bounds = boundsOf([...routes.features, ...places.features]);
  if (bounds === null) return places;
  const middle = (bounds[0][0] + bounds[1][0]) / 2;
  for (const dot of places.features) {
    if (dot.properties.label === undefined) continue;
    const away = ((((dot.geometry.coordinates[0] - middle + 540) % 360) + 360) % 360) - 180; // from the middle, east positive, within -180 to 180
    dot.properties.side = away > 0 ? "east" : "west";
  }
  return places;
}

/** The point on the map that is a place: where its pin is, for whatever is to be brought into view. */
export const placePoint = (place: PlaceRef): Feature<Point, Record<string, never>> => point(place.lon, place.lat, {});

/**
 * The routes of a day (every move, with its mode) and its stops: a pin for each place the day was spent at, labelled with the
 * numbers of its stays (`stopOrders`), so that a day that starts and ends at the same place has one pin that says "1 · 4" and not two
 * that print their numbers over each other. Pins come in the order of their first stay. The pin of home is one for the place however many
 * of its stays there are, and says no number: it has `home: true`, and the layers draw a house on it. Home is the place that is home on the day
 * and its stays are all home, so that a pin is never both. Gaps are not drawn: the day is never bridged with a line that was not travelled.
 */
export function dayGeoJson(day: DayResponse): { routes: RouteCollection; stops: StopCollection } {
  const orders = stopOrders(day);
  const routes: RouteCollection = { type: "FeatureCollection", features: [] };
  const stops: StopCollection = { type: "FeatureCollection", features: [] };
  const pinOf = new Map<number, Feature<Point, StopProperties>>(); // by the id of the place: places are merged by the server, not here
  for (const segment of day.segments) {
    if (segment.kind === "move") {
      routes.features.push(...route(segment.id, segment.mode, segment.geometry));
    } else if (segment.kind === "stay" && segment.place !== null) {
      const { place } = segment;
      const order = orders.get(segment.id); // none for a stay at home, which is drawn as a house
      const pin = pinOf.get(place.id);
      if (pin === undefined) {
        const created =
          order === undefined
            ? point(place.lon, place.lat, { order: 0, label: "", name: place.name, id: segment.id, placeId: place.id, home: true })
            : point(place.lon, place.lat, { order, label: String(order), name: place.name, id: segment.id, placeId: place.id });
        pinOf.set(place.id, created);
        stops.features.push(created);
      } else if (order !== undefined && pin.properties.home === undefined) {
        pin.properties.label += ` · ${order}`;
      }
    }
  }
  return { routes, stops };
}

/**
 * The map of a place: no routes, and one pin where the place is, drawn as the pin of a stop of a day (so it is the same pink pin, with
 * the place's name beside it). It is no stop of a day, and has no number: its label, which the pins show, is empty.
 */
export function placeGeoJson(place: PlaceRef): { routes: RouteCollection; stops: StopCollection } {
  return {
    routes: { type: "FeatureCollection", features: [] },
    stops: { type: "FeatureCollection", features: [point(place.lon, place.lat, { order: 1, label: "", name: place.name, id: place.id, placeId: place.id })] },
  };
}

/** How many places carry a name on the map. */
const LABELLED_PLACES = 5;
const MIN_DOT_RADIUS = 4;
const DOT_RADIUS_RANGE = 12;

/** The radius in pixels of the dot of a place that has `amount` of whatever the dots are sized by, where `max` is the most that any has: its area follows it. */
const dotRadius = (amount: number, max: number): number => (max > 0 ? MIN_DOT_RADIUS + DOT_RADIUS_RANGE * Math.sqrt(amount / max) : MIN_DOT_RADIUS);

/**
 * The routes of a period, and a dot for each place whose radius grows with the time spent there: `4 + 12 * sqrt(seconds / max)`
 * pixels (so that the area follows the time), where `max` is the most time spent in any place. The five places with the most
 * time carry a label, their name or else their city, when they have either.
 */
export function rangeGeoJson(range: RangeResponse): { routes: RouteCollection; places: PlaceCollection } {
  const routes: RouteCollection = {
    type: "FeatureCollection",
    features: range.moves.flatMap((move) => route(move.id, move.mode, move.geometry)),
  };

  const max = range.places.reduce((most, place) => Math.max(most, place.seconds), 0);
  // The sort is stable, so places that spent the same time are labelled in the order the server gave them.
  const labelled = new Set(
    [...range.places].sort((a, b) => b.seconds - a.seconds).slice(0, LABELLED_PLACES),
  );
  const places: PlaceCollection = {
    type: "FeatureCollection",
    features: range.places.map((place) => {
      const radius = dotRadius(place.seconds, max);
      const label = labelled.has(place) ? (place.name ?? place.city ?? undefined) : undefined;
      return point(place.lon, place.lat, label === undefined ? { id: place.id, radius } : { id: place.id, radius, label });
    }),
  };
  return { routes, places: withSides(routes, places) };
}

/** The smallest dot of the map of all the places: they are small next to home, and a dot is to be tapped. */
const MIN_ALL_PLACES_RADIUS = 6;

/**
 * Every place in use as a dot (`GET /api/places`), for the Places view and round a place: sized by the time spent there as a period's dots are, but never
 * under 6 pixels (the time of home makes most of them small, and each is to be tapped), and each named by its own name when it has one. All the names are
 * offered and MapLibre shows those that fit: the dots come the most time first, as the API has them, so a name that collides with another gives way to the
 * place with more time. `except` is left out (the place on show, which has its pin), and the places of `selected` say so (picked to be merged into it).
 */
export function allPlacesGeoJson(places: readonly MapPlace[], except: number | null = null, selected: ReadonlySet<number> = new Set()): PlaceCollection {
  const max = places.reduce((most, place) => Math.max(most, place.seconds), 0);
  const features: Feature<Point, PlaceProperties>[] = [];
  for (const place of places) {
    if (place.id === except) continue;
    const properties: PlaceProperties = { id: place.id, radius: Math.max(MIN_ALL_PLACES_RADIUS, dotRadius(place.seconds, max)) };
    if (place.name !== null) properties.label = place.name;
    if (selected.has(place.id)) properties.selected = true;
    features.push(point(place.lon, place.lat, properties));
  }
  return { type: "FeatureCollection", features };
}

/** What a city's dot says on the map of the trips and of a trip, in the trips' wording ("Lisbon · 4 nights", "Lisbon · 1 night"). */
const cityLabel = (name: string, nights: number): string => `${name} · ${formatCount(nights, "night")}`;

/** A city of the trips: the nights slept in it over all of them, and the sums that its position is the mean of, by nights. */
interface CityTotal {
  name: string;
  nights: number;
  lonSum: number;
  latSum: number;
  /** Where the first of its stays put it, for a city that has no nights to weigh them by. */
  first: [lon: number, lat: number];
}

/**
 * The map of all the trips: no routes, and a dot for each city that was slept in, a (name, country) pair counted once however many trips
 * it is in, with its nights over all of them. The radius is that of a period's dots (`4 + 12 * sqrt(nights / max)`), where `max` is the most
 * nights in any city, and the five cities with the most nights carry the label of a trip's cities, "Lisbon · 9 nights". A city is where the
 * trips that were in it put it, the mean of their positions weighed by their nights. The dots come in the order the cities are first met,
 * newest trip first, which is also the order that cities with as many nights are labelled in.
 *
 * Every dot has the `id` 0: a city is no place, and a tap on its dot opens nothing (the map passes over what has no place's id).
 */
export function tripsGeoJson(trips: TripsResponse): { routes: RouteCollection; places: PlaceCollection } {
  const totals = new Map<string, CityTotal>();
  for (const trip of trips.trips) {
    for (const city of trip.cities) {
      const key = `${city.name}\u0000${city.country ?? ""}`;
      const total = totals.get(key) ?? { name: city.name, nights: 0, lonSum: 0, latSum: 0, first: [city.lon, city.lat] };
      total.nights += city.nights;
      total.lonSum += city.lon * city.nights;
      total.latSum += city.lat * city.nights;
      totals.set(key, total);
    }
  }

  const cities = [...totals.values()];
  const max = cities.reduce((most, city) => Math.max(most, city.nights), 0);
  const labelled = new Set([...cities].sort((a, b) => b.nights - a.nights).slice(0, LABELLED_PLACES)); // stable, as a period's
  const places: PlaceCollection = {
    type: "FeatureCollection",
    features: cities.map((city) => {
      const [lon, lat] = city.nights > 0 ? [city.lonSum / city.nights, city.latSum / city.nights] : city.first;
      const radius = dotRadius(city.nights, max);
      return point(lon!, lat!, labelled.has(city) ? { id: 0, radius, label: cityLabel(city.name, city.nights) } : { id: 0, radius });
    }),
  };
  const routes: RouteCollection = { type: "FeatureCollection", features: [] };
  return { routes, places: withSides(routes, places) };
}

/**
 * The map of a recap: a dot for each city of its nights away, where it is, sized and named as the trips' are ("Lisbon · 4 nights"), the five
 * with the most nights named. A period with no night away has its places instead, the most time first, each named, which a tap opens. No routes:
 * a recap is numbers, and may cover years.
 */
export function recapGeoJson(recap: RecapResponse): { routes: RouteCollection; places: PlaceCollection } {
  const routes: RouteCollection = { type: "FeatureCollection", features: [] };
  const cities = recap.cities.top;
  if (cities.length > 0) {
    const max = cities.reduce((most, city) => Math.max(most, city.nights), 0);
    const features = cities.map((city, index) =>
      point(city.lon, city.lat, index < LABELLED_PLACES ? { id: 0, radius: dotRadius(city.nights, max), label: cityLabel(city.name, city.nights) } : { id: 0, radius: dotRadius(city.nights, max) }),
    );
    return { routes, places: withSides(routes, { type: "FeatureCollection", features }) };
  }
  const top = recap.places.top;
  const max = top.reduce((most, place) => Math.max(most, place.seconds), 0);
  const features = top.map((place, index) => {
    const radius = dotRadius(place.seconds, max);
    const name = place.name ?? place.city;
    return point(place.lon, place.lat, index < LABELLED_PLACES && name !== null ? { id: place.id, radius, label: name } : { id: place.id, radius });
  });
  return { routes, places: withSides(routes, { type: "FeatureCollection", features }) };
}

/** A point of the map to bring it to, with nothing to say of itself: what a card of the recap shows where it is about. */
export function focusPoint(lon: number, lat: number): Feature<Point, Record<string, never>> {
  return point(lon, lat, {});
}

/**
 * The map of one trip: its moves as routes (each with its mode, so that the layers colour them by it and draw the flights dashed), and a
 * dot for each of its cities, where the city is, sized as the dots of the trips are (`4 + 12 * sqrt(nights / max)` pixels, where `max` is
 * the most nights in any city of the trip). Unlike the trips' map, which names the five cities with the most nights, every city of a trip
 * is named, in the same words ("Lisbon · 4 nights"): a trip has few of them, and what the map is for is to say where it went. The dots are
 * `id: 0` like those: a city is no place, and a tap on its dot opens nothing.
 */
export function tripGeoJson(trip: TripResponse): { routes: RouteCollection; places: PlaceCollection } {
  const routes: RouteCollection = {
    type: "FeatureCollection",
    features: trip.moves.flatMap((move) => route(move.id, move.mode, move.geometry)),
  };
  const max = trip.cities.reduce((most, city) => Math.max(most, city.nights), 0);
  const places: PlaceCollection = {
    type: "FeatureCollection",
    features: trip.cities.map((city) => point(city.lon, city.lat, { id: 0, radius: dotRadius(city.nights, max), label: cityLabel(city.name, city.nights) })),
  };
  return { routes, places: withSides(routes, places) };
}

/** What every point of edit mode says of itself: nothing, so that one object does, and the worker is sent it once. */
const NO_PROPERTIES: Record<string, never> = {};
/** What a point that the timeline ignores (a status other than 0) says of itself: one object too. */
const IGNORED: { ignored: true } = { ignored: true };

/**
 * A point for each raw point of a day, for edit mode: at `[lon, lat]`, with the index of the point in `points` as its numeric `id` (a selection is a
 * set of those, and the map's feature state, which is what draws a point as selected, is keyed by it) and no properties, but for `ignored` on a point
 * that the timeline ignores (its status is not 0: drawn hollow). The time and the device stay in `points`: the map has no use for them, and a dense day
 * has some 40,000 points.
 */
export function editPointsGeoJson(points: readonly RawPoint[]): EditPointCollection {
  return {
    type: "FeatureCollection",
    features: points.map(([, lon, lat, , status], id) => ({
      type: "Feature",
      id,
      properties: status === 0 ? NO_PROPERTIES : IGNORED,
      geometry: { type: "Point", coordinates: [lon, lat] },
    })),
  };
}

/** A point for each cell of the heat, weighing what share of the most time spent in any cell its time is (0 to 1). */
export function heatGeoJson(heat: HeatResponse): HeatCollection {
  const { maxSeconds } = heat;
  return {
    type: "FeatureCollection",
    features: heat.cells.map(([lon, lat, seconds]) => point(lon, lat, { weight: maxSeconds > 0 ? seconds / maxSeconds : 0 })),
  };
}

// --- Sources and layers ---

/** The ids of the GeoJSON sources the map adds (prefixed, so that no style of a map server has the same). */
export const SOURCE_IDS = {
  routes: "sporer-routes",
  stops: "sporer-stops",
  places: "sporer-places",
  heat: "sporer-heat",
  editPoints: "sporer-edit-points",
} as const;

/** The ids of the layers, in the order they are drawn: the first is at the bottom. */
export const LAYER_IDS = {
  heat: "sporer-heat",
  routeCasing: "sporer-route-casing",
  dayRoute: "sporer-day-route",
  dayFlight: "sporer-day-flight",
  rangeRoute: "sporer-range-route",
  rangeFlight: "sporer-range-flight",
  editPointHalos: "sporer-edit-point-halos",
  editPoints: "sporer-edit-points",
  places: "sporer-places",
  placeLabelsWest: "sporer-place-labels-west",
  placeLabelsEast: "sporer-place-labels-east",
  stops: "sporer-stops",
  stopNames: "sporer-stop-names",
  stopHome: "sporer-stop-home",
  stopNumbers: "sporer-stop-numbers",
} as const;

/**
 * A day is drawn bold, with pins; a period (week, month, year, range) is drawn faint by default (the owner may have it at full strength), with dots;
 * the trips are the dots of their cities, with no routes; a trip is drawn bold as a day is, with the dots of its cities; the places (and a place among
 * them) are dots with no routes.
 */
export type RouteView = "day" | "range" | "trips" | "trip" | "places";

export type LayerSpecification = StyleSpecification["layers"][number];
type LineLayer = Extract<LayerSpecification, { type: "line" }>;
type FilterSpecification = NonNullable<LineLayer["filter"]>;
type LineColor = NonNullable<NonNullable<LineLayer["paint"]>["line-color"]>;

const DAY_ROUTE_WIDTH = 4;
const CASING_WIDTH = 7;
const RANGE_ROUTE_WIDTH = 2.4;
/** What a period's routes are drawn at when they are faded (the default), and at when they are not. */
const RANGE_ROUTE_OPACITY = 0.35;
const FULL_ROUTE_OPACITY = 1;
/** Dashes and gaps, in multiples of the line's width. */
const FLIGHT_DASH: [number, number] = [2, 2];

/** What the route layers are drawn at while a heat layer is under them: a fifth, so that the glow shows through. */
const ROUTE_OPACITY_UNDER_HEAT = 0.2;

/**
 * The route layers, with the opacity each has when nothing is under it: a day's are solid (the specs give them no opacity), a period's are faint by
 * default (and the owner may set them to full strength: `routeOpacity`). The heat fades all of them by a change of this paint property, so the layers
 * are not made again.
 */
const ROUTE_OPACITY: Record<string, number> = {
  [LAYER_IDS.routeCasing]: 1,
  [LAYER_IDS.dayRoute]: 1,
  [LAYER_IDS.dayFlight]: 1,
  [LAYER_IDS.rangeRoute]: RANGE_ROUTE_OPACITY,
  [LAYER_IDS.rangeFlight]: RANGE_ROUTE_OPACITY,
};

/** The ids of the layers that draw the routes, the day's and the period's alike (whichever is hidden is faded too). */
export const ROUTE_LAYERS: readonly string[] = Object.keys(ROUTE_OPACITY);

/**
 * The opacity the route layer `layerId` is drawn at: with a heat layer under it, the fifth that lets the glow through; otherwise its own, which for
 * a period's routes is the faint one while `fade` is on and full when it is off (a day's are solid either way).
 */
export function routeOpacity(layerId: string, underHeat: boolean, fade = true): number {
  if (underHeat) return ROUTE_OPACITY_UNDER_HEAT;
  return fade ? (ROUTE_OPACITY[layerId] ?? 1) : FULL_ROUTE_OPACITY;
}

const IS_FLIGHT: FilterSpecification = ["==", ["get", "mode"], "flight"];
const IS_NOT_FLIGHT: FilterSpecification = ["!=", ["get", "mode"], "flight"];

/** The colour of a line by the mode of its feature. */
const MODE_COLOR: LineColor = [
  "match",
  ["get", "mode"],
  "walk", MODE_COLORS.walk,
  "cycle", MODE_COLORS.cycle,
  "drive", MODE_COLORS.drive,
  "bus", MODE_COLORS.bus,
  "train", MODE_COLORS.train,
  "flight", MODE_COLORS.flight,
  UNKNOWN_MODE_COLOR,
];

/** The font OpenFreeMap serves glyphs for; where a map server has no such font, MapLibre draws the text itself. */
const BOLD_FONT = ["Noto Sans Bold"];
const LABEL_SIZE = 12;

type CircleLayer = Extract<LayerSpecification, { type: "circle" }>;
type CircleRadius = Extract<NonNullable<NonNullable<CircleLayer["paint"]>["circle-radius"]>, readonly unknown[]>;

/**
 * The radius of a stop pin in pixels: 12 for one number, and larger for a label that lists several ("1 · 4" is about twice as wide
 * as "1"), so that the white numbers stay inside the pin: outside it they would be white on the map and no longer there. It is
 * 6 px and 2.2 px for each character of the label, which is the width of the text and a margin.
 */
const PIN_RADIUS: CircleRadius = ["max", 12, ["+", 6, ["*", 2.2, ["length", ["to-string", ["get", "label"]]]]]];

type SymbolLayer = Extract<LayerSpecification, { type: "symbol" }>;
type Anchors = NonNullable<NonNullable<SymbolLayer["layout"]>["text-variable-anchor"]>;

/** The pins of home, which show a house, and the others, which show their numbers. A pin that says nothing of home is not home. */
const IS_HOME: FilterSpecification = ["==", ["get", "home"], true];
const IS_NOT_HOME: FilterSpecification = ["!=", ["get", "home"], true];

/** The dots that carry a label, those at the east of the drawing and the others (one that says no side is one of those). */
const LABELLED_EAST: FilterSpecification = ["all", ["has", "label"], ["==", ["get", "side"], "east"]];
const LABELLED_WEST: FilterSpecification = ["all", ["has", "label"], ["!=", ["get", "side"], "east"]];

/**
 * The names of the dots on one side of the drawing. A label goes toward the inside of it (see `withSides`), which one layer cannot say for
 * both sides, since the order of the places a label may be put at is not something a feature can choose: the west dots have theirs at the right
 * of the dot, the east dots at its left (the anchor is the side of the text that is next to the dot, so "left" is a text on the right).
 * A label that collides with another is moved to the next place, which is at a corner of the dot on the same side, above or below, and one that
 * has none free is left out, and its dot stays. All the places are inward ones, and none is at the outer side, or centred above or below, where a
 * label that has been put by the dot at the edge of the screen would be cut off: MapLibre keeps a label at the place it last found free, and does
 * not go back to its first choice once the camera has moved on (a fit that starts at the world finds some places taken that are free when it ends),
 * so a place that clips at the edge would stay once it had been taken. A dot that says no side is a west one, as every dot was.
 */
function placeLabels(id: string, filter: FilterSpecification, anchors: Anchors, paint: SymbolLayer["paint"]): LayerSpecification {
  return {
    id,
    type: "symbol",
    source: SOURCE_IDS.places,
    filter,
    layout: {
      "text-field": ["get", "label"],
      "text-font": BOLD_FONT,
      "text-size": LABEL_SIZE,
      "text-variable-anchor": anchors,
      "text-radial-offset": ["+", ["/", ["get", "radius"], LABEL_SIZE], 0.3], // clear of the dot, in ems
      "text-justify": "auto",
    },
    paint,
  };
}

/** Whether a place's dot is one picked to be merged (a property of the feature: the places are few enough to be made again when one is picked). */
const IS_MERGE_SELECTED: CircleRadius = ["has", "selected"];
/** A picked place's dot is at least this large, whatever its time. */
const MERGE_SELECTED_RADIUS = 10;

/** Whether a feature of the edit points is selected: the map's feature state, set by id (a feature that has none is not). */
const IS_SELECTED: CircleRadius = ["boolean", ["feature-state", "selected"], false];
/** Whether a point of the edit points is one that the timeline ignores (a property of the feature, which a used point has not). */
const IS_IGNORED: CircleRadius = ["boolean", ["get", "ignored"], false];
/** An ignored point is a ring with no fill, 1.5 pixels wide, in the muted ink of the scheme (`--ink-muted`: darker on a light map, so that it reads there). */
const EDIT_IGNORED_COLOR = { light: "#6C6C70", dark: "#8E8E93" } as const;
const EDIT_IGNORED_RING_WIDTH = 1.5;

/** The edit points are drawn small, and a selected one larger and red: 4 and 7 pixels of radius. */
const EDIT_POINT_RADIUS = 4;
const EDIT_POINT_SELECTED_RADIUS = 7;
/** The edge of a dot, in pixels: its halo reaches this far beyond it. */
const EDIT_POINT_HALO_WIDTH = 1;

/**
 * Every layer the map draws, from the bottom up: the heat, the routes, the points of edit mode (their halos, then the dots), the place dots with
 * their labels, the stop pins with their names and their numbers (or the house, on the pin of home). The points are over the routes and under the
 * pins: they are drawn in edit mode only (the source of every other view is empty). Layers of the routes of the other views are there but hidden, so
 * that going from a day to a month, or back, only changes their visibility: a day's routes (bold, over a casing) are shown for a day and for a trip,
 * a period's (faint by default) for a period, and the list of trips shows no routes at all. The dots, their labels and the pins are not hidden by any
 * view; the source of the ones that a view does not draw is empty. `dark` is for the text on the map, which is dark on a light map and
 * light on a dark one.
 */
export function layerSpecs(view: RouteView, dark: boolean, fade = true): LayerSpecification[] {
  const shown = (...shownIn: RouteView[]): "visible" | "none" => (shownIn.includes(view) ? "visible" : "none");
  const ink = dark ? "#F2F2F7" : "#1C1C1E";
  const halo = dark ? "#1C1C1E" : WHITE;
  const rangeOpacity = routeOpacity(LAYER_IDS.rangeRoute, false, fade);
  const labelPaint = { "text-color": ink, "text-halo-color": halo, "text-halo-width": 2 };

  return [
    {
      id: LAYER_IDS.heat,
      type: "heatmap",
      source: SOURCE_IDS.heat,
      paint: {
        "heatmap-weight": ["get", "weight"],
        "heatmap-intensity": ["interpolate", ["linear"], ["zoom"], 0, 0.6, 14, 2.4],
        "heatmap-radius": ["interpolate", ["linear"], ["zoom"], 0, 6, 8, 16, 14, 44],
        "heatmap-opacity": 0.85,
        "heatmap-color": [
          "interpolate", ["linear"], ["heatmap-density"],
          0, "rgba(255,45,85,0)",
          0.2, "rgba(255,45,85,0.35)",
          0.5, "#FF5A1F",
          0.8, "#FFC233",
          1, "#FFF6C2",
        ],
      },
    },
    {
      id: LAYER_IDS.routeCasing,
      type: "line",
      source: SOURCE_IDS.routes,
      filter: IS_NOT_FLIGHT, // a solid casing under a dashed line would fill its gaps
      layout: { "line-cap": "round", "line-join": "round", visibility: shown("day", "trip") },
      paint: { "line-color": WHITE, "line-width": CASING_WIDTH },
    },
    {
      id: LAYER_IDS.dayRoute,
      type: "line",
      source: SOURCE_IDS.routes,
      filter: IS_NOT_FLIGHT,
      layout: { "line-cap": "round", "line-join": "round", visibility: shown("day", "trip") },
      paint: { "line-color": MODE_COLOR, "line-width": DAY_ROUTE_WIDTH },
    },
    {
      id: LAYER_IDS.dayFlight,
      type: "line",
      source: SOURCE_IDS.routes,
      filter: IS_FLIGHT,
      layout: { "line-cap": "butt", "line-join": "round", visibility: shown("day", "trip") }, // round caps would close the gaps
      paint: { "line-color": MODE_COLORS.flight, "line-width": DAY_ROUTE_WIDTH, "line-dasharray": FLIGHT_DASH },
    },
    {
      id: LAYER_IDS.rangeRoute,
      type: "line",
      source: SOURCE_IDS.routes,
      filter: IS_NOT_FLIGHT,
      layout: { "line-cap": "round", "line-join": "round", visibility: shown("range") },
      paint: { "line-color": MODE_COLOR, "line-width": RANGE_ROUTE_WIDTH, "line-opacity": rangeOpacity },
    },
    {
      id: LAYER_IDS.rangeFlight,
      type: "line",
      source: SOURCE_IDS.routes,
      filter: IS_FLIGHT,
      layout: { "line-cap": "butt", "line-join": "round", visibility: shown("range") },
      paint: {
        "line-color": MODE_COLORS.flight,
        "line-width": RANGE_ROUTE_WIDTH,
        "line-opacity": rangeOpacity,
        "line-dasharray": FLIGHT_DASH,
      },
    },
    {
      // The halos of the raw points of the day in edit mode, a layer of their own under the dots: a halo drawn as each dot's own stroke would paint over the dots
      // before it, and a dense track would read as a white band. Here every dot is over every halo, so a dense track is dark dots with a light edge. The halo
      // is as far as the dot's edge would have been (its radius and a pixel), so a dot that stands alone looks as if it had a stroke.
      id: LAYER_IDS.editPointHalos,
      type: "circle",
      source: SOURCE_IDS.editPoints,
      paint: {
        // An ignored point that is not selected has no halo (radius 0): it is a ring with nothing in it, and a halo would fill it. Selected, it is like any other.
        "circle-radius": ["case", IS_SELECTED, EDIT_POINT_SELECTED_RADIUS + EDIT_POINT_HALO_WIDTH, IS_IGNORED, 0, EDIT_POINT_RADIUS + EDIT_POINT_HALO_WIDTH],
        "circle-color": halo,
      },
    },
    {
      // The raw points of the day in edit mode: dots in the ink of the scheme (an ignored point is a grey ring, with no fill) with a halo of the other (the layer
      // under this), so that they read on a light map and on a dark one, and over a route of any colour. A selected one is bigger and red, by the feature state of
      // its id (never by new data: a tap would redraw 40,000).
      id: LAYER_IDS.editPoints,
      type: "circle",
      source: SOURCE_IDS.editPoints,
      paint: {
        "circle-radius": ["case", IS_SELECTED, EDIT_POINT_SELECTED_RADIUS, EDIT_POINT_RADIUS],
        "circle-color": ["case", IS_SELECTED, EDIT_SELECTED_COLOR, IS_IGNORED, "rgba(0,0,0,0)", ink],
        // The ring of an ignored point (hollow dots do not paint over the others, as a stroke on every dot would): not on a used dot, nor on a selected one.
        "circle-stroke-color": dark ? EDIT_IGNORED_COLOR.dark : EDIT_IGNORED_COLOR.light,
        "circle-stroke-width": ["case", ["all", IS_IGNORED, ["!", IS_SELECTED]], EDIT_IGNORED_RING_WIDTH, 0],
      },
    },
    {
      id: LAYER_IDS.places,
      type: "circle",
      source: SOURCE_IDS.places,
      // The small dots on top of the big ones, and the picked ones on top of all.
      layout: { "circle-sort-key": ["case", IS_MERGE_SELECTED, 0, ["-", ["get", "radius"]]] },
      paint: {
        "circle-radius": ["case", IS_MERGE_SELECTED, ["max", ["get", "radius"], MERGE_SELECTED_RADIUS], ["get", "radius"]],
        "circle-color": ["case", IS_MERGE_SELECTED, MERGE_SELECTED_COLOR, PIN_COLOR],
        "circle-opacity": 0.92,
        "circle-stroke-color": WHITE,
        "circle-stroke-width": ["case", IS_MERGE_SELECTED, 3, 2],
      },
    },
    placeLabels(LAYER_IDS.placeLabelsWest, LABELLED_WEST, ["left", "top-left", "bottom-left"], labelPaint),
    placeLabels(LAYER_IDS.placeLabelsEast, LABELLED_EAST, ["right", "top-right", "bottom-right"], labelPaint),
    {
      id: LAYER_IDS.stops,
      type: "circle",
      source: SOURCE_IDS.stops,
      paint: {
        "circle-radius": PIN_RADIUS,
        "circle-color": PIN_COLOR,
        "circle-stroke-color": WHITE,
        "circle-stroke-width": 3,
      },
    },
    {
      id: LAYER_IDS.stopNames,
      type: "symbol",
      source: SOURCE_IDS.stops,
      filter: ["has", "name"],
      layout: {
        "text-field": ["get", "name"],
        "text-font": BOLD_FONT,
        "text-size": LABEL_SIZE,
        "text-variable-anchor": ["left"], // to the right of the pin, as in the mockup; two pins at one place are named once
        "text-radial-offset": ["+", ["/", PIN_RADIUS, LABEL_SIZE], 0.5], // the pin's radius and outline, and a little more, in ems
        "text-justify": "left",
        "symbol-sort-key": ["get", "order"],
      },
      paint: labelPaint,
    },
    {
      // The house on the pin of home, where its number would be: white, as the numbers are (an SDF image, `house`, takes the colour of the layer).
      // Placed before the names, like the numbers, and for the same reason it is never left out: the timeline marks home, so the map does.
      id: LAYER_IDS.stopHome,
      type: "symbol",
      source: SOURCE_IDS.stops,
      filter: IS_HOME,
      layout: { "icon-image": HOME_IMAGE, "icon-allow-overlap": true },
      paint: { "icon-color": WHITE },
    },
    {
      // The last layer, which MapLibre places first: no name or label hides a number. And no number is left out for another one
      // being near: the timeline shows every number, so the map does. Home has none: it has a house, in the layer under this.
      id: LAYER_IDS.stopNumbers,
      type: "symbol",
      source: SOURCE_IDS.stops,
      filter: IS_NOT_HOME,
      layout: {
        "text-field": ["get", "label"],
        "text-font": BOLD_FONT,
        "text-size": LABEL_SIZE,
        "text-allow-overlap": true,
      },
      paint: { "text-color": WHITE },
    },
  ];
}
