# Sporer v1.7.0

## New

- **A journey is cut into its legs.** A move between two stays used to have one mode, so a walk to the metro, the ride and the walk from it were
  one "bus", "walk" or "train" of the whole distance. Now each stretch is its own move in the day: walk, train, walk.
  - Each step between two points is judged by what the phone said (walking, or in a vehicle), by its speed, and by whether it runs along a
    railway. One odd point does not cut a leg, and a "walk" of under two minutes in the middle of a ride (a stop, a jam) is part of the ride.
  - A long step with no points between two points by a railway is a ride through a tunnel, the wait on the platform included (from 5 km/h;
    it was 15, which missed rides with a long wait).
- **A bus goes from a bus stop to a bus stop.** A ride on wheels is a bus when it starts and ends at a bus stop of OpenStreetMap (within 50 m)
  and follows a bus route for 60 % of its way. Otherwise it is a cycle when it is slow, and a drive when it is not: a short car trip is no
  longer a bus.
- **A slow ride is a cycle whatever the phone says.** The phone says "driving" on an electric scooter and on a steady bicycle; nine tenths of
  the moving time below 25 km/h makes it a cycle. A scooter shows as Cycle.

## Known not to work

- A car on a road right beside a railway for ten minutes or more is a train for that stretch, and a bus on a street with tram tracks too.
- A car trip from one bus stop to another along a bus route is a bus. A slow car (a jam, a car park) is a cycle.
- A change between two rides of the same kind with less than two minutes on foot is one ride.
- Set the mode by hand where it is wrong: every correction is also what a trained model would later learn from (there are 30 so far, too
  few to train one).

## Upgrading

- One migration, `0008_bus_stops.sql`: `transit_tile` may hold a third kind, `busstop`. Nothing to configure.
- **The first start rebuilds the whole timeline once** (the algorithm version is 4). Journeys come apart into their legs and metro rides become
  trains at once: the railways are already kept.
- **Bus stops are fetched in the background**, a tile at a time, only around the two ends of each ride. Until a ride's tiles arrive it is a bus
  when it is shorter than 20 km, as before; then it stays a bus or becomes a drive. `transit.tiles.waiting` in `/api/status` counts down.
  With `Transit__Enabled=false` nothing is fetched and the old rule stays.
- **Modes you set are kept.** One set on a whole journey applies to every leg of it, so it stays one move. One set from now on applies to
  the leg it is set on.
- The API is unchanged: a day has more moves in it. The web app and the native app need no update.
