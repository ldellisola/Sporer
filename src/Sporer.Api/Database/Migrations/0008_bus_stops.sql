-- Legs and bus stops (transit spec sections 2.3 and 3). A third kind of tile holds the bus stops of OpenStreetMap, each stop a line of one
-- point, fetched and kept like the railway and bus-route tiles. Nothing else changes: a move that is cut into legs is stored as several
-- segments of kind 'move', and an owner's mode (mode_edit) applies to each leg it covers more than half of.

-- 0007 left the check of the kind without a name of its own, so Postgres called it transit_tile_kind_check; it is dropped and added again
-- under that name with the new kind, which leaves it the same however often this runs.
alter table transit_tile drop constraint if exists transit_tile_kind_check;
alter table transit_tile add constraint transit_tile_kind_check check (kind in ('rail','bus','busstop'));
