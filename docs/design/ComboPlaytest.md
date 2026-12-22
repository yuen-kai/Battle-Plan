# Does a setup earn its second ability?

**The best play we found was to cover the only escape from a grenade. The biggest obstacle was that ordinary shooting often got the same kill.** A pair should earn something for coordinating two cooldowns, such as preventing return fire, taking a defended square or killing someone who would otherwise survive.

## What happened in Unity

53 two-round trials used the live server, gunfire, cooldowns, movement, dodge and damage rules in the sandbox. All started with four units per side on the normal back ranks of Concourse Compact. [Trial log](ComboTrialLog.md) includes HP and positions for both rounds.

| Pair | What to try | What actually happened |
| --- | --- | --- |
| Ramrod + Sniper | Charge through an enemy. Aim Area Lock across its landing. | The isolated sandbox preset kills a fresh Soldier. In the central push, Commander already had 40–56 HP. Holding, charging alone and combining all killed it. With dives, Blue lost Sniper in the combo trial. A0–3 |
| Voltaic + Soldier | Stun before the grenade detonates. | With dives the Commander escaped to (4,6) with 6 HP. Overcharge alone left the same 6 HP and the same enemy team health. Without dives, the pair killed three enemies in that run. A4–7 |
| Soldier + Blitz | Throw and leap at the same target. Then try splitting the landing from the blast. | Against a diving Soldier, stacking left it at 20 HP. Moving the leap to its previous escape at (6,6) sent it west instead. It died there, but the leap landed elsewhere. B11–12 |
| Commander + attackers | Smoke (7,3) on approach to isolate the right flank. | The enemy Ramrod kept 160 HP instead of 120 in all three smoke groups. The adjacent Soldier was still vulnerable. Smoke ignores the two endpoint cells of a shot. It can protect the wrong side. C0–11 |
| Soldier + Sniper | Grenade the hill pocket and cover the one clear dive. | The beam killed a diving Commander at 0.79 s. With both attacks telegraphed, the bot instead dove diagonally and died to the grenade. One square over, a sideways dive survived with 40 HP. D2–4 |

### The play worth building around

Coordinates start at the lower left. Walk Sniper from (2,0) to (2,3) and Soldier from (4,0) to (4,2). Red Commander enters (5,5) from (4,7). Next round, grenade (5,5) and aim Area Lock east from (2,3) through (3,3).

```text
        x  2 3 4 5 6 7 8
     y 6   . . . # . . .
       5   . # . T . # .    T  grenade center
       4   . . . | . . .
       3   S > > X > > >    X  only clear dive
       2   . # G . . # .    G  Soldier
```

Walls stop three straight dives. A diagonal end is still within the 1.6-cell blast. The remaining exit is (5,3). Moving the target to (4,5) opens (6,5) as an alternative. This is a local trap with a positional counter. It depends on someone actually entering the pocket.

The baseline matters. Against a stationary target ordinary shooting killed at 2.29 s in D0. Grenade alone plus follow-up fire also killed a diving target in D1. In D3 the beam ended the threat much earlier, but the Soldier finished with the same 80 HP as D1. The second cooldown bought speed and insurance in this example. The target had already lost 50 HP approaching.

## How hard is the setup?

An edit-mode grid sweep found 32 distinct cells reachable by walking up to three steps from any Red spawn. For two attackers on columns 4 and 6, these counts describe how many of those cells could be targeted together. They are **geometric opportunities, not probabilities**. They ignore unit preferences, other blockers, fog, live smoke, timing, and whether the target survives.

| Both attackers stop on row | Both five-cell lob/leap ranges | Overcharge reach with grid sight + grenade | Charge path + grid sight to shove landing |
| --- | ---: | ---: | ---: |
| 1 | 3 | 1 | 1 |
| 2 | 5 | 3 | 4 |
| 3 | 10 | 7 | 7 |

The right unit initiates charge or Overcharge. The left unit covers the landing or throws. Only one of the ten shared lob targets on row 3 had exactly one straight two-cell escape. A pair has to expose itself for broad coverage. Even with that exposure, a specific target may never come forward. In A12–17 the bot kept Commander on its back rank every time.

## Is gunfire too strong?

In B the opposing Soldier came forward to (6,4). After one round at normal damage it had **0, 6, 0, 26, 26, 0, 19, 30, 22 HP** across nine trials. All three pairs were still alive. Median target health was 19 of 120. Three targets were already dead. None needed a two-ability burst.

In six trials using temporary copies of weapon stats at roughly 75% bullet damage on both teams, the Soldier had **46, 28, 23, 48, 56, 44 HP**. Median was 45. All survived the approach. All remained below a single 80-damage grenade. In the three reduced-damage hold controls the Soldier still died in round two. Red also used abilities, and these are small, correlated samples from a repeated aggressive opening.

The shooting window deserves a separate test. In `GameLoop`, movement and return-fire windows can keep shooting open. In `Shooting.InitiateShooting`, a unit can reload while fire remains open and finish a magazine against a visible target after the stop order. A route elsewhere on the board can therefore change the damage in a duel. An ability can also cost the shooter its ordinary burst. Damage per bullet alone does not describe that trade.

## Recommendation

1. **Test a limit on extra volleys before shipping a blanket gun nerf.** Compare current rules, 75% gun damage and one magazine per execution, keeping the first magazine and abilities unchanged in the last variant. Check Salvo, Outrider and shotgun bursts separately. Count actual shots, not just HP. Watch for longer cleanup when only one unit remains.
2. **Show the escape cells for a planned grenade.** Use visible units and legal routes. Make the distinction between the warning area and actual blast clear. Let the player discover where a second ability cuts off a safe exit. Keep the opponent’s committed route private.
3. **Reward controlling an exit.** Try the hill pocket in King of the Hill. Measure whether the team gains control even when the defender escapes. For a new combination, test Ramrod shoving a defender off the hill while Sentinel shields the teammate occupying it. Another candidate is Breach opening a wall for a delayed firing lane. Check wall-break timing before treating it as reliable.
4. **Validate with unscripted opponents.** Record how often a pair is alive, ready, in range and able to affect the same target, then whether spending the second ability changes a kill, ally survival or hill control. Compare the same position with either order removed. Track failed setups too.

## Reproduction and limits

Tests used submitted plans in the Unity sandbox with fog off, no immortality, and accelerated execution at 3–4×. These were short elimination encounters. They do not estimate human usage, win rates, match length or enjoyment. Each variant starts fresh, so spread, timing and Red decisions can differ. A scripted opening and a repeated seed are not independent opponents. No production balance values changed.

- **A0–11** use Blue Sentinel, initiator, partner, Outrider from left to right. Pair order is Ramrod/Sniper, Voltaic/Soldier, Soldier/Blitz. Red from right to left is Ramrod, Soldier, Commander, Sniper. Blue advances three, three, two, three cells. Red advances three each. Round two targets Commander. Each block of four tests hold, pair without Red dives, pair with bot dives, then initiator only with bot dives. Red uses the Rush bot for round two. **A12–17** let Rush then Anchor plan both rounds. Blue declines dives in A, which exposed Sentinel to Area Lock in those six openings.
- **B0–14** swap the inner Blue slots, advance all four three cells, and dive Sentinel to (3,1) when alerted in the opening. Red uses Rush seed 1 throughout B and C. Target the forward Soldier. Each five-run group tests hold, pair, adjusted aim, weaker guns with hold, weaker guns with pair. Adjusted aim is (5,5) for Area Lock or (6,6) for grenade or leap. If the target was dead or out of reach the pair held. Only gun damage changed, rounded to integers on temporary runtime copies.
- **C0–11** replace Outrider with Commander. In each four-run group test Commander holding plus the pair, smoke then hold, smoke then pair, and smoke then a variation. Variations are charge alone, grenade one cell beyond the target, or grenade beyond the target with leap centered. In the Ramrod group the Soldier died before the second round in every trial.
- **D0–7** use Blue Sniper, Soldier, Sentinel, Ramrod and Red Ramrod, Soldier, Commander, Sentinel in team slot order. Only the three named participants move in the opening. Round two tests hold, grenade with bot dives, both with bot dives, both with a manual south dive, shifted target with east dive, both against a hold, both against Commander casting smoke, and Area Lock alone. Other units can always shoot. Blue declines round-two dives throughout the trials. The built-in bot chooses at most one active ability per planning round, so all deliberate double casts were scripted.
