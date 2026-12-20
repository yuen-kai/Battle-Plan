Battling

- "Move your soldier to join the fight!"

=== Battle Plan sandbox round ===
mode=Elimination fog=off round=1 phase=Idle
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Commander (catalog 0) cell=(8,1) hp=120/120 ability="Smoke Screen" ready
      order: hold
  [1] Soldier (catalog 4) cell=(7,1) hp=120/120 ability="Grenade" ready
      order: move (7,1) -> (6,1) -> (6,2) -> (6,3)

Team 1 (RedTeam) immortal=no
  [0] Commander (catalog 0) cell=(8,4) hp=120/120 ability="Smoke Screen" ready
      order: hold

walls (10, Concourse Compact layout): (5,1) (0,2) (3,2) (7,2) (10,2) (0,5) (3,5) (7,5) (10,5) (5,6)

- Pauses right before soldier fires: "Units shoot automatically"

------

Using Abilities

"Use abilities to force enemies into bad positions"

Grenade scenario in unit preview

----

Dodging Abilities

"Dodge the ability!"

=== Battle Plan sandbox round ===
mode=Elimination fog=off round=2 phase=Planning
grid=11x8, cells are (column,row)
orders: round 1 committed orders; dives: applied in round 1, each replacing its unit's order; units are as they stood before round 1 executed

Team 0 (BlueTeam) immortal=no
  [0] Soldier (catalog 4) cell=(9,1) hp=120/120 ability="Grenade" ready
      order: hold
      dive: (9,1) -> (8,1) -> (7,1)

Team 1 (RedTeam) immortal=no
  [0] Soldier (catalog 4) cell=(9,5) hp=120/120 ability="Grenade" ready
      order: ability "Grenade" target=(9,1)

walls (10, Concourse Compact layout): (5,1) (0,2) (3,2) (7,2) (10,2) (0,5) (3,5) (7,5) (10,5) (5,6)
