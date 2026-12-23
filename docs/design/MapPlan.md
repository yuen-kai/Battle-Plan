# Maps

The four 11x8 boards share the same deployment and central hill rectangle. Bot battles draw
Spine 40%, Compact 10%, Runway 25% and Switchback 25%. The lobby lists all four.
Concourse Compact stays the fallback and default.

# Map: Concourse Compact

`MapId.ConcourseCompact`, `MapCatalog.ConcourseCompact`. It is the centre 11x8 of the earlier 15x10
Concourse, with the walls that stood on the two back ranks removed.

## Layout

11 columns x 8 rows, 10 walls. Top row first, as authored in `MapCatalog` (the last string is row 0):

```
...........
.....#.....
#..#...#..#
...........
...........
#..#...#..#
.....#.....
...........
```

- **Symmetry:** 180° point symmetry, `(x, y)` is a wall exactly when `(10 - x, 7 - y)` is. The two team
  cameras sit 180° apart, so each side sees the same board.
- **Hill:** King of the Hill uses the central 3x4 block, columns 4-6 x rows 2-5 (12 cells). No hill
  cell is a wall.
- **Deployment:** the host's four units start on row 0 at columns 2, 4, 6 and 8; the opponent's are
  mirrored on row 7 at columns 8, 6, 4 and 2.

# Map: Concourse Spine

`MapId.ConcourseSpine`, `MapCatalog.ConcourseSpine`. 11 columns x 8 rows, 14 walls:

```
...........
...#...#...
.#.#...##..
.....#.....
.....#.....
..##...#.#.
...#...#...
...........
```

- **Symmetry:** 180° point symmetry, like Concourse Compact.
- **Hill:** the same central 3x4 block, columns 4-6 x rows 2-5, split by a two-wall spine at (5, 3) and
  (5, 4), leaving 10 hill cells. `MapDefinition` drops any walled cell from the hill it is given.
- **Deployment:** the same back-rank columns 2, 4, 6 and 8.

# Map: Runway

The centre column runs the length of the board. Sniper and Farsight can watch the crossing while Ramrod threatens a straight charge. Commander can screen the crossing, or Pogo Rider can jump a bunker to reach the outside lane.

```
...........
....#.#....
..#.....#..
..##.......
.......##..
..#.....#..
....#.#....
...........
```

# Map: Switchback

The two gates enter the hill from opposite sides. Sentinel can hold one entrance while Grenade and Overcharge punish crews stacked around a corner. Breach can cut straight through the long wall, and Blitz can leap past it.

```
...........
..#.....#..
...###...#.
.#.....##..
..##.....#.
.#...###...
..#.....#..
...........
```

## Invariants

`MapCatalogEditModeTests` runs once per catalog entry and checks: point symmetry, a single connected open
region, no spawn or hill cell on a wall, deployment mirrored slot for slot, every spawn within
four rounds of the hill, and unique, resolvable ids.
