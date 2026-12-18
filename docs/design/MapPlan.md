# Map: Concourse Compact

The game ships one board, **Concourse Compact** (`MapId.ConcourseCompact`,
`MapCatalog.ConcourseCompact`). It is the centre 11x8 of the earlier 15x10 Concourse, with the walls
that stood on the two back ranks removed. The lobby's map picker still lists the catalog, so another
board is one more `MapCatalog` entry.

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

## Invariants

`MapCatalogEditModeTests` checks every catalog entry: point symmetry, a single connected open
region, no spawn or hill cell on a wall, deployment mirrored slot for slot, every spawn within
four rounds of the hill, and unique, resolvable ids.
