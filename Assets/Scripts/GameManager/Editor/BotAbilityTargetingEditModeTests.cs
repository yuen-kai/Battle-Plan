using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

[TestFixture]
[Category("BotAbilityTargeting")]
public class BotAbilityTargetingEditModeTests
{
    // Board-dependent: GameLoop.wallLayout is the live active map, so the geometry is searched for.
    private readonly struct Geometry
    {
        public readonly Vector2Int Caster;
        public readonly Vector2Int Blocked;
        public readonly Vector2Int Clear;

        public Geometry(Vector2Int caster, Vector2Int blocked, Vector2Int clear)
        {
            Caster = caster;
            Blocked = blocked;
            Clear = clear;
        }

        public Vector2Int[] BothTargets => new[] { Blocked, Clear };
    }

    private static IEnumerable<Vector2Int> OpenCells()
    {
        for (int x = 0; x < GridSystem.ColumnCount; x++)
        {
            for (int y = 0; y < GridSystem.RowCount; y++)
            {
                Vector2Int cell = new(x, y);
                if (!GameLoop.wallLayout.Contains(cell))
                    yield return cell;
            }
        }
    }

    private static int GridDistance(Vector2Int from, Vector2Int to)
    {
        return Mathf.Abs(from.x - to.x) + Mathf.Abs(from.y - to.y);
    }

    // compareDistances relates the blocked and clear cells' distances from the caster.
    private static Geometry FindGeometry(System.Func<int, int, bool> compareDistances)
    {
        List<Vector2Int> open = OpenCells().ToList();

        foreach (Vector2Int caster in open)
        {
            List<Vector2Int> others = open.Where(cell => cell != caster).ToList();
            List<Vector2Int> blockedCells = others
                .Where(cell => !GridSystem.HasGridLineOfSight(caster, cell))
                .ToList();
            List<Vector2Int> clearCells = others
                .Where(cell => GridSystem.HasGridLineOfSight(caster, cell))
                .ToList();

            foreach (Vector2Int blocked in blockedCells)
            {
                foreach (Vector2Int clear in clearCells)
                {
                    if (
                        compareDistances(
                            GridDistance(caster, blocked),
                            GridDistance(caster, clear)
                        )
                    )
                    {
                        return new Geometry(caster, blocked, clear);
                    }
                }
            }
        }

        Assert.Fail(
            "The active map has no caster whose blocked and clear cells stand in the distance "
                + "relation this test needs, so nothing here can distinguish the orders under test."
        );
        return default;
    }

    // A nearer blocked cell: the arrangement nearest-first alone picks wrong.
    private static Geometry FindBlockedNearerGeometry()
    {
        return FindGeometry((blocked, clear) => blocked < clear);
    }

    // Both cells the same distance out, where only the line can decide between them.
    private static Geometry FindEquidistantGeometry()
    {
        return FindGeometry((blocked, clear) => blocked == clear);
    }

    [Test]
    public void ARequiredLineDropsEveryTargetBehindAWall()
    {
        Geometry board = FindBlockedNearerGeometry();

        List<Vector2Int> aims = BotPlayer
            .OrderAimCandidates(board.Caster, board.BothTargets, AbilityLineOfFire.Required)
            .ToList();

        Assert.That(
            aims,
            Is.EqualTo(new[] { board.Clear }),
            "A beam that stops at the wall has nothing to aim at behind one, however close the "
                + "unit standing there is."
        );
    }

    [Test]
    public void APreferredLineBreaksTiesBetweenTargetsTheSameDistanceOut()
    {
        Geometry board = FindEquidistantGeometry();

        List<Vector2Int> aims = BotPlayer
            .OrderAimCandidates(board.Caster, board.BothTargets, AbilityLineOfFire.Preferred)
            .ToList();

        Assert.That(
            aims,
            Is.EqualTo(new[] { board.Clear, board.Blocked }),
            "Given two aims the same distance out, the rocket should be sent at the one it can "
                + "put its blast on the unit with — and still keep the other as a fallback."
        );
    }

    [Test]
    public void APreferredLineNeverReachesPastANearerTarget()
    {
        Geometry board = FindBlockedNearerGeometry();

        List<Vector2Int> aims = BotPlayer
            .OrderAimCandidates(board.Caster, board.BothTargets, AbilityLineOfFire.Preferred)
            .ToList();

        Assert.That(aims, Is.EqualTo(new[] { board.Blocked, board.Clear }));
    }

    [Test]
    public void AnIrrelevantLineStillAimsAtWhateverIsNearest()
    {
        Geometry board = FindBlockedNearerGeometry();

        List<Vector2Int> aims = BotPlayer
            .OrderAimCandidates(board.Caster, board.BothTargets, AbilityLineOfFire.Irrelevant)
            .ToList();

        Assert.That(aims, Is.EqualTo(new[] { board.Blocked, board.Clear }));
    }

    [Test]
    public void OrderingIsDeterministicAcrossTheOrderCellsArriveIn()
    {
        Geometry board = FindEquidistantGeometry();
        Vector2Int[] forwards = board.BothTargets;
        Vector2Int[] backwards = forwards.Reverse().ToArray();

        foreach (AbilityLineOfFire lineOfFire in System.Enum.GetValues(typeof(AbilityLineOfFire)))
        {
            Assert.That(
                BotPlayer.OrderAimCandidates(board.Caster, backwards, lineOfFire).ToList(),
                Is.EqualTo(
                    BotPlayer.OrderAimCandidates(board.Caster, forwards, lineOfFire).ToList()
                ),
                $"{lineOfFire} must not depend on the order the visible cell set enumerates in."
            );
        }
    }

    [Test]
    public void OnlyARequiredLineRefusesAShot()
    {
        Geometry board = FindBlockedNearerGeometry();

        Assert.That(
            BotPlayer.HasUsableLineOfFire(
                board.Caster,
                board.Blocked,
                AbilityLineOfFire.Required
            ),
            Is.False
        );
        Assert.That(
            BotPlayer.HasUsableLineOfFire(
                board.Caster,
                board.Blocked,
                AbilityLineOfFire.Preferred
            ),
            Is.True,
            "Preferred only ever demotes; refusing here would silence Bunker Buster on the shots "
                + "it was built for."
        );
        Assert.That(
            BotPlayer.HasUsableLineOfFire(
                board.Caster,
                board.Blocked,
                AbilityLineOfFire.Irrelevant
            ),
            Is.True
        );
        Assert.That(
            BotPlayer.HasUsableLineOfFire(board.Caster, board.Clear, AbilityLineOfFire.Required),
            Is.True
        );
    }

    // === What each ability declares ===

    private static AbilityLineOfFire DeclaredBy<T>()
        where T : Ability
    {
        GameObject host = new($"{typeof(T).Name}LineOfFireProbe");
        try
        {
            return host.AddComponent<T>().LineOfFire;
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void TheLineAbilitiesDeclareTheLinesTheyResolveAlong()
    {
        Assert.That(
            DeclaredBy<AreaLock>(),
            Is.EqualTo(AbilityLineOfFire.Required),
            "The sniper's beam is a raycast that stops at the first wall."
        );
        Assert.That(
            DeclaredBy<BunkerBuster>(),
            Is.EqualTo(AbilityLineOfFire.Preferred),
            "The rocket detonates on the wall and destroys it, so a blocked shot still buys "
                + "something."
        );
    }

    [Test]
    public void EverythingThrownOrLeaptIgnoresWalls()
    {
        Assert.That(DeclaredBy<Grenade>(), Is.EqualTo(AbilityLineOfFire.Irrelevant));
        Assert.That(DeclaredBy<ShatterLeap>(), Is.EqualTo(AbilityLineOfFire.Irrelevant));
        Assert.That(DeclaredBy<Pogo>(), Is.EqualTo(AbilityLineOfFire.Irrelevant));
        Assert.That(DeclaredBy<Smoke>(), Is.EqualTo(AbilityLineOfFire.Irrelevant));
        Assert.That(DeclaredBy<ArcSurge>(), Is.EqualTo(AbilityLineOfFire.Irrelevant));
    }

    [Test]
    public void SaveCooldownWhenOrdinaryFireOrObjectiveProgressIsBetter()
    {
        Assert.That(BotPlayer.NetAbilityValue(2.4f, 4, true, false), Is.LessThan(1f));
        Assert.That(BotPlayer.NetAbilityValue(2.4f, 2, false, true), Is.LessThan(1f));
        Assert.That(BotPlayer.NetAbilityValue(4f, 3, true, false), Is.GreaterThan(1.5f));
    }

    [Test]
    public void AreaLockScreensAnAllyAgainstASecondEnemy()
    {
        BotShooter[] allies = { new(new Vector2Int(5, 0), 3f) };
        Vector2Int reinforcement = new(1, 0);
        Assert.That(BotPlayer.InterceptionCells(new[] { reinforcement }, allies), Is.Empty);
        Assert.That(BotPlayer.InterceptionCells(new[] { reinforcement, new Vector2Int(6, 0) }, allies),
            Does.Contain(new Vector2Int(2, 0)));
    }

    [Test]
    public void GrenadeFavorsExitsCoveredByAnAlly()
    {
        Vector2Int aim = new(4, 0);
        Vector2Int[] exits = { new(2, 0), new(6, 0) };
        BotShooter[] allies = { new(new Vector2Int(1, 0), 2f) };
        Assert.That(BotPlayer.EscapePressure(aim, 1.6f, exits, allies),
            Is.GreaterThan(BotPlayer.EscapePressure(aim, 1.6f, exits, new BotShooter[0])));
    }

    [Test]
    public void VolleyAndBarrageCoverTheFanButLeaveTheFlankSafe()
    {
        Vector2Int start = new(5, 3);
        Assert.That(BotPlayer.InVolley(start, Vector2Int.right, new Vector2Int(9, 4), 7f), Is.True);
        Assert.That(BotPlayer.InVolley(start, Vector2Int.right, new Vector2Int(5, 4), 7f), Is.False);
        Assert.That(BotPlayer.InBarrage(start, new Vector2Int(6, 3), new Vector2Int(9, 4), 6f), Is.True);
        Assert.That(BotPlayer.InBarrage(start, new Vector2Int(6, 3), new Vector2Int(5, 4), 6f), Is.False);
    }

    [Test]
    public void DiveMustImproveTheOutcomeAndJustifyInterruptingTheCast()
    {
        Vector2Int start = new(1, 1);
        Vector2Int escape = new(2, 1);
        Vector2Int[] reachable = { start, escape };
        BotDodgeThreat[] volley = { new(cell => cell == start ? 2f : 0f) };
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, volley, _ => 0f), Is.EqualTo(escape));
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, volley, _ => 0f, casting: true),
            Is.EqualTo(start));
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, volley, _ => 0f,
            casting: true, vulnerable: true), Is.EqualTo(escape));
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, volley,
            cell => cell == escape ? 3f : 0f), Is.EqualTo(start));
        BotDodgeThreat[] trapped = { new(false, start, start, 1.6f) };
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, trapped, _ => 0f), Is.EqualTo(start));
    }

    [Test]
    public void AbilityBarRisesAfterACastAndEasesWhileTheCrewWaits()
    {
        Assert.That(BotPlayer.AbilityPatience(2f, 0), Is.GreaterThan(BotPlayer.AbilityPatience(2f, 1)));
        Assert.That(BotPlayer.AbilityPatience(2f, 3), Is.LessThan(BotPlayer.AbilityPatience(2f, 1)));
        Assert.That(BotPlayer.AbilityPatience(2f, 50), Is.EqualTo(BotPlayer.AbilityPatience(2f, 4)));
    }

    [Test]
    public void DuelHoldsAgainstAVolleyButNotALethalOne()
    {
        Vector2Int start = new(1, 1);
        Vector2Int escape = new(2, 1);
        Vector2Int[] reachable = { start, escape };
        BotDodgeThreat[] volley = { new(cell => cell == start ? 2f : 0f) };
        float duel = BotPlayer.FiringCommitment(start, 4f, new[] { new BotShooter(escape, 4f) });
        float freeShot = BotPlayer.FiringCommitment(start, 4f, new[] { new BotShooter(escape, 0f) });

        Assert.That(duel, Is.GreaterThan(freeShot));
        Assert.That(freeShot, Is.GreaterThan(0f));
        Assert.That(BotPlayer.FiringCommitment(start, 4f, new BotShooter[0]), Is.Zero);
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, volley, _ => 0f,
            commitment: duel), Is.EqualTo(start));
        Assert.That(BotPlayer.ChooseSafestDodgeCell(start, reachable, volley, _ => 0f,
            vulnerable: true, commitment: duel), Is.EqualTo(escape));
    }

    [Test]
    public void ProjectileStopsAtCoverExceptForAdjacentBarrageWalls()
    {
        Vector3 origin = new(0, 500, 0);
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        GameObject victim = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        try
        {
            wall.layer = LayerMask.NameToLayer("Walls");
            victim.layer = LayerMask.NameToLayer("RedTeam");
            int cover = 1 << wall.layer;
            float step = GameLoop.cellSize;
            victim.transform.position = origin + Vector3.forward * (3f * step);
            wall.transform.position = origin + Vector3.forward * step;
            Physics.SyncTransforms();

            IEnumerable<GameObject> Hits(bool barrage, float range) =>
                BotPlayer.TraceProjectiles(origin, Vector3.forward, range, 0.1f, cover,
                    1 << victim.layer, new[] { victim }, barrage);

            Assert.That(Hits(false, 4f * step), Is.Empty);
            Assert.That(Hits(true, 4f * step), Does.Contain(victim));
            Assert.That(Hits(true, 2f * step), Is.Empty);
            wall.transform.position = origin + Vector3.forward * (2f * step);
            Physics.SyncTransforms();
            Assert.That(Hits(true, 4f * step), Is.Empty);
            Assert.That(BotPlayer.BlastHasClearPath(origin, victim.transform.position, 4f, cover), Is.False);
            Assert.That(BotPlayer.BlastHasClearPath(origin + Vector3.forward * (2.5f * step),
                victim.transform.position, 1f, cover), Is.True);

            wall.transform.position += Vector3.right * step;
            Physics.SyncTransforms();
            Assert.That(Hits(false, 4f * step), Does.Contain(victim));
        }
        finally
        {
            Object.DestroyImmediate(wall);
            Object.DestroyImmediate(victim);
        }
    }
}
