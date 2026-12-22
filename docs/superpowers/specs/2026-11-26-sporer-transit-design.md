# Sporer: trains and buses

- **Date:** 2026-11-26
- **Status:** decisions marked (owner) were made by the owner on 2026-11-26; the rest are calls they can overturn
- **Replaces:** web app spec §2 "Train / public-transport detection", §4.2's list of route colours (for bus and train), §6.5 "Train is
  shown as drive in v1" and the train line of §11
- **As built:** where the build differs from this design (the web's bus colour, batched rebuilds as tiles arrive, short dips inside a
  train ride, and smaller points), see `docs/superpowers/plans/2026-11-26-sporer-transit-rulings.md`
- **Revised 2026-12-22 (owner: "do 1 to 4"):** a move is cut into legs where the way of travelling changes (§2.3), and a bus is told from a
  car by the bus stops at its ends (§2, §3). §2, §2.2, §3, §7 and §8 are rewritten for that; the first design's rules 2 to 4 are gone.
  The rules were set against the owner's own points of October to December 2026 (the days they corrected, and 9 December).

Throughout, **(owner)** marks a decision the owner made; **(call)** marks a decision made on their behalf.

---

## 1. Intent

Today a move is walked, cycled, driven or flown. A train is called *drive*, because speed alone cannot tell a train from a car, and a bus is
*drive* too. The owner lives in Oslo and travels by train, metro, tram and bus far more than by car, so most "drive" moves are wrong.

Two new modes come in, and the owner can correct any move by hand:

| Mode | What it covers |
| --- | --- |
| `train` | Every kind of rail: mainline and local trains, the metro (T-bane), trams, light rail, funiculars **(owner: one mode for all rail)** |
| `bus` | Buses and coaches |

Ferries stay as they are (owner). The full list of modes becomes **walk, cycle, drive, bus, train, flight**.

## 2. How a move gets its mode

Segmenting (stays, moves, gaps, flights) does not change. Each move that is not a flight is then **cut into legs** where the way of
travelling changes (§2.3), and each leg is stored as a move of its own with its own mode. The first rule that applies wins.

1. **The owner's choice.** If the owner set a mode (§5), and that edit covers more than half of a leg's time, the leg has that mode. An
   edit made on a whole journey before it was cut into legs covers all its legs, so the journey keeps that mode as one move.
2. **A leg on foot** is a *walk*.
3. **A leg on a railway** is a *train*. Railway lines come from OpenStreetMap (§3). No leg is on a railway until the railways along the
   whole move are cached; until then its rides are on wheels, and become trains later, when the data arrives.
4. **A leg on wheels** is:
   - a *bus* when it starts and ends within 50 m of a bus stop (§3; widened to the point's accuracy, up to 75 m) and at least 60 % of its
     path is near a bus route **(call; replaces the owner's "shorter than 20 km" once the stops are known)**;
   - else a *cycle* when it is slow: nine tenths of the time it moves it is below `CycleMaxKmh` (25 km/h), or below 40 km/h when the
     phone says cycling more often than driving. The phone's "driving" alone does not make it a drive: it says driving on a steady
     bicycle too, and on an electric scooter (the owner's ride of 9 December, capped at 20 km/h). A scooter is a *cycle*: it has no
     mode of its own **(call)**;
   - else a *drive*.
   - While the bus stops around its ends are not cached (or are never fetched, `Transit__Enabled=false`), a leg that is not a cycle is
     a bus when it is shorter than `BusMaxKm` (20 km) **(owner)**, or longer and at least `TransitMinShare` (80 %) of it is near a bus
     route **(owner)**, and a drive otherwise.
5. **A flight** is never cut. It is a train when it looks like ground travel and follows a railway: at least one point per 2 km of its
   path, the 90th percentile of its hop speeds at most `TrainMaxKmh` (350 km/h), and 80 % of its path near a railway. Its line is then
   the points it went through and its distance their sum, not the great-circle arc.

Adjacent moves that both end up as *train*, with nothing between them, are merged into one move **(call)**: a fast train is split by the
flight rule wherever it slows down, and the pieces are one ride. Legs of one move that end up next to each other with the same mode
(after the owner's choices) are one move too.

### 2.1 What "near" means

- The path is the move's cleaned points in time order. Each hop between two points is sampled every 25 m, both ends included.
- A sample is **near** a line when its distance to the line is at most `max(TransitNearMeters, min(accuracy, 75 m))`, where
  `TransitNearMeters` is 30 m and `accuracy` is the worse reported accuracy of the hop's two points (none reported counts as 0).
- A hop's matched length is its length times the share of its samples that are near. A **tunnel hop** is a hop of at least
  `TunnelMinMeters` (500 m) whose two ends are both within `TunnelEndMeters` (150 m) of a railway and whose implied speed is between
  5 and 350 km/h: all of it counts as near a railway, wherever its straight line runs. The low end is low because the hop holds the wait
  on the platform and a change of trains (the owner's ride into the centre on 9 December averaged 14.6 km/h, and was missed at 15).
- The share is the matched length over the path's length. Hops of no length are left out.
- Bus routes use the same rule without tunnels.
- For cutting a move into legs (§2.3), a hop is **on a railway** when it is a tunnel hop or at least half of its samples are near one.

### 2.2 What is known not to work (call)

- **A car on a road beside a railway**, closer than about 30 m for some ten minutes or more, is called a train for that stretch. A **bus
  on a street with tram tracks** for most of its ride is called a train too. The owner corrects these by hand (§5).
- **A car trip from one bus stop to another** along a bus route is called a bus, and a bus whose first or last fix is more than 50 m
  from its stop is called a drive.
- **A ride split by a stop of 5 minutes or more** (a long wait in a station) is two moves, as before.
- **A change between two rides of the same kind** with less than two minutes on foot (across a platform) is one ride.
- **A slow car** (nine tenths of its moving time below 25 km/h: a jam, a car park) is called a cycle.
- **A walk underground** with no fix for 500 m or more, between two points by a railway, can be called a train when it is next to a ride
  on one.
- **A ferry** is on wheels: a drive, or a cycle when it is slow.

### 2.3 Cutting a move into legs (call)

Every hop between two cleaned points of a move is one of three kinds: **on foot**, **on wheels** (a bicycle, a car, a bus) or **on a
railway**. Each kind has a cost for the hop, from what is known about it:

- **The phone's motion** at the end of the hop (Overland): walking or running speaks for on foot, driving or cycling for a vehicle.
  Speaking against a kind costs it 1.5. "Stationary", or nothing, says nothing.
- **The speed** of the hop, weighed by how long it took (in units of 10 s, at most 8): on foot is free up to `WalkMaxKmh` (7 km/h),
  costs 1 up to 12 km/h and 4 above; a vehicle costs 0.5 at a walking pace, 0.2 up to 12 km/h and nothing above. Standing (below
  1.5 km/h) is free on foot and all but free in a vehicle.
- **The railways** (§2.1): a hop off them costs the railway 0.75 (weighed by at most 3, so one stray fix does not end a ride); a hop on
  them faster than 12 km/h costs the road 0.25, and a tunnel hop costs the road 1.
- **Changing kind** between two hops costs 2 between on foot and a vehicle, and 8 from one kind of vehicle straight to the other.

The kinds of all the hops that cost least in all are found (the Viterbi algorithm), and each run of one kind is a leg. Then the legs that
are too short to be real are given back: a railway leg shorter than `TrainMinDistanceKm` is on wheels, a leg on foot of less than two
minutes between two rides of the same kind is part of the ride, a leg on foot at either end of the move that is shorter than
`StayRadiusMeters` (100 m: the steps out of a place or into one) is part of the ride next to it, and a leg on wheels of less than 150 m is
on foot. Two legs meet at a
point, which is the last of one and the first of the next; the first starts when the move starts and the last ends when it ends.

With no motion (the history before Overland sent it) the speed and the railways decide alone. The costs are fixed numbers, not
settings: they were set by hand against the owner's points, and a wrong one is a code change.

**Not done: a trained model.** The owner asked for a light model (a tree over each leg's speeds, stops and distances to the lines). The
legs and their measures are what it would read, but there is nothing to train it on yet: the owner has corrected 30 moves (13 trains,
7 drives, 5 flights, 5 walks, no bus and no cycle). The rules above are the hand-set version of it; see §8.

## 3. Where the railway and bus lines come from (call)

The lines come from OpenStreetMap through the public **Overpass API**, are fetched in the background, and are kept in the database. This
follows the owner's rule for place names: "Public OpenStreetMap services are fine, with results cached".

- **Tiles.** The world is cut into tiles of 0.1° by 0.1° (about 11 km by 6 km in Oslo). A tile is fetched once per kind and kept for good.
  Railways change slowly; an owner who wants fresh lines deletes the cached tiles (README).
- **Three kinds of tile.**
  - `busstop`: the nodes tagged `highway` = `bus_stop`, `public_transport` = `stop_position` with `bus` = `yes`, or `amenity` =
    `bus_station`. Each stop is kept as a line of one point.
  - `rail`: ways tagged `railway` = `rail`, `light_rail`, `subway`, `tram`, `narrow_gauge`, `monorail` or `funicular`, without
    `service` = `yard`, `siding`, `spur` or `crossover` and without `usage` = `industrial`, `military` or `test`.
  - `bus`: the ways that are members of relations tagged `route` = `bus`, `trolleybus` or `coach`.
- **Queries** (S, W, N, E are the tile's edges):

  ```
  [out:json][timeout:90];
  way["railway"~"^(rail|light_rail|subway|tram|narrow_gauge|monorail|funicular)$"]
     ["service"!~"^(yard|siding|spur|crossover)$"]["usage"!~"^(industrial|military|test)$"](S,W,N,E);
  out tags geom(S,W,N,E) qt;
  ```

  ```
  [out:json][timeout:90];
  rel["route"~"^(bus|trolleybus|coach)$"](S,W,N,E);
  way(r)(S,W,N,E);
  out skel geom(S,W,N,E) qt;
  ```
  ```
  [out:json][timeout:90];
  (node["highway"="bus_stop"](S,W,N,E);
   node["public_transport"="stop_position"]["bus"="yes"](S,W,N,E);
   node["amenity"="bus_station"](S,W,N,E););
  out skel qt;
  ```
- **Only what is needed is fetched.** A move asks for tiles only when the answer could change a mode: rail tiles (within 150 m of its
  samples) for a move with at least 1 km travelled faster than a walk, and for a flight that looks like ground travel; bus-stop tiles
  (within 75 m of the two ends) for each leg on wheels, once the railways are known; bus-route tiles (within 150 m of the leg's samples)
  for a leg whose ends are both at a stop, or one of 20 km or more whose stops are not known. When a tile arrives, the stretch of time of
  the moves that asked for it is rebuilt, so their modes follow without a full rebuild.
- **Politeness.** One request at a time, at least `Transit__MinInterval` (10 s) apart, with a `User-Agent` that names the operator
  (`Transit__UserAgent`, else `Nominatim__UserAgent`). A refusal (406, 429) or a failure (5xx, a timeout) backs the tile off (2ⁿ minutes,
  up to 24 h) and pauses all requests (1 minute, doubling up to an hour). A tile that failed 5 times is set aside and tried again once a day.
- **Privacy.** The Overpass server learns which tiles were asked for, that is where the owner travelled, to about 10 km. Nominatim
  already learns the places themselves. `Transit__Enabled=false` stops all requests; lines already cached are still used.
- **Order.** Tiles of the most recent travels are fetched first.
- **Determinism.** Processing reads only the cache, never the network. The same points and the same cache give the same timeline,
  whatever the order in which stretches are rebuilt.
- **First start after the update.** The detection rules change, so the whole timeline is rebuilt once (a few minutes). Short drives become
  buses at once. Trains appear over the following hours, as tiles arrive: a few hundred tiles for years of history in and around Oslo,
  at one every 10 s or so.

## 4. API

Mode values on the wire: `walk`, `cycle`, `drive`, `bus`, `train`, `flight` (and `null` for a move stored without one, as today).

- **Day** (`GET /api/day/{date}`): a move gains `modeEdited` (boolean, always present): true when the owner set its mode.
- **Range, trip, point detail:** unchanged apart from the new values.
- **Trip stats:** buses and trains are ground travel: `groundDistanceMeters` counts them and `flights` does not.
- **`PUT /api/moves/{id}/mode`** with `{"mode": "train"}` sets the mode of the stored move `id` (an id from the day, range or trip
  answer). It stores the edit over the move's time, replacing any edit that overlapped it, changes the stored move at once, and asks for
  the move's stretch to be rebuilt (so its line and distance follow a change to or from *flight*). Answers 200 with
  `{"id", "mode", "modeEdited": true}`. 404 when no stored move has that id (ids change on every rebuild: the client reloads the day),
  400 for a mode that is not one of the six.
- **`DELETE /api/moves/{id}/mode`** removes every edit that overlaps the move's time and asks for the stretch to be rebuilt, which brings
  back the detected mode. Answers 204; 404 as above.
- **Status** (`GET /api/status`) gains `transit`: `{"enabled", "tiles": {"cached", "waiting", "failed"}}`.

## 5. Changing a move's mode by hand (owner)

- **Web.** In the day view, every move row has a mode menu next to it, whose visible text is the move's mode. It lists the six modes
  with the current one checked and, when the owner set it, "As detected" to undo the choice. The row says "set by you" when the owner set
  the mode. The choice is saved at once, the day reloads, and a failure is said in the row with Retry.
- **Native app.** The move row in the day's rail has a context menu (a long press on the iPhone, a right click on the Mac) with a *Mode*
  menu listing the six modes, the current one checked, and *Use Detected Mode* when the owner set it. VoiceOver offers the same as actions.
- **Kept across rebuilds.** Edits are kept by time span, like removed points and trip edits, and survive every rebuild and a full
  rebuild after a change of settings.

## 6. How the modes look (call)

| Mode | Word | Colour (web, light and dark) | Colour (app) | Symbol (app) |
| --- | --- | --- | --- | --- |
| train | Train | `#AF52DE` (the mockup's train colour) | system purple | `train.side.front.car` |
| bus | Bus | `#A2845E` | system brown | `bus.fill` |

The other modes keep their colours. Routes of both draw solid, like drive. A colour that fails the web map's 3:1 contrast rule (P6-R4) is
darkened for the web only.

Both apps must survive a mode they do not know (a server newer than the app): the web shows "Move" in grey, and the native app treats
it as no mode. The native app already installed on the iPhone fails today on an unknown mode, so it is reinstalled with this release.

## 7. Settings

New `Detection__*` settings (changing any of them rebuilds the whole timeline, as for the others):

| Variable | Default | Meaning |
| --- | --- | --- |
| `Detection__TransitNearMeters` | `30` | A point this close to a railway or bus route is on it (widened to the point's accuracy, up to 75 m). |
| `Detection__TransitMinShare` | `0.8` | The share of a "flight" that must be on a railway for it to be a train, and of a long leg on wheels on a bus route while its stops are not known. |
| `Detection__TrainMinDistanceKm` | `1` | A train ride covers at least this much railway. |
| `Detection__TrainMaxKmh` | `350` | A "flight" whose hops are mostly slower than this, and that follows a railway, is a train. |
| `Detection__TunnelMinMeters` | `500` | A hop at least this long between two points near a railway counts as a ride through a tunnel. |
| `Detection__TunnelEndMeters` | `150` | How close to a railway both ends of a tunnel hop must be. |
| `Detection__BusMaxKm` | `20` | While its bus stops are not known, a leg on wheels shorter than this that is not a cycle is a bus. |

New `Transit__*` settings (changing them rebuilds nothing):

| Variable | Default | Meaning |
| --- | --- | --- |
| `Transit__Enabled` | `true` | Fetch railway and bus lines from Overpass. Off, the lines already cached are still used. |
| `Transit__OverpassUrl` | `https://overpass-api.de/api/interpreter` | The Overpass API to ask. |
| `Transit__UserAgent` | (`Nominatim__UserAgent`) | Required by Overpass; without it nothing is fetched. |
| `Transit__MinInterval` | `00:00:10` | The least time between two requests. |

## 8. Later

- A trained model in place of the hand-set rules of §2 and §2.3, once the owner has corrected a few hundred legs, buses and cycles
  among them (`mode_edit` holds the labels).
- Railway stations, to tell a car beside a railway from a train (not needed on the owner's history: no such case was found).
- Timetables (Entur), to name the line a ride was on.
- Ferries, and boats in general.
- Per-mode figures in trips and periods ("3 h by train").
- Refreshing cached tiles.
