# Bot navigation generator

Extracts the navigation data the gameplay server's bots use, so a host never needs
the client's stage files.

```sh
dotnet run -c Release --project tools/stage-navigation -- \
  "/Users/miguel/Documents/Metal Gear Online 2/game/stage" \
  .gametools/Haven/dictionary.txt \
  src/GameplayServer/Bots/Data
```

Further arguments name the stages to build (`n007a sm_dd`); with none, every stage
directory holding a GEOM is built. A directory whose GEOM is named after another
stage (`sm_dd/n021a.geom`, `sm_ll/n019a.geom`) is read from that file and written
under the directory's name.

It writes one `<stage>.botnav` per stage (`BotNavigationFileUtils`, GZip around
little-endian arrays) holding:

* the stage's box and the placements of each mode's spawn family, resolved
  through Haven's `dictionary.txt` (`PRP_RES_TEAM_DEATHMATCH_A01`…,
  `PRP_HOMEGATE_*`, `PRP_TEAM_SNEAKING_*`, …), with the `PRP_MINI_*` minimap twins
  dropped;
* **a walk grid** of 250-unit columns: the floor levels a standing body fits on,
  cut from the triangles flagged as colliding with bodies (`0x10`), with a link per
  direction to the level of each neighbouring column a body can step to, and only
  the ground a placement stands on kept. Levels inside a placed object (a door, a
  crate) are kept and flagged;
* **its hops**: the ledges, low walls and drops between levels no step joins
  (`StageHopBuilderUtils`), each one way;
* **a sight grid** of 200-unit columns: the vertical spans the triangles that stop
  bullets (`0x40`, less `0x8000` pass-through) fill in each column.

No triangle of a stage is written; both grids are summaries of its collision.

The files are embedded into `Mgo2Server.GameplayServer` as `botnav/<stage>`
(`src/GameplayServer/Mgo2Server.GameplayServer.csproj`). Run the generator again
and rebuild when a stage's data is wanted.

The GEOM readers are in `Stage/`: `StageGeomFileUtils` reads the header, groups and
props tree (placements), and `StageCollisionFileUtils` the collision blocks of the
groups and placed references. The layout is Haven's (`Formats/Geo`), with one
correction: in these little-endian files a primitive's packed word has its type in
the low byte and its count in the high byte, the reverse of the order Haven names
the bytes in.
