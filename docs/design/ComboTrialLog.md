# Combo trial observations

See [setup and findings](ComboPlaytest.md) for the order sets. Each trial starts at zero within its group. These are observations from the Unity sandbox. Times use simulated seconds.

- Each r1 or r2 line lists end cells and HP as x,y:HP in roster order, Blue then Red. A dead unit’s last cell may still be shown.
- Red lines give the bot’s submitted moves (M) and abilities (A). A later dive can override an order. A dive line without names can mean a declined or manually scripted response. In group D, trials 3 and 4 use manual dives.
- Ready checks the scripted pair against its designated target before submitting the variant. It checks basic geometry, not future occupancy, smoke or successful execution. Unavailable means a participant was already out. Aim is the second ability’s candidate cell even in hold controls. C11 moves the first aim instead.
- Big lists replay damage events as unit index-damage@time, matching the roster order from 0 to 7. The recording thresholds are 40 in A, 30 in B, 20 in C and all hits in D. Damage is capped at remaining HP and has no weapon attribution. Beam denotes a laser impact cue in C and D.

## A. Central push and back-rank target

```text
trial A0
r1 2,3:90 4,3:120 6,2:30 8,3:30 8,4:112 6,4:70 4,4:56 2,4:38 big 5-50@4.31 0-50@5.41
ready True target (4, 4) aim (3, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
r2 2,3:90 4,3:104 6,2:20 8,3:0 8,4:88 6,4:70 4,4:0 2,7:0 big
trial A1
r1 2,3:90 4,3:120 6,2:30 8,3:30 8,4:112 6,4:70 4,4:40 2,4:38 big 5-50@4.23 0-50@5.44
ready True target (4, 4) aim (3, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
dive
r2 2,3:90 4,6:112 6,2:10 8,3:0 8,4:88 6,4:70 3,4:0 2,7:0 big
trial A2
r1 2,3:90 4,3:120 6,2:30 8,3:30 8,4:112 6,4:70 4,4:40 2,4:38 big 5-50@4.27 0-50@5.44
ready True target (4, 4) aim (3, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
dive Commander(4, 6) Sniper(1, 3)
r2 2,3:90 4,6:120 6,2:0 8,3:0 8,4:88 6,4:70 3,6:0 1,3:10 big
trial A3
r1 2,3:90 4,3:120 6,2:30 8,3:38 8,4:112 6,4:70 4,4:40 2,4:38 big 5-50@4.23 0-50@5.44
ready True target (4, 4) aim (3, 4)
red Rush RamrodM(7, 3) SoldierM(5, 4) SniperM(2, 7) CommanderA(6, 4)
r2 2,3:40 4,6:112 6,2:30 8,3:0 7,3:14 5,4:70 3,4:0 2,7:0 big 4-50@5.39
trial A4
r1 2,3:90 4,3:70 6,2:70 8,3:30 8,4:112 6,4:70 4,4:76 2,4:38 big 0-50@5.41
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
r2 2,3:90 4,3:0 6,2:60 8,3:0 8,4:88 6,4:50 4,4:0 2,7:0 big
trial A5
r1 2,3:90 4,3:70 6,2:70 8,3:30 8,4:112 6,4:70 4,4:76 2,4:38 big 0-50@5.44
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
dive
r2 2,3:90 4,3:54 6,2:60 8,3:0 8,4:88 6,4:0 4,4:0 2,5:0 big 6-70@0.56 5-70@0.56
trial A6
r1 2,3:90 4,3:70 6,2:70 8,3:30 8,4:112 6,4:70 4,4:76 2,4:38 big 0-50@5.41
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
dive Soldier(6, 6) Commander(4, 6) Sniper(0, 4)
r2 2,3:90 4,3:70 6,2:70 8,3:0 8,4:88 6,6:20 4,6:6 0,4:10 big 6-70@0.55
trial A7
r1 2,3:90 4,3:70 6,2:70 8,3:38 8,4:112 6,4:70 4,4:76 2,4:38 big 0-50@5.39
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(2, 7) CommanderA(6, 4)
dive Soldier(6, 6) Commander(4, 6) Sniper(0, 4)
r2 2,3:90 4,3:70 6,2:70 8,3:0 8,4:88 6,6:20 4,6:6 0,4:10 big 6-70@0.53
trial A8
r1 2,3:90 4,3:80 6,2:40 8,3:54 8,4:112 6,4:120 4,4:70 2,4:38 big 0-50@5.45
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(7, 3) SoldierM(5, 4) SniperM(2, 7) CommanderA(6, 4)
r2 2,3:90 4,3:0 6,2:40 8,3:0 7,3:34 5,4:110 4,4:0 2,7:0 big
trial A9
r1 2,3:90 4,3:80 6,2:40 8,3:54 8,4:112 6,4:120 4,4:70 2,4:38 big 0-50@5.4
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(7, 3) SoldierM(5, 4) SniperM(2, 7) CommanderA(6, 4)
dive
r2 2,3:90 4,3:18 4,4:40 8,3:0 7,3:64 5,4:0 4,4:0 2,7:0 big 5-80@1.08 6-40@1.08
trial A10
r1 2,3:90 4,3:80 6,2:40 8,3:46 8,4:112 6,4:120 4,4:70 2,4:38 big 0-50@5.43
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(7, 3) SoldierM(5, 4) SniperM(2, 7) CommanderA(6, 4)
dive Soldier(7, 3) Commander(4, 6) Sniper(0, 4)
r2 2,3:90 4,3:80 4,4:0 8,3:0 7,3:32 7,4:120 4,6:0 0,4:0 big
trial A11
r1 2,3:90 4,3:80 6,2:40 8,3:54 8,4:112 6,4:120 4,4:70 2,4:38 big 0-50@5.41
ready True target (4, 4) aim (4, 4)
red Rush RamrodM(7, 3) SoldierM(5, 4) SniperM(2, 7) CommanderA(6, 4)
dive Soldier(7, 3) Commander(4, 6) Sniper(0, 4)
r2 2,3:90 4,3:80 6,2:40 8,3:0 7,3:44 7,4:120 4,6:20 0,4:10 big
trial A12
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive
r1 2,3:0 4,3:120 6,2:22 8,3:70 9,5:112 6,4:38 4,7:120 2,7:38 big 0-130@0.87 5-50@4.75
ready False target (4, 7) aim (4, 7)
red Rush RamrodM(7, 4) SoldierA(6, 2) SniperM(2, 4) CommanderM(6, 6)
dive
r2 2,3:0 4,3:20 6,2:0 8,3:30 7,4:64 6,4:0 6,6:120 2,4:38 big 1-50@6.53
trial A13
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive
r1 2,3:0 4,3:70 6,2:70 8,3:86 9,5:148 6,4:26 4,7:120 2,7:52 big 0-130@0.91
ready False target (4, 7) aim (4, 7)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(5, 4)
r2 2,3:0 4,3:54 6,2:50 8,3:4 8,4:100 6,4:0 4,7:120 1,6:52 big
trial A14
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive
r1 2,3:0 4,3:80 6,2:40 8,3:78 9,5:136 6,4:70 4,7:120 2,7:45 big 0-130@0.88
ready False target (4, 7) aim (4, 7)
red Rush RamrodM(7, 4) SoldierA(6, 2) SniperM(2, 4) CommanderM(6, 6)
dive
r2 2,3:0 4,3:0 6,2:0 8,3:46 7,4:38 6,4:0 6,6:120 2,4:45 big
trial A15
red Anchor RamrodM(8, 4) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive
r1 2,3:0 4,3:128 6,2:30 8,3:30 8,4:112 6,4:46 4,7:120 2,7:52 big 0-130@0.87 5-50@4.22
ready False target (4, 7) aim (4, 7)
red Anchor RamrodM(8, 4) SoldierM(5, 3) SniperM(1, 6) CommanderA(6, 5)
r2 2,3:0 4,3:28 6,2:30 8,3:0 8,4:88 5,3:0 4,7:120 1,6:52 big 1-50@4.57
trial A16
red Anchor RamrodM(8, 4) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive
r1 2,3:0 4,3:70 6,2:70 8,3:62 8,4:112 6,4:26 4,7:120 2,7:38 big 0-130@0.88
ready False target (4, 7) aim (4, 7)
red Anchor RamrodM(8, 4) SoldierM(7, 3) SniperM(1, 6) CommanderA(6, 5)
r2 2,3:0 4,3:0 6,2:30 8,3:0 8,4:78 7,3:5 4,7:87 1,6:38 big
trial A17
red Anchor RamrodM(8, 4) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive
r1 2,3:0 4,3:80 6,2:40 8,3:46 8,4:112 6,4:50 4,7:120 2,7:38 big 0-130@0.93
ready False target (4, 7) aim (4, 7)
red Anchor RamrodM(6, 3) SoldierM(6, 5) SniperM(2, 4) CommanderA(6, 5)
r2 2,3:0 4,3:0 6,2:0 8,3:46 6,3:54 6,5:30 4,7:90 2,4:38 big
done
```

## B. Forward Soldier

```text
trial B0
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,3:86 9,5:112 6,4:0 4,7:120 2,7:80 big 5-40@6.65
unavailable
red Rush RamrodA(8, 4) SniperM(1, 5) CommanderM(4, 5)
r2 3,1:140 4,3:0 6,3:46 8,3:86 6,2:9 6,4:0 4,5:46 1,5:80 big 6-50@3.27
trial B1
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,3:78 9,5:112 6,4:6 4,7:120 2,7:80 big 5-50@6.75
ready True target (6, 4) aim (5, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(4, 3)
dive Soldier(7, 3)
r2 3,1:140 4,3:32 6,6:110 8,3:22 8,4:64 5,4:0 4,7:120 1,6:80 big
trial B2
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,3:78 9,5:112 6,4:0 4,7:120 2,7:80 big 5-48@7.6
unavailable
red Rush RamrodA(8, 4) SniperM(1, 5) CommanderM(4, 5)
r2 3,1:140 4,3:0 6,3:46 8,3:78 6,2:5 6,4:0 4,5:10 1,5:80 big 6-50@2.39
trial B3
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:120 8,3:92 9,5:124 6,4:46 4,7:120 2,7:80 big 5-38@6.75
ready True target (6, 4) aim (5, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(4, 3)
r2 3,1:140 4,3:44 6,3:80 8,3:44 8,4:88 6,4:0 4,7:120 1,6:80 big
trial B4
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:120 8,3:86 9,5:124 6,4:28 4,7:120 2,7:80 big 5-38@5.92
ready True target (6, 4) aim (5, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(4, 3)
dive Soldier(7, 3)
r2 3,1:140 4,3:44 6,6:120 8,3:44 8,4:88 5,4:0 4,7:120 1,6:80 big
trial B5
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,3:86 9,5:112 6,4:26 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 4) SoldierM(5, 2) SniperM(4, 6) CommanderA(6, 5)
r2 3,1:140 4,3:0 6,3:20 8,3:86 7,4:0 5,4:0 4,7:110 4,6:20 big
trial B6
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,3:86 9,5:124 6,4:26 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 4) SoldierM(5, 2) SniperM(4, 6) CommanderA(6, 5)
dive Soldier(6, 6)
r2 3,1:140 4,3:0 6,3:20 8,3:86 7,4:32 6,6:0 4,7:80 4,6:80 big
trial B7
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,3:78 9,5:124 6,4:0 4,7:120 2,7:80 big
unavailable
red Rush RamrodA(8, 4) SniperM(2, 4) CommanderM(4, 4)
r2 3,1:140 4,3:14 6,3:4 8,3:78 6,2:61 6,4:0 4,4:0 2,4:56 big 1-50@7.82
trial B8
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:90 6,3:70 8,3:92 9,5:133 6,4:23 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 4) SoldierM(5, 2) SniperM(4, 6) CommanderA(6, 5)
r2 3,1:140 4,3:10 6,3:46 8,3:92 7,4:37 5,4:0 4,7:104 4,6:80 big 1-38@7.64
trial B9
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:90 6,3:70 8,3:80 9,5:133 6,4:48 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 4) SoldierM(5, 2) SniperM(4, 6) CommanderA(6, 5)
dive Soldier(6, 6)
r2 3,1:140 4,3:0 6,3:28 8,3:80 7,4:29 6,6:0 4,7:88 4,6:80 big 5-48@0.58
trial B10
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,3:94 9,5:124 6,4:19 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(6, 5)
r2 3,1:140 4,3:0 6,3:50 8,3:22 8,4:78 6,4:0 4,7:120 1,6:80 big
trial B11
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,3:78 9,5:124 6,4:30 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(6, 5)
dive Soldier(6, 6)
r2 3,1:140 6,4:50 6,3:70 8,3:22 8,4:76 6,6:20 4,7:120 1,6:80 big
trial B12
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,3:86 9,5:124 6,4:22 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 6)
red Rush RamrodM(8, 4) SoldierM(6, 4) SniperM(1, 6) CommanderA(6, 5)
dive Soldier(4, 4) Commander(3, 7)
r2 3,1:140 6,6:50 6,3:30 8,3:30 8,4:76 4,4:0 3,7:120 1,6:80 big
trial B13
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:60 6,3:80 8,3:86 9,5:133 6,4:56 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 4) SoldierA(6, 3) SniperM(1, 5) CommanderM(6, 6)
dive
r2 3,1:140 4,3:0 6,3:0 8,3:22 8,4:61 6,4:0 6,6:120 1,5:80 big 2-56@1.09 1-30@6.67
trial B14
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:60 6,3:80 8,3:98 9,5:133 6,4:44 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 4) SoldierA(6, 3) SniperM(1, 5) CommanderM(6, 6)
dive Soldier(6, 6)
r2 3,1:140 6,4:0 6,3:72 8,3:50 8,4:0 6,6:4 6,7:120 1,5:80 big
done
```

## C. Smoke

```text
trial C0
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,0:120 9,5:120 6,4:0 4,7:120 2,7:80 big 5-40@6.52
unavailable
red Rush RamrodA(8, 4) SniperM(1, 5) CommanderM(4, 5)
r2 3,1:140 4,3:0 6,3:30 8,0:120 6,2:0 6,4:0 4,5:70 1,5:80 big 6-50@2.36
trial C1
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,0:120 9,5:160 6,4:0 4,7:120 2,7:80 big 5-40@6.66
unavailable
red Rush RamrodA(8, 4) SniperM(1, 5) CommanderM(5, 5)
r2 3,1:140 4,3:0 6,3:38 8,0:120 6,2:64 6,4:0 5,5:70 1,5:80 big 6-50@3.34
trial C2
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,0:120 9,5:160 6,4:0 4,7:120 2,7:80 big 5-48@6.58
unavailable
red Rush RamrodA(8, 4) SniperM(1, 5) CommanderM(5, 5)
r2 3,1:140 4,3:0 6,3:46 8,0:120 6,2:48 6,4:0 5,5:70 1,5:80 big 6-50@3.34
trial C3
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:40 6,3:110 8,0:120 9,5:160 6,4:0 4,7:120 2,7:80 big 5-48@6.76
unavailable
red Rush RamrodA(8, 4) SniperM(1, 5) CommanderM(5, 5)
r2 3,1:140 4,3:0 6,3:38 8,0:120 6,2:64 6,4:0 5,5:70 1,5:80 big 6-50@3.3
trial C4
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,0:120 9,5:120 6,4:26 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 3) SoldierM(5, 4) SniperM(4, 6) CommanderA(4, 3)
dive Soldier(6, 6)
r2 3,1:140 4,3:72 6,3:28 8,0:120 8,3:36 6,6:0 4,7:120 4,6:80 big 5-26@0.56
trial C5
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,0:120 9,5:160 6,4:26 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 3) SoldierM(5, 4) SniperM(4, 6) CommanderA(4, 3)
r2 3,1:140 4,3:72 6,3:60 8,0:120 8,3:160 5,4:0 4,7:120 4,6:80 big
trial C6
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,0:120 9,5:160 6,4:26 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(8, 3) SoldierM(5, 4) SniperM(4, 6) CommanderA(4, 3)
dive Soldier(6, 6)
r2 3,1:140 4,3:72 6,3:60 8,0:120 8,3:160 6,6:0 4,7:120 4,6:80 big 5-26@0.64
trial C7
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:80 6,3:60 8,0:120 9,5:160 6,4:26 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 5)
red Rush RamrodM(8, 3) SoldierM(5, 4) SniperM(4, 6) CommanderA(4, 3)
dive Soldier(6, 6) Commander(3, 7)
r2 3,1:140 4,3:30 6,3:60 8,0:120 8,3:160 6,6:0 3,7:120 4,6:50 big 5-26@0.63 1-50@7.82
trial C8
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,0:120 9,5:120 6,4:50 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 6) SoldierA(6, 3) SniperM(1, 5) CommanderM(6, 7)
dive Soldier(6, 6)
r2 3,1:140 6,4:10 6,3:70 8,0:120 7,6:120 6,6:0 6,7:70 1,5:80 big
trial C9
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,0:120 9,5:160 6,4:50 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 6) SoldierA(6, 3) SniperM(1, 5) CommanderM(6, 7)
dive
r2 3,1:140 4,3:0 6,3:0 8,0:120 7,6:160 6,4:0 6,7:120 1,5:80 big 2-50@1.12 1-50@6.62
trial C10
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,0:120 9,5:160 6,4:50 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 6) SoldierA(6, 3) SniperM(1, 5) CommanderM(6, 7)
dive Soldier(6, 6)
r2 3,1:140 6,4:0 6,3:44 8,0:120 7,6:160 6,6:20 6,7:120 1,5:80 big
trial C11
red Rush RamrodM(9, 5) SoldierM(6, 4) SniperA(2, 0) CommanderM(4, 7)
dive blue
r1 3,1:140 4,3:50 6,3:70 8,0:120 9,5:160 6,4:60 4,7:120 2,7:80 big
ready True target (6, 4) aim (6, 4)
red Rush RamrodM(7, 6) SoldierA(6, 3) SniperM(1, 5) CommanderM(6, 7)
dive Soldier(8, 4) Commander(3, 7)
r2 3,1:140 6,4:42 6,3:70 8,0:120 7,6:160 8,4:60 3,7:120 1,5:80 big
done
```

## D. Hill trap

```text
trial D0
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:70 2,7:140 big 1-8@4.58 1-8@4.91 1-8@5.23 1-8@5.56 1-8@6.56 6-50@6.56
r2 2,3:38 4,2:40 6,0:140 8,0:160 8,7:160 6,7:120 5,5:0 2,7:140 big 6-10@1.01 1-8@1.01 0-7@1.29 6-10@1.33 1-8@1.33 0-7@1.57 6-10@1.65 1-8@1.65 0-7@1.85 6-10@1.98 1-8@1.98 0-7@2.13 6-10@2.29 1-8@2.29 6-20@2.29 0-7@3.29 0-7@3.29
trial D1
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:70 2,7:140 big 1-8@4.59 1-8@4.92 1-8@5.24 1-8@5.56 1-8@6.56 6-50@6.56
dive Soldier(7, 7) Commander(5, 3)
r2 2,3:38 4,2:80 6,0:140 8,0:160 8,7:160 7,7:120 5,3:0 2,7:140 big 6-10@0.9 6-10@1.24 0-7@1.34 0-7@1.55 6-10@1.63 0-7@1.81 6-10@1.93 0-7@2.1 0-7@3.19 0-7@3.19 6-30@3.19
trial D2
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:70 2,7:140 big 1-8@4.58 1-8@4.9 1-8@5.22 1-8@5.53 1-8@6.57 6-50@6.57
dive Soldier(7, 7) Commander(6, 6)
r2 2,3:38 4,2:80 6,0:140 8,0:160 8,7:160 7,7:110 6,6:0 2,7:140 big 6-70@1.07 0-7@1.28 0-7@1.55 0-7@1.78 0-7@2.07 5-10@3.24 0-7@3.24 0-7@3.24
trial D3
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:70 2,7:140 big 1-8@4.61 1-8@4.94 1-8@5.25 1-8@5.58 1-8@6.58 6-50@6.58
dive
r2 2,3:38 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,3:0 2,7:140 big beam 6-70@0.79 0-7@1.27 0-7@1.58 0-7@1.84 0-7@2.13 0-7@3.23 0-7@3.23
trial D4
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 4,5:70 2,7:140 big 6-10@3.28 1-8@3.28 6-10@4.19 1-8@4.19 6-10@4.5 1-8@4.5 6-10@4.82 1-8@4.82 6-10@5.13 1-8@5.17
dive
r2 2,3:38 4,2:80 6,0:140 8,0:160 8,7:160 6,7:110 6,5:40 2,7:140 big 0-7@1.3 0-7@1.55 0-7@1.8 6-10@1.84 0-7@2.08 5-10@2.15 6-10@2.15 0-7@3.24 6-10@3.24 0-7@3.24
trial D5
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:60 2,7:140 big 6-10@3.26 1-8@4.55 1-8@4.83 1-8@5.15 1-8@5.47 1-8@6.55 6-50@6.55
dive
r2 2,3:38 4,2:48 6,0:140 8,0:160 8,7:160 6,7:120 5,5:0 2,7:140 big 1-8@1 6-10@1.05 6-50@1.05 0-7@1.31 1-8@1.31 0-7@1.56 1-8@1.63 0-7@1.82 1-8@1.97 0-7@2.11 0-7@3.25 0-7@3.25
trial D6
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:60 2,7:140 big 6-10@3.26 1-8@4.56 1-8@4.89 1-8@5.21 1-8@5.53 1-8@6.53 6-50@6.53
dive
r2 2,3:38 4,2:64 6,0:140 8,0:160 8,7:160 6,7:120 5,5:0 2,7:140 big 6-10@1.05 1-8@1.05 6-50@1.11 0-7@1.28 1-8@1.35 0-7@1.57 0-7@1.79 0-7@2.06 0-7@3.22 0-7@3.22
trial D7
r1 2,3:80 4,2:80 6,0:140 8,0:160 8,7:160 6,7:120 5,5:60 2,7:140 big 6-10@3.3 1-8@4.56 1-8@4.87 1-8@5.17 1-8@5.5 1-8@6.55 6-50@6.55
r2 2,3:38 4,2:40 6,0:140 8,0:160 8,7:160 6,7:120 5,5:10 2,7:140 big 6-10@0.99 1-8@0.99 0-7@1.3 6-10@1.3 1-8@1.3 0-7@1.56 6-10@1.6 1-8@1.6 0-7@1.83 6-10@1.9 1-8@1.9 0-7@2.09 6-10@2.21 1-8@2.21 0-7@3.24 0-7@3.24
done
```
