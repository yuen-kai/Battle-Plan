- Soldier grenade: Push enemy out of cover
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=1 phase=Dodging
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: drafts in the open dodge window

Team 0 (BlueTeam) immortal=no
  [0] Soldier (catalog 4) cell=(8,3) hp=120/120 ability="Grenade" ready
      order: ability "Grenade" target=(8,6)
  [1] Sniper (catalog 3) cell=(6,2) hp=80/80 ability="Area Lock" ready
      order: hold

Team 1 (RedTeam) immortal=no
  [0] Soldier (catalog 4) cell=(7,6) hp=120/120 ability="Grenade" ready
      order: hold
      dive: (7,6) -> (6,6) -> (5,6)

walls (1, custom): (7,5)

- Commander before:
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Commander (catalog 0) cell=(9,1) hp=120/120 ability="Smoke Screen" ready
      order: hold
  [1] Soldier (catalog 4) cell=(8,1) hp=120/120 ability="Grenade" ready
      order: move (8,1) -> (8,2)

Team 1 (RedTeam) immortal=no
  [0] Blitz (catalog 10) cell=(5,5) hp=90/90 ability="Shatter Leap" ready
      order: hold
  [1] Sniper (catalog 3) cell=(10,6) hp=80/80 ability="Area Lock" ready
      order: hold

walls (14, Concourse Spine layout): (3,1) (7,1) (2,2) (3,2) (7,2) (9,2) (5,3) (5,4) (1,5) (3,5) (7,5) (8,5) (3,6) (7,6)

- Commander after: block fire from one side
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Commander (catalog 0) cell=(9,1) hp=120/120 ability="Smoke Screen" ready
      order: ability "Smoke Screen" target=(9,4)
  [1] Soldier (catalog 4) cell=(8,1) hp=120/120 ability="Grenade" ready
      order: move (8,1) -> (8,2)

Team 1 (RedTeam) immortal=no
  [0] Blitz (catalog 10) cell=(5,5) hp=90/90 ability="Shatter Leap" ready
      order: hold
  [1] Sniper (catalog 3) cell=(10,6) hp=80/80 ability="Area Lock" ready
      order: hold

walls (14, Concourse Spine layout): (3,1) (7,1) (2,2) (3,2) (7,2) (9,2) (5,3) (5,4) (1,5) (3,5) (7,5) (8,5) (3,6) (7,6)

- Pogo: flank
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Pogo Rider (catalog 1) cell=(8,2) hp=120/120 ability="Pogo" ready
      order: ability "Pogo" target=(9,7)
  [1] Commander (catalog 0) cell=(9,2) hp=120/120 ability="Smoke Screen" ready
      order: hold

Team 1 (RedTeam) immortal=no
  [0] Sentinel (catalog 5) cell=(9,5) hp=140/140 ability="Shield Wall" ready
      order: ability "Shield Wall" direction=(0,-1) anchor=(9,4)

walls: none

- Ramrod
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Ramrod (catalog 2) cell=(6,2) hp=160/160 ability="Ram Charge" ready
      order: ability "Ram Charge" direction=(0,1) anchor=(6,3)

Team 1 (RedTeam) immortal=no
  [0] Soldier (catalog 4) cell=(6,5) hp=120/120 ability="Grenade" ready
      order: hold

walls: none

- Sniper basic: open area control
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Sniper (catalog 3) cell=(5,1) hp=80/80 ability="Area Lock" ready
      order: hold

Team 1 (RedTeam) immortal=no
  [0] Soldier (catalog 4) cell=(3,6) hp=120/120 ability="Grenade" ready
      order: move (3,6) -> (4,6) -> (5,6) -> (6,6)

walls (8, custom): (0,2) (3,2) (7,2) (10,2) (0,5) (3,5) (7,5) (10,5)

- Sniper no ability: enemy reinforcements
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Sniper (catalog 3) cell=(6,0) hp=80/80 ability="Area Lock" ready
      order: hold
  [1] Soldier (catalog 4) cell=(8,2) hp=120/120 ability="Grenade" ready
      order: hold

Team 1 (RedTeam) immortal=no
  [0] Soldier (catalog 4) cell=(5,4) hp=120/120 ability="Grenade" ready
      order: move (5,4) -> (6,4) -> (7,4)
  [1] Soldier (catalog 4) cell=(10,4) hp=120/120 ability="Grenade" ready
      order: hold

walls (10, Concourse Compact layout): (5,1) (0,2) (3,2) (7,2) (10,2) (0,5) (3,5) (7,5) (10,5) (5,6)

- Sniper ability: prevents enemy reinforcments
=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Sniper (catalog 3) cell=(6,0) hp=80/80 ability="Area Lock" ready
      order: ability "Area Lock" target=(6,1)
  [1] Soldier (catalog 4) cell=(8,2) hp=120/120 ability="Grenade" ready
      order: hold

Team 1 (RedTeam) immortal=no
  [0] Soldier (catalog 4) cell=(5,4) hp=120/120 ability="Grenade" ready
      order: move (5,4) -> (6,4) -> (7,4)
  [1] Soldier (catalog 4) cell=(10,4) hp=120/120 ability="Grenade" ready
      order: hold

walls (10, Concourse Compact layout): (5,1) (0,2) (3,2) (7,2) (10,2) (0,5) (3,5) (7,5) (10,5) (5,6)
