using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

public readonly struct BotEnemySighting
{
    public readonly ulong EnemyId;
    public readonly Vector2Int Cell;

    public BotEnemySighting(ulong enemyId, Vector2Int cell)
    {
        EnemyId = enemyId;
        Cell = cell;
    }
}

public readonly struct BotDodgeThreat
{
    public readonly Func<Vector2Int, float> Risk;

    public BotDodgeThreat(Func<Vector2Int, float> risk)
    {
        Risk = risk;
    }

    public BotDodgeThreat(bool isLine, Vector2Int origin, Vector2Int target, float radius)
    {
        Risk = cell => isLine
            ? (BotPlayer.InFireLane(origin, target - origin, cell, radius) ? 5f : 0f)
            : (Vector2.Distance(cell, target) <= radius ? 4f : 0f);
    }
}

public readonly struct BotShooter
{
    public readonly Vector2Int Cell;
    public readonly float ShotRange;
    public readonly float Weight;

    public BotShooter(Vector2Int cell, float shotRange, float weight = 1f)
    {
        Cell = cell;
        ShotRange = Mathf.Max(0f, shotRange);
        Weight = Mathf.Max(0f, weight);
    }
}

public enum BotPlaystyle
{
    Rush,
    Skirmish,
    Anchor,
}

// Fog boundary: only currently visible sightings may be submitted; hidden positions never enter.
public sealed class BotKnowledge
{
    private readonly Dictionary<ulong, Vector2Int> lastKnownCells = new();

    public IReadOnlyDictionary<ulong, Vector2Int> LastKnownCells => lastKnownCells;

    public void Update(
        ISet<Vector2Int> currentlyVisibleCells,
        IEnumerable<BotEnemySighting> visibleSightings
    )
    {
        HashSet<ulong> seenIds = new();
        foreach (
            BotEnemySighting sighting in visibleSightings ?? Enumerable.Empty<BotEnemySighting>()
        )
        {
            seenIds.Add(sighting.EnemyId);
            lastKnownCells[sighting.EnemyId] = sighting.Cell;
        }

        if (currentlyVisibleCells == null)
            return;

        foreach (
            ulong staleId in lastKnownCells
                .Where(entry =>
                    currentlyVisibleCells.Contains(entry.Value) && !seenIds.Contains(entry.Key)
                )
                .Select(entry => entry.Key)
                .ToList()
        )
        {
            lastKnownCells.Remove(staleId);
        }
    }

    public List<Vector2Int> GetTargetCells()
    {
        return lastKnownCells
            .OrderBy(entry => entry.Key)
            .Select(entry => entry.Value)
            .Distinct()
            .ToList();
    }
}

// DEV: suppresses planning and dodge decisions only; damage and death still apply. Set the team flag before StartHost(), since per-unit registration lands after round 1 is planned.
public static class BotFrozenUnits
{
    private static readonly HashSet<GameObject> frozenUnits = new();
    private static readonly HashSet<int> frozenTeams = new();

    public static void SetFrozen(GameObject unit, bool isFrozen)
    {
        if (unit == null)
            return;
        if (isFrozen)
            frozenUnits.Add(unit);
        else
            frozenUnits.Remove(unit);
    }

    public static void SetTeamFrozen(int teamIndex, bool isFrozen)
    {
        if (isFrozen)
            frozenTeams.Add(teamIndex);
        else
            frozenTeams.Remove(teamIndex);
    }

    public static bool IsFrozen(GameObject unit, int teamIndex)
    {
        return (unit != null && frozenUnits.Contains(unit)) || frozenTeams.Contains(teamIndex);
    }

    public static void ClearAll()
    {
        frozenUnits.Clear();
        frozenTeams.Clear();
    }
}

// Server-only. Plans from fog observation and memory alone (except IgnoresFog); dodges read public telegraphs and the bot crew’s committed orders.
public sealed class BotPlayer
{
    public const int RandomRouteSlack = 2;
    public const int RandomExplorationSlack = 3;
    public const float SmokeThreatStepAllowance = 1f;
    public const float MinimumSmokeScore = 1f;
    public const float SupportTrailDistance = 2.5f;
    private const float BrawlerRange = 3f;
    private const float LostShotPenalty = 0.75f;
    private const float DefaultEnemyShotRange = 5f;
    private const float DamagePerRisk = 25f;
    private const float DuelCommitment = 2.2f;
    private const float FreeShotCommitment = 1f;
    private const float SharedDiveCost = 0.4f;

    private readonly GameLoop gameLoop;
    private readonly System.Random random;
    private readonly BotKnowledge knowledge = new();
    private readonly HashSet<Vector2Int> visibleEnemyCells = new();
    private readonly Dictionary<Vector2Int, GameObject> visibleEnemyUnits = new();
    private readonly Dictionary<ulong, GameObject> enemyUnitsById = new();
    private readonly HashSet<Vector2Int> observedCells = new();
    private readonly Dictionary<Vector2Int, int> lastObservedEpoch = new();
    private int observationEpoch;
    private int roundsSinceAbility = 1;

    public int TeamIndex { get; }
    public BotPlaystyle Playstyle { get; }
    public BotKnowledge Knowledge => knowledge;
    public bool IgnoresFog => gameLoop.Options.IsEscort;
    public int PlanningContributionCount { get; private set; }
    public int DodgeContributionCount { get; private set; }
    public int AbilityContributionCount { get; private set; }
    public bool LastPlanUsedAbility { get; private set; }

    public BotPlayer(GameLoop gameLoop, int teamIndex, int? seed = null)
    {
        this.gameLoop = gameLoop ?? throw new ArgumentNullException(nameof(gameLoop));
        TeamIndex = teamIndex;
        random = seed.HasValue ? new System.Random(seed.Value) : new System.Random();
        Playstyle = (BotPlaystyle)random.Next(Enum.GetValues(typeof(BotPlaystyle)).Length);
        Debug.Log($"[Bot] Team {teamIndex} plays {Playstyle}");
    }

    private float EngageRangeFactor =>
        Playstyle switch
        {
            BotPlaystyle.Rush => 0.55f,
            BotPlaystyle.Skirmish => 0.8f,
            _ => 1f,
        };
    private float AbilityThreshold =>
        AbilityPatience(Playstyle == BotPlaystyle.Rush ? 1.7f : 2.2f, roundsSinceAbility);
    private float SupportBias => Playstyle == BotPlaystyle.Anchor ? 1.4f : 1f;
    private float DamageBias => Playstyle == BotPlaystyle.Rush ? 1.3f : 1f;
    private float ShortStepChance =>
        Playstyle switch
        {
            BotPlaystyle.Rush => 0f,
            BotPlaystyle.Skirmish => 0.15f,
            _ => 0.35f,
        };

    public PathsDict CreatePlanningContribution(int roundNumber)
    {
        PlanningContributionCount++;
        LastPlanUsedAbility = false;
        Physics.SyncTransforms();
        RefreshObservation();

        GameObject[] botUnits = GameLoop
            .GetTeamUnits(TeamIndex)
            .Where(IsLiving)
            .OrderBy(GetStableUnitId)
            .ToArray();
        PathsDict plans = new();
        if (botUnits.Length == 0)
            return plans;

        HashSet<Vector2Int> occupiedCells = new(botUnits.Select(GetCell).Concat(visibleEnemyCells));
        List<Vector2Int> crewDestinations = new();
        List<Vector2Int> targets = GetStrategicTargets(
            gameLoop.Options.gameMode,
            knowledge.GetTargetCells(),
            TeamIndex
        );
        Vector2Int? focusTarget = ChooseFocusTarget(botUnits, targets);

        ResolveEscortRoles(
            out GameObject ownPresident,
            out List<Vector2Int> escortCrewTargets
        );
        List<BotShooter> escortThreats =
            ownPresident != null ? PredictEnemyShooters() : new List<BotShooter>();
        Vector2Int escortCell = default;

        // President first so the crew can screen his cell; screeners last so they settle behind the rest.
        botUnits = botUnits
            .OrderByDescending(unit => unit == ownPresident)
            .ThenBy(IsScreener)
            .ToArray();

        foreach (GameObject unit in botUnits)
        {
            Vector3 startWorld = GridSystem.GetNearestGridCell(unit);
            Vector2Int start = GetCell(unit);
            if (BotFrozenUnits.IsFrozen(unit, TeamIndex))
            {
                plans[unit] = (false, new List<Vector3> { startWorld });
                crewDestinations.Add(start);
                if (unit == ownPresident)
                    escortCell = start;
                continue;
            }
            occupiedCells.Remove(start);
            UnitData data = unit.GetComponent<Movement>().unitData;
            List<Vector2Int> unitTargets =
                unit == ownPresident
                    ? ChoosePresidentTargets(unit, data, botUnits, occupiedCells, escortThreats)
                : ownPresident != null
                    ? ChooseGuardTargets(
                        start,
                        data,
                        escortCell,
                        escortThreats,
                        crewDestinations,
                        occupiedCells
                    )
                    : escortCrewTargets
                        ?? ChooseRoleTargets(
                            unit,
                            data,
                            start,
                            targets,
                            focusTarget,
                            crewDestinations,
                            occupiedCells
                        );
            List<Vector2Int> cellPath = BuildMovementPath(
                start,
                unitTargets,
                visibleEnemyCells,
                occupiedCells,
                data.moveDist,
                observedCells,
                lastObservedEpoch,
                random
            );
            if (
                (unitTargets == null || unitTargets.Count == 0)
                && cellPath.Count > 2
                && random.NextDouble() < ShortStepChance
            )
            {
                cellPath.RemoveAt(cellPath.Count - 1);
            }
            if (unit == ownPresident)
                escortCell = cellPath[^1];
            // Speeds vary by unit, so every cell of an earlier route is reserved to prevent crossings and edge swaps.
            ReservePathCells(occupiedCells, cellPath);
            crewDestinations.Add(cellPath[^1]);

            plans[unit] = (false, cellPath.Select(GameLoop.gridCoordToWorld).ToList());
        }

        TryChooseAbility(botUnits, plans, out GameObject caster, out Vector2Int aim, out bool targeted);
        if (caster != null)
        {
            List<Vector3> order = new() { plans[caster].Item2[0] };
            if (targeted)
                order.Add(GameLoop.gridCoordToWorld(aim));
            plans[caster] = (true, order);
            LastPlanUsedAbility = true;
            AbilityContributionCount++;
        }
        roundsSinceAbility = LastPlanUsedAbility ? 0 : roundsSinceAbility + 1;
        return plans;
    }

    private static bool IsScreener(GameObject unit)
    {
        return unit.GetComponent<Smoke>() != null;
    }

    private List<Vector2Int> ChooseRoleTargets(
        GameObject unit,
        UnitData data,
        Vector2Int start,
        List<Vector2Int> strategicTargets,
        Vector2Int? focusTarget,
        IReadOnlyList<Vector2Int> crewDestinations,
        ISet<Vector2Int> blockedCells
    )
    {
        if (gameLoop.Options.gameMode != GameMode.Elimination)
            return strategicTargets;

        if (IsScreener(unit) && crewDestinations.Count > 0)
        {
            List<Vector2Int> trail = BuildSupportTargets(
                crewDestinations,
                strategicTargets,
                blockedCells
            );
            if (trail.Count > 0)
                return trail;
        }

        if (strategicTargets.Count == 0)
            return strategicTargets;

        Vector2Int nearest = strategicTargets
            .OrderBy(cell => GridDistance(start, cell))
            .ThenBy(cell => cell.x)
            .ThenBy(cell => cell.y)
            .First();
        Vector2Int quarry =
            focusTarget.HasValue
            && GridDistance(start, focusTarget.Value) <= GridDistance(start, nearest) + 3
                ? focusTarget.Value
                : nearest;

        List<Vector2Int> firingPositions = BuildEngagementTargets(
            quarry,
            data.targetRange,
            PreferredEngageDistance(data),
            blockedCells
        );
        if (firingPositions.Count == 0)
            return strategicTargets;
        if (data.canShootWhileMoving && visibleEnemyCells.Contains(quarry))
        {
            List<BotShooter> enemies = GetKnownEnemyShooters();
            var firingRoute = firingPositions
                .Where(cell => GridDistance(start, cell) <= data.moveDist)
                .Select(cell => GridSystem.FindPath(start, cell, blockedCells))
                .Where(path => path != null && path.Count <= data.moveDist + 1)
                .OrderBy(path => enemies.Count(enemy => CanShoot(enemy, path[^1])))
                .ThenByDescending(path => path.Count(cell =>
                    IsWithin(cell, quarry, data.targetRange) && GridSystem.HasGridLineOfSight(cell, quarry)))
                .FirstOrDefault();
            if (firingRoute != null)
                return new List<Vector2Int> { firingRoute[^1] };
        }
        if (firingPositions.Contains(start) && random.NextDouble() > 0.2)
            return new List<Vector2Int> { start };
        return firingPositions;
    }

    private float PreferredEngageDistance(UnitData data)
    {
        if (data.targetRange < BrawlerRange)
            return 1f;
        float factor = EngageRangeFactor;
        if (data.unitClass == UnitClass.Controller || data.unitClass == UnitClass.Support)
            factor = Mathf.Max(factor, 0.85f);
        return Mathf.Clamp(data.targetRange * factor, 1.5f, data.targetRange);
    }

    private Vector2Int? ChooseFocusTarget(
        IReadOnlyList<GameObject> crew,
        IReadOnlyList<Vector2Int> strategicTargets
    )
    {
        if (gameLoop.Options.gameMode != GameMode.Elimination || strategicTargets.Count == 0)
            return null;

        List<Vector2Int> visible = strategicTargets.Where(visibleEnemyCells.Contains).ToList();
        if (visible.Count > 0)
        {
            float weakest = visible.Min(HealthFractionAt);
            List<Vector2Int> weakestCells = visible
                .Where(cell => HealthFractionAt(cell) <= weakest + 0.1f)
                .ToList();
            return weakestCells[random.Next(weakestCells.Count)];
        }

        Vector2 centroid = Centroid(crew.Select(GetCell));
        return strategicTargets
            .OrderBy(cell => Vector2.Distance(centroid, cell))
            .ThenBy(cell => cell.x)
            .ThenBy(cell => cell.y)
            .First();
    }

    private float HealthFractionAt(Vector2Int cell)
    {
        Health health = visibleEnemyUnits.TryGetValue(cell, out GameObject enemy)
            ? enemy.GetComponent<Health>()
            : null;
        return health != null && health.MaxHealth > 0f ? health.CurrentHealth / health.MaxHealth : 1f;
    }

    public static List<Vector2Int> BuildEngagementTargets(
        Vector2Int enemyCell,
        float shotRange,
        float preferredDistance,
        ISet<Vector2Int> blockedCells
    )
    {
        float reach = Mathf.Max(1f, shotRange) + 0.0001f;
        float near = Mathf.Max(0.5f, preferredDistance - 1f);
        float far = Mathf.Min(reach, preferredDistance + 0.5f);
        List<Vector2Int> cells = new();
        for (int column = 0; column < GridSystem.ColumnCount; column++)
        {
            for (int row = 0; row < GridSystem.RowCount; row++)
            {
                Vector2Int cell = new(column, row);
                float distance = Vector2.Distance(cell, enemyCell);
                if (
                    cell == enemyCell
                    || distance < near
                    || distance > far
                    || GameLoop.wallLayout.Contains(cell)
                    || (blockedCells != null && blockedCells.Contains(cell))
                    || !GridSystem.HasGridLineOfSight(cell, enemyCell)
                )
                {
                    continue;
                }
                cells.Add(cell);
            }
        }
        return cells;
    }

    public static List<Vector2Int> BuildSupportTargets(
        IEnumerable<Vector2Int> crewCells,
        IReadOnlyCollection<Vector2Int> threatCells,
        ISet<Vector2Int> blockedCells
    )
    {
        List<Vector2Int> crew = (crewCells ?? Enumerable.Empty<Vector2Int>()).ToList();
        List<Vector2Int> cells = new();
        if (crew.Count == 0)
            return cells;

        Vector2 centroid = Centroid(crew);
        List<Vector2Int> threats = (threatCells ?? Array.Empty<Vector2Int>()).ToList();
        float crewThreatDistance =
            threats.Count == 0 ? 0f : threats.Min(threat => Vector2.Distance(centroid, threat));
        for (int column = 0; column < GridSystem.ColumnCount; column++)
        {
            for (int row = 0; row < GridSystem.RowCount; row++)
            {
                Vector2Int cell = new(column, row);
                float fromCentre = Vector2.Distance(cell, centroid);
                if (
                    fromCentre < 1f
                    || fromCentre > SupportTrailDistance
                    || GameLoop.wallLayout.Contains(cell)
                    || (blockedCells != null && blockedCells.Contains(cell))
                    || (
                        threats.Count > 0
                        && threats.Min(threat => Vector2.Distance(cell, threat))
                            < crewThreatDistance + 0.5f
                    )
                )
                {
                    continue;
                }
                cells.Add(cell);
            }
        }
        return cells;
    }

    private static Vector2 Centroid(IEnumerable<Vector2Int> cells)
    {
        Vector2 sum = Vector2.zero;
        int count = 0;
        foreach (Vector2Int cell in cells)
        {
            sum += cell;
            count++;
        }
        return count == 0 ? Vector2.zero : sum / count;
    }

    public const int EscortScreenLeadCells = 2;
    public const int EscortInterceptLeadCells = 1;
    public const int EscortRoleSpreadCells = 2;
    public const int GuardPostRange = 3;
    private const int PresidentDetourSteps = 1;
    private const float ZonePostPenalty = 0.5f;
    private const float GuardBodyRadius = 0.35f;
    private const float BodyBlockCover = 0.95f;
    private const float DrawnFireCover = 0.6f;
    private const float HeldPositionShare = 0.35f;
    private const float ExtractionValue = 3f;

    private void ResolveEscortRoles(
        out GameObject ownPresident,
        out List<Vector2Int> escortCrewTargets
    )
    {
        ownPresident = null;
        escortCrewTargets = null;
        if (!gameLoop.Options.IsEscort)
            return;

        if (EscortSeries.IsEscortingTeam(TeamIndex))
        {
            GameObject president = gameLoop.GetPresident(TeamIndex);
            if (president == null || !IsLiving(president))
                return;

            ownPresident = president;
            return;
        }

        int escortingTeamIndex = GameLoop.GetEnemyTeamIndex(TeamIndex);
        escortCrewTargets = TryGetKnownEnemyPresidentCell(escortingTeamIndex, out Vector2Int seenAt)
            ? BuildEscortInterceptTargets(seenAt, escortingTeamIndex)
            : EscortSeries.ExtractionCellsFor(escortingTeamIndex).ToList();
    }

    private List<Vector2Int> ChoosePresidentTargets(
        GameObject president,
        UnitData data,
        IEnumerable<GameObject> crew,
        ISet<Vector2Int> blockedCells,
        IReadOnlyList<BotShooter> threats
    )
    {
        Vector2Int start = GetCell(president);
        Health health = president.GetComponent<Health>();
        float missingHealth = health != null && health.MaxHealth > 0f
            ? 1f - health.CurrentHealth / health.MaxHealth
            : 0f;
        List<(Vector2Int cell, int moveDist)> guards = crew
            .Where(unit => unit != president)
            .Select(unit => (
                GetCell(unit),
                BotFrozenUnits.IsFrozen(unit, TeamIndex)
                    ? 0
                    : unit.GetComponent<Movement>().unitData.moveDist
            ))
            .ToList();
        return new List<Vector2Int>
        {
            ChoosePresidentCell(
                start,
                data.moveDist,
                TeamIndex,
                gameLoop.EscortRoundsRemaining,
                threats,
                guards,
                blockedCells,
                1f + missingHealth,
                new HashSet<Vector2Int>(gameLoop.ActiveSmokeCells),
                random
            ),
        };
    }

    // Weighs ground gained against the fire left over once the crew has taken its best posts around each cell.
    public static Vector2Int ChoosePresidentCell(
        Vector2Int start,
        int moveDist,
        int escortingTeamIndex,
        int roundsRemaining,
        IReadOnlyList<BotShooter> threats,
        IReadOnlyList<(Vector2Int cell, int moveDist)> guards,
        ISet<Vector2Int> blockedCells,
        float caution = 1f,
        ISet<Vector2Int> smokeCells = null,
        System.Random random = null
    )
    {
        HashSet<Vector2Int> zone = EscortSeries.ExtractionCellsFor(escortingTeamIndex);
        float stepValue = EscortStepValue(
            WalkToExtraction(start, zone),
            moveDist,
            roundsRemaining
        );
        List<List<Vector2Int>> guardReach = guards
            .Select(guard => GridSystem.GetReachableCells(guard.cell, guard.moveDist))
            .ToList();

        Vector2Int best = start;
        float bestCost = float.PositiveInfinity;
        foreach (Vector2Int cell in GridSystem.GetReachableCells(start, moveDist, blockedCells))
        {
            List<BotShooter> lanes = OpenLanes(threats, cell, smokeCells);
            List<Vector2Int> posts = new();
            float straggling = 0f;
            for (int index = 0; index < guards.Count; index++)
            {
                if (TryChooseGuardPost(cell, escortingTeamIndex, guardReach[index], lanes, posts,
                    null, out Vector2Int post))
                    posts.Add(post);
                straggling += Mathf.Max(
                    0,
                    GridDistance(guards[index].cell, cell) - guards[index].moveDist - 1
                );
            }

            float cost = caution * EscortExposure(cell, lanes, posts)
                + stepValue * WalkToExtraction(cell, zone)
                + 0.15f * straggling
                - (zone.Contains(cell) ? ExtractionValue : 0f)
                + (random == null ? 0f : 0.05f * (float)random.NextDouble());
            if (cost >= bestCost)
                continue;
            bestCost = cost;
            best = cell;
        }
        return best;
    }

    // Each step is worth more as the rounds left approach the rounds the walk still needs.
    public static float EscortStepValue(int stepsRemaining, int moveDist, int roundsRemaining)
    {
        int roundsNeeded = Mathf.CeilToInt(stepsRemaining / (float)Mathf.Max(1, moveDist));
        return Mathf.Lerp(2f, 0.15f, (roundsRemaining - roundsNeeded - 1) / 6f);
    }

    private static int WalkToExtraction(
        Vector2Int from,
        IEnumerable<Vector2Int> zone,
        ISet<Vector2Int> blockedCells = null
    )
    {
        int fewest = GridSystem.ColumnCount * GridSystem.RowCount;
        foreach (Vector2Int cell in zone)
        {
            List<Vector2Int> path = GridSystem.FindPath(from, cell, blockedCells);
            if (path != null)
                fewest = Mathf.Min(fewest, path.Count - 1);
        }
        return fewest;
    }

    private List<Vector2Int> ChooseGuardTargets(
        Vector2Int start,
        UnitData data,
        Vector2Int presidentCell,
        IReadOnlyList<BotShooter> threats,
        IReadOnlyList<Vector2Int> crewDestinations,
        ISet<Vector2Int> blockedCells
    )
    {
        List<BotShooter> lanes = OpenLanes(
            threats,
            presidentCell,
            new HashSet<Vector2Int>(gameLoop.ActiveSmokeCells)
        );
        if (TryChooseGuardPost(
            presidentCell,
            TeamIndex,
            GridSystem.GetReachableCells(start, data.moveDist, blockedCells),
            lanes,
            crewDestinations,
            cell => visibleEnemyCells.Any(enemy =>
                CanShoot(new BotShooter(cell, data.targetRange), enemy)),
            out Vector2Int post
        ))
            return new List<Vector2Int> { post };

        HashSet<Vector2Int> zone = EscortSeries.ExtractionCellsFor(TeamIndex);
        int walk = WalkToExtraction(presidentCell, zone);
        return BuildEscortScreenTargets(presidentCell, TeamIndex)
            .Where(cell => !zone.Contains(cell)
                && !ObstructsPresident(presidentCell, zone, walk, crewDestinations, cell))
            .DefaultIfEmpty(start)
            .ToList();
    }

    public static bool TryChooseGuardPost(
        Vector2Int presidentCell,
        int escortingTeamIndex,
        IEnumerable<Vector2Int> reachableCells,
        IReadOnlyList<BotShooter> lanes,
        IReadOnlyList<Vector2Int> takenPosts,
        Func<Vector2Int, bool> hasShot,
        out Vector2Int post
    )
    {
        post = default;
        float[] open = lanes
            .Select(lane => LaneOpenness(lane, presidentCell, takenPosts))
            .ToArray();
        int presidentSteps = EscortSeries.StepsToExtraction(presidentCell, escortingTeamIndex);
        HashSet<Vector2Int> zone = EscortSeries.ExtractionCellsFor(escortingTeamIndex);
        int walk = WalkToExtraction(presidentCell, zone);
        float bestScore = float.NegativeInfinity;
        foreach (Vector2Int cell in reachableCells)
        {
            int distance = GridDistance(cell, presidentCell);
            if (distance == 0 || distance > GuardPostRange || takenPosts.Contains(cell)
                || ObstructsPresident(presidentCell, zone, walk, takenPosts, cell))
                continue;

            float score = -0.05f * distance
                + 0.12f * Mathf.Clamp(
                    presidentSteps - EscortSeries.StepsToExtraction(cell, escortingTeamIndex), -2, 2)
                + (hasShot != null && hasShot(cell) ? 0.2f : 0f)
                - (zone.Contains(cell) ? ZonePostPenalty : 0f);
            for (int index = 0; index < lanes.Count; index++)
                score += lanes[index].Weight * Mathf.Max(
                    0f, open[index] - 1f + GuardCover(lanes[index].Cell, presidentCell, cell));
            if (score <= bestScore)
                continue;
            bestScore = score;
            post = cell;
        }
        return bestScore > float.NegativeInfinity;
    }

    private static bool ObstructsPresident(
        Vector2Int presidentCell,
        HashSet<Vector2Int> zone,
        int unguardedWalk,
        IEnumerable<Vector2Int> takenPosts,
        Vector2Int post
    )
    {
        HashSet<Vector2Int> posts = new(takenPosts) { post };
        posts.Remove(presidentCell);
        return WalkToExtraction(presidentCell, zone.Where(cell => !posts.Contains(cell)), posts)
            > unguardedWalk + PresidentDetourSteps;
    }

    public static float EscortExposure(
        Vector2Int presidentCell,
        IEnumerable<BotShooter> threats,
        IReadOnlyList<Vector2Int> guardCells
    )
    {
        return threats
            .Where(threat => CanShoot(threat, presidentCell))
            .Sum(threat => threat.Weight * LaneOpenness(threat, presidentCell, guardCells));
    }

    private static float LaneOpenness(
        BotShooter threat,
        Vector2Int presidentCell,
        IReadOnlyList<Vector2Int> guardCells
    )
    {
        float cover = 0f;
        foreach (Vector2Int guard in guardCells)
            cover = Mathf.Max(cover, GuardCover(threat.Cell, presidentCell, guard));
        return 1f - cover;
    }

    // Units fire at the nearest enemy they can see, so a closer guard draws the shot even from beside the lane.
    public static float GuardCover(Vector2Int shooter, Vector2Int presidentCell, Vector2Int guard)
    {
        Vector2 lane = presidentCell - shooter;
        Vector2 offset = guard - shooter;
        if (guard == shooter || offset.sqrMagnitude >= lane.sqrMagnitude
            || !GridSystem.HasGridLineOfSight(shooter, guard))
            return 0f;

        float along = Mathf.Clamp01(Vector2.Dot(offset, lane) / lane.sqrMagnitude);
        return (offset - along * lane).magnitude <= GuardBodyRadius ? BodyBlockCover : DrawnFireCover;
    }

    private static List<BotShooter> OpenLanes(
        IEnumerable<BotShooter> threats,
        Vector2Int cell,
        ISet<Vector2Int> smokeCells
    )
    {
        return threats
            .Where(threat => CanShoot(threat, cell)
                && !GridSystem.DoesCellSegmentCrossCells(threat.Cell, cell, smokeCells))
            .ToList();
    }

    private List<BotShooter> PredictEnemyShooters()
    {
        List<BotShooter> predicted = new();
        foreach (var entry in knowledge.LastKnownCells.OrderBy(entry => entry.Key))
        {
            if (!enemyUnitsById.TryGetValue(entry.Key, out GameObject enemy) || !IsLiving(enemy))
                continue;
            predicted.AddRange(PredictShooter(
                entry.Value,
                ShotRangeOf(enemy),
                enemy.GetComponent<Movement>()?.unitData.moveDist ?? 0
            ));
        }
        return predicted;
    }

    // One enemy as every cell it could fire from this round, with weights that sum to one.
    public static List<BotShooter> PredictShooter(Vector2Int cell, float shotRange, int moveDist)
    {
        List<Vector2Int> reachable = GridSystem.GetReachableCells(cell, moveDist);
        if (reachable.Count <= 1)
            return new List<BotShooter> { new(cell, shotRange) };

        float movedWeight = (1f - HeldPositionShare) / (reachable.Count - 1);
        return reachable
            .Select(option => new BotShooter(
                option,
                shotRange,
                option == cell ? HeldPositionShare : movedWeight
            ))
            .ToList();
    }

    private bool TryGetKnownEnemyPresidentCell(int escortingTeamIndex, out Vector2Int cell)
    {
        cell = default;
        GameObject president = gameLoop.GetPresident(escortingTeamIndex);
        return president != null
            && knowledge.LastKnownCells.TryGetValue(GetStableUnitId(president), out cell);
    }

    public static List<Vector2Int> BuildEscortScreenTargets(
        Vector2Int presidentCell,
        int escortingTeamIndex
    )
    {
        return OpenFootprint(
            StepTowardExtraction(presidentCell, escortingTeamIndex, EscortScreenLeadCells),
            EscortRoleSpreadCells
        );
    }

    public static List<Vector2Int> BuildEscortInterceptTargets(
        Vector2Int presidentCell,
        int escortingTeamIndex
    )
    {
        int presidentSteps = EscortSeries.StepsToExtraction(presidentCell, escortingTeamIndex);
        List<Vector2Int> between = OpenFootprint(
                StepTowardExtraction(presidentCell, escortingTeamIndex, EscortInterceptLeadCells),
                EscortRoleSpreadCells
            )
            .Where(cell =>
                EscortSeries.StepsToExtraction(cell, escortingTeamIndex) <= presidentSteps
            )
            .ToList();
        return between.Count > 0 ? between : new List<Vector2Int> { presidentCell };
    }

    private static Vector2Int StepTowardExtraction(
        Vector2Int from,
        int escortingTeamIndex,
        int steps
    )
    {
        Vector2Int goal = NearestExtractionCell(from, escortingTeamIndex);
        int distance = GridSystem.GetGridDistance(from, goal);
        if (distance == 0 || steps <= 0)
            return from;

        float progress = Mathf.Min(1f, steps / (float)distance);
        return new Vector2Int(
            Mathf.RoundToInt(Mathf.Lerp(from.x, goal.x, progress)),
            Mathf.RoundToInt(Mathf.Lerp(from.y, goal.y, progress))
        );
    }

    private static Vector2Int NearestExtractionCell(Vector2Int from, int escortingTeamIndex)
    {
        Vector2Int nearest = from;
        int fewest = int.MaxValue;
        foreach (
            Vector2Int cell in EscortSeries
                .ExtractionCellsFor(escortingTeamIndex)
                .OrderBy(cell => cell.x)
                .ThenBy(cell => cell.y)
        )
        {
            int steps = GridSystem.GetGridDistance(from, cell);
            if (steps >= fewest)
                continue;
            fewest = steps;
            nearest = cell;
        }
        return nearest;
    }

    private static List<Vector2Int> OpenFootprint(Vector2Int centre, int radius)
    {
        HashSet<Vector2Int> walls = GameLoop.wallLayout;
        return GridSystem
            .GetSquareFootprint(centre, radius)
            .Where(cell => GridSystem.IsCellInBounds(cell) && !walls.Contains(cell))
            .ToList();
    }

    public static List<Vector2Int> GetStrategicTargets(
        GameMode gameMode,
        IEnumerable<Vector2Int> knownEnemyCells,
        int botTeamIndex = -1
    )
    {
        IEnumerable<Vector2Int> targets;
        if (gameMode == GameMode.KingOfTheHill)
            targets = GameLoop.KingOfTheHillCells;
        else if (gameMode == GameMode.EscortThePresident && botTeamIndex >= 0)
            targets = GetEscortObjectiveCells(botTeamIndex);
        else
            targets = knownEnemyCells ?? Enumerable.Empty<Vector2Int>();
        return targets.Distinct().OrderBy(cell => cell.x).ThenBy(cell => cell.y).ToList();
    }

    public static bool WouldAbandonHill(
        GameMode gameMode,
        Vector2Int start,
        Vector2Int destination
    )
    {
        return gameMode == GameMode.KingOfTheHill
            && GameLoop.KingOfTheHillCells.Contains(start)
            && !GameLoop.KingOfTheHillCells.Contains(destination);
    }

    private static IEnumerable<Vector2Int> GetEscortObjectiveCells(int botTeamIndex)
    {
        return EscortSeries.IsEscortingTeam(botTeamIndex)
            ? EscortSeries.ExtractionCellsFor(botTeamIndex)
            : EscortSeries.ExtractionCellsFor(GameLoop.GetEnemyTeamIndex(botTeamIndex));
    }

    public PathsDict CreateDodgeContribution(
        IReadOnlyCollection<GameObject> alertedUnits,
        IReadOnlyList<(GameObject unit, Vector3 square, UnitData data)> activations,
        int maxDiveRange,
        PathsDict committed
    )
    {
        DodgeContributionCount++;
        PathsDict dives = new();
        if (alertedUnits == null || alertedUnits.Count == 0)
            return dives;

        List<BotDodgeThreat> threats = activations
            .Where(activation =>
                activation.unit != null && GameLoop.GetTeamIndex(activation.unit) != TeamIndex
            )
            .Where(activation => activation.data.responseRange > 0f)
            .Select(activation => DodgeThreat(activation.unit, activation.square, activation.data))
            .ToList();

        HashSet<Vector2Int> occupied = new(
            GameLoop.GetTeamUnits(TeamIndex).Where(IsLiving).Select(GetCell)
        );
        occupied.UnionWith(visibleEnemyCells);
        List<BotShooter> shooters = GetKnownEnemyShooters();
        foreach (GameObject ally in GameLoop.GetTeamUnits(TeamIndex).Where(IsLiving))
        {
            if (!committed.TryGetValue(ally, out var order))
                continue;
            if (!order.Item1)
                occupied.UnionWith(order.Item2.Select(GridSystem.ConvertToGridCoords));
            else if (ally.GetComponent<Ability>().TryGetCasterDestination(
                order.Item2[^1], ally.GetComponent<Movement>().unitData, out Vector2Int landing))
                occupied.Add(landing);
        }

        foreach (
            GameObject unit in alertedUnits
                .Where(IsLiving)
                .Where(unit => !BotFrozenUnits.IsFrozen(unit, TeamIndex))
                .OrderBy(GetStableUnitId)
        )
        {
            Vector2Int start = GetCell(unit);
            bool hasOrder = committed.TryGetValue(unit, out var plan);
            bool casting = hasOrder && plan.Item1;
            if (hasOrder && !casting)
                occupied.ExceptWith(plan.Item2.Select(GridSystem.ConvertToGridCoords));
            occupied.Remove(start);
            List<Vector2Int> reachable = GridSystem.GetReachableCells(
                start,
                maxDiveRange,
                occupied
            );
            bool moving = hasOrder && !casting && plan.Item2.Count > 1;
            Vector2Int planned = moving ? GridSystem.ConvertToGridCoords(plan.Item2[^1]) : start;
            bool president = gameLoop.GetPresident(TeamIndex) == unit;
            bool vulnerable = unit.GetComponent<Health>()?.CurrentHealth
                <= DamagePerRisk * DodgeDanger(start, planned, threats);
            float commitment = SharedDiveCost * dives.Count + (float)random.NextDouble();
            if (!casting)
                commitment += FiringCommitment(
                    planned,
                    unit.GetComponent<Movement>().unitData.targetRange,
                    shooters.Where(enemy => visibleEnemyCells.Contains(enemy.Cell))
                );
            float PositionCost(Vector2Int cell)
            {
                float cost = shooters.Count(enemy => CanShoot(enemy, cell)) * 1.2f;
                if (WouldAbandonHill(gameLoop.Options.gameMode, planned, cell))
                    cost += 2f;
                if (president && EscortSeries.ExtractionCellsFor(TeamIndex).Contains(planned)
                    && !EscortSeries.ExtractionCellsFor(TeamIndex).Contains(cell))
                    cost += 3f;
                return cost;
            }
            Vector2Int safest = ChooseSafestDodgeCell(start, reachable, threats,
                PositionCost, casting, planned, vulnerable, commitment);
            if (safest == start)
            {
                occupied.Add(start);
                if (moving)
                    occupied.UnionWith(plan.Item2.Select(GridSystem.ConvertToGridCoords));
                continue;
            }
            List<Vector2Int> path =
                GridSystem.FindPath(start, safest, occupied) ?? new List<Vector2Int> { start };
            if (path.Count > maxDiveRange + 1)
                path = path.GetRange(0, maxDiveRange + 1);

            ReservePathCells(occupied, path);
            dives[unit] = (false, path.Select(GameLoop.gridCoordToWorld).ToList());
        }

        return dives;
    }

    private void RefreshObservation()
    {
        observationEpoch++;
        bool ignoreFog = IgnoresFog;
        HashSet<Vector2Int> visibleCells = gameLoop.GetObservableCellsForTeam(
            TeamIndex,
            ignoreFog
        );
        List<BotEnemySighting> sightings = gameLoop.GetVisibleEnemySightingsForTeam(
            TeamIndex,
            visibleCells,
            ignoreFog
        );
        if (visibleCells != null)
        {
            foreach (Vector2Int cell in visibleCells.Where(GridSystem.IsCellInBounds))
            {
                observedCells.Add(cell);
                lastObservedEpoch[cell] = observationEpoch;
            }
        }

        visibleEnemyCells.Clear();
        visibleEnemyCells.UnionWith(sightings.Select(sighting => sighting.Cell));

        enemyUnitsById.Clear();
        foreach (GameObject enemy in GameLoop.GetTeamUnits(GameLoop.GetEnemyTeamIndex(TeamIndex)))
        {
            if (enemy != null)
                enemyUnitsById[GetStableUnitId(enemy)] = enemy;
        }
        visibleEnemyUnits.Clear();
        foreach (BotEnemySighting sighting in sightings)
        {
            if (enemyUnitsById.TryGetValue(sighting.EnemyId, out GameObject enemy))
                visibleEnemyUnits[sighting.Cell] = enemy;
        }

        knowledge.Update(visibleCells, sightings);
    }

    private List<BotShooter> GetKnownEnemyShooters()
    {
        return knowledge
            .LastKnownCells.OrderBy(entry => entry.Key)
            .Select(entry => new BotShooter(
                entry.Value,
                enemyUnitsById.TryGetValue(entry.Key, out GameObject enemy)
                    ? ShotRangeOf(enemy)
                    : DefaultEnemyShotRange
            ))
            .ToList();
    }

    private static float ShotRangeOf(GameObject unit)
    {
        UnitData data = unit.GetComponent<Movement>()?.unitData;
        return unit.GetComponent<Shooting>() != null && data != null ? data.targetRange : 0f;
    }

    private float ScreenWeightOf(GameObject ally)
    {
        Health health = ally.GetComponent<Health>();
        float missing =
            health != null && health.MaxHealth > 0f
                ? 1f - health.CurrentHealth / health.MaxHealth
                : 0f;
        float weight = 1f + 1.5f * Mathf.Clamp01(missing);
        return ally == gameLoop.GetPresident(TeamIndex) ? weight * 3f : weight;
    }

    private static bool IsWithin(Vector2Int from, Vector2Int to, float range)
    {
        return (to - from).sqrMagnitude <= range * range + 0.0001f;
    }

    private void TryChooseAbility(
        IReadOnlyList<GameObject> crew,
        PathsDict routes,
        out GameObject selectedUnit,
        out Vector2Int target,
        out bool needsTarget
    )
    {
        selectedUnit = null;
        target = default;
        needsTarget = false;
        float bestValue = AbilityThreshold;
        List<BotShooter> knownEnemies = GetKnownEnemyShooters();

        foreach (GameObject unit in crew)
        {
            if (BotFrozenUnits.IsFrozen(unit, TeamIndex))
                continue;
            UnitData data = unit.GetComponent<Movement>()?.unitData;
            Ability ability = unit.GetComponent<Ability>();
            if (data == null || ability == null || unit.GetComponent<Unit>()?.CanUseAbility != true)
                continue;
            if (
                !TryEvaluateAbility(
                    unit,
                    data,
                    ability,
                    crew,
                    routes,
                    knownEnemies,
                    out Vector2Int optionTarget,
                    out bool optionNeedsTarget,
                    out float value
                )
            )
            {
                continue;
            }

            Vector2Int start = GetCell(unit);
            Vector2Int end = GridSystem.ConvertToGridCoords(routes[unit].Item2[^1]);
            Vector2Int castEnd = start;
            if (optionNeedsTarget && ability.TryGetCasterDestination(
                GameLoop.gridCoordToWorld(optionTarget), data, out Vector2Int landing))
            {
                if (WouldAbandonHill(gameLoop.Options.gameMode, start, landing)
                    || routes.Any(pair => pair.Key != unit && pair.Value.Item2.Any(
                        point => GridSystem.ConvertToGridCoords(point) == landing)))
                    continue;
                castEnd = landing;
            }

            bool gainsObjective = gameLoop.Options.IsKingOfTheHill
                && GameLoop.KingOfTheHillCells.Contains(end)
                && !GameLoop.KingOfTheHillCells.Contains(castEnd);
            if (unit == gameLoop.GetPresident(TeamIndex) && end != start)
            {
                if (EscortSeries.ExtractionCellsFor(TeamIndex).Contains(end))
                    continue;
                gainsObjective = true;
            }
            bool hasShot = visibleEnemyCells.Any(cell =>
                IsWithin(end, cell, data.targetRange) && GridSystem.HasGridLineOfSight(end, cell));
            float net = NetAbilityValue(value, data.abilityCooldownRounds, hasShot, gainsObjective);
            if (net <= bestValue)
                continue;

            bestValue = net;
            selectedUnit = unit;
            target = optionTarget;
            needsTarget = optionNeedsTarget;
        }
    }

    // The bar an ability must beat: raised right after a cast, then easing each round the crew holds back.
    public static float AbilityPatience(float threshold, int roundsSinceAbility)
    {
        return roundsSinceAbility <= 0
            ? threshold + 0.5f
            : threshold - 0.2f * Mathf.Min(roundsSinceAbility - 1, 3);
    }

    public static float NetAbilityValue(float value, int cooldown, bool hasShot, bool gainsObjective)
    {
        return value - 0.2f * cooldown - (hasShot ? LostShotPenalty : 0f) - (gainsObjective ? 1.5f : 0f);
    }

    private bool TryEvaluateAbility(
        GameObject unit,
        UnitData data,
        Ability ability,
        IReadOnlyList<GameObject> crew,
        PathsDict routes,
        IReadOnlyList<BotShooter> knownEnemies,
        out Vector2Int target,
        out bool needsTarget,
        out float value
    )
    {
        target = default;
        needsTarget = false;
        value = 0f;
        Vector2Int start = GetCell(unit);

        List<BotShooter> allies = crew.Where(ally => ally != unit)
            .Select(ally => new BotShooter(
                GridSystem.ConvertToGridCoords(routes[ally].Item2[^1]),
                ShotRangeOf(ally),
                ScreenWeightOf(ally)
            )).ToList();

        if (ability is Smoke)
        {
            if (!data.selectAbilitySquare || data.selectAbilityDirection)
                return false;
            allies.Add(new BotShooter(start, 0f, ScreenWeightOf(unit)));
            if (
                !TryChooseSmokeCenter(
                    start,
                    data.abilitySquareRange,
                    allies,
                    knownEnemies,
                    visibleEnemyCells,
                    gameLoop.ActiveSmokeCells,
                    out target,
                    out float score,
                    random
                )
            )
            {
                return false;
            }
            needsTarget = true;
            value = score * SupportBias;
            return true;
        }

        if (visibleEnemyCells.Count == 0)
            return false;

        if (ability is ShieldStance)
            return TryEvaluateShield(start, allies, out target, out needsTarget, out value);
        if (ability is Pogo)
            return TryEvaluatePogo(start, data, allies, out target, out needsTarget, out value);
        if (data.selectAbilityDirection)
            return TryEvaluateDirectional(start, data, ability, allies, out target, out needsTarget, out value);

        AbilityLineOfFire lineOfFire = ability.LineOfFire;
        if (!data.selectAbilitySquare)
        {
            if (ability is PresidentialRecall)
            {
                int attackers = knownEnemies.Count(enemy => CanShoot(enemy, start));
                value = attackers * 1.5f + ScreenWeightOf(unit) / 3f - 1f;
                return attackers > 0 && allies.Count > 0;
            }
            foreach (Vector2Int enemy in visibleEnemyCells)
            {
                if (!IsWithin(start, enemy, data.abilityRadius)
                    || !visibleEnemyUnits.TryGetValue(enemy, out GameObject victim)
                    || Physics.Linecast(unit.transform.position, victim.transform.position,
                        ShieldRush.GetEnemyShieldMask(TeamIndex)))
                    continue;
                if (ability is ArcSurge surge)
                {
                    Vector3 from = GameLoop.gridCoordToWorld(start);
                    Vector3 to = GameLoop.gridCoordToWorld(enemy);
                    bool inner = surge.RingDamage(from, to, data.abilityRadius) == ArcSurge.InnerRingDamage;
                    value += (inner ? 2.8f : 1.3f) * ArcSurge.DamageMultiplier(from, to);
                }
                else
                    value += 1.3f;
            }
            value *= DamageBias;
            return value > 0f;
        }

        needsTarget = true;
        if (data.responseDistLine)
        {
            IEnumerable<Vector2Int> aims = OrderAimCandidates(start, visibleEnemyCells, lineOfFire);
            if (ability is AreaLock)
                aims = aims.Concat(InterceptionCells(visibleEnemyCells, allies)).Distinct();
            foreach (Vector2Int aim in aims)
            {
                if (aim == start || GridDistance(start, aim) > data.abilitySquareRange)
                    continue;
                float score = 0f;
                if (ability is BunkerBuster rocket)
                {
                    Vector3 origin = rocket.GetLaunchPoint();
                    Vector3 impact = rocket.ResolveWallImpactPoint(GameLoop.gridCoordToWorld(aim));
                    Vector3 ray = impact - origin;
                    if (ray.sqrMagnitude <= Mathf.Epsilon)
                        continue;

                    float distance = ray.magnitude;
                    bool directHit = false;
                    foreach (GameObject enemy in visibleEnemyUnits.Values)
                    {
                        Collider body = enemy.GetComponent<Collider>();
                        if (body == null || !body.Raycast(new Ray(origin, ray), out RaycastHit hit, distance))
                            continue;
                        distance = hit.distance;
                        directHit = true;
                    }
                    if (!directHit)
                        continue;

                    impact = origin + ray.normalized * Mathf.Max(0f, distance - 0.01f);
                    int hits = visibleEnemyUnits.Values.Count(enemy =>
                        BlastReaches(impact, enemy, data.abilityRadius));
                    score = hits > 0 ? 2.4f + 1.6f * (hits - 1) : 0f;
                }
                else if (ability is SuppressingFire)
                {
                    foreach (BotShooter enemy in knownEnemies)
                    {
                        if (!visibleEnemyUnits.TryGetValue(enemy.Cell, out GameObject victim)
                            || !InBarrage(start, aim, enemy.Cell, data.bulletRange))
                            continue;
                        Vector3 ray = victim.transform.position - unit.transform.position;
                        ray.y = 0f;
                        if (ProjectileHits(unit, data, ray, true).Contains(victim))
                            score += LanePressure(enemy, allies);
                    }
                }
                else
                {
                    Vector3 origin = unit.transform.position;
                    Vector3 end = GameLoop.gridCoordToWorld(aim);
                    end.y = origin.y;
                    if (!InFireLane(start, aim - start, aim, 0.5f)
                        || Physics.Linecast(origin, end, CoverMask)
                        || gameLoop.DoesWorldSegmentCrossActiveSmoke(origin, end))
                        continue;
                    if (!visibleEnemyCells.Contains(aim))
                        score = 3.2f;
                    else
                    {
                        BotShooter enemy = knownEnemies.FirstOrDefault(entry => entry.Cell == aim);
                        score = LanePressure(enemy, allies);
                    }
                }
                if (score > value)
                {
                    value = score;
                    target = aim;
                }
            }
            value *= DamageBias;
            return value > 0f;
        }

        bool leap = ability is ShatterLeap;
        var escapes = visibleEnemyCells.ToDictionary(cell => cell,
            cell => GridSystem.GetReachableCells(cell, data.diveRange));
        for (int x = 0; x < GridSystem.ColumnCount; x++)
        for (int y = 0; y < GridSystem.RowCount; y++)
        {
            Vector2Int aim = new(x, y);
            if (GridDistance(start, aim) > data.abilitySquareRange || GameLoop.wallLayout.Contains(aim))
                continue;
            if (leap && (visibleEnemyCells.Contains(aim) || allies.Any(ally => ally.Cell == aim)
                || WouldAbandonHill(gameLoop.Options.gameMode, start, aim)))
                continue;
            float score = 0f;
            foreach (Vector2Int enemy in visibleEnemyCells)
            {
                if (!IsWithin(aim, enemy, data.abilityRadius))
                    continue;
                if (!leap && (!visibleEnemyUnits.TryGetValue(enemy, out GameObject victim)
                    || !BlastReaches(GameLoop.gridCoordToWorld(aim) + Helper.heightOffset(unit.transform),
                        victim, data.abilityRadius)))
                    continue;
                score += 1.5f;
                if (!leap)
                    score += EscapePressure(aim, data.abilityRadius, escapes[enemy], allies);
                else if (allies.Any(ally => CanShoot(ally, enemy)))
                    score += 0.8f;
                if (gameLoop.Options.IsKingOfTheHill && GameLoop.KingOfTheHillCells.Contains(enemy))
                    score += 1f;
                if (leap && !GridSystem.HasGridLineOfSight(start, enemy))
                    score += 1.2f;
                if (aim == enemy)
                    score += 0.25f;
            }
            if (leap)
                score -= 0.8f * knownEnemies.Count(enemy =>
                    !IsWithin(aim, enemy.Cell, data.abilityRadius) && CanShoot(enemy, aim));
            if (score > value)
            {
                value = score;
                target = aim;
            }
        }
        value *= DamageBias;
        return value > 0f;
    }

    private int CoverMask => LayerMask.GetMask("Walls") | ShieldRush.GetEnemyShieldMask(TeamIndex);

    private static float LanePressure(BotShooter enemy, List<BotShooter> allies)
    {
        float pressure = allies.Where(ally => CanShoot(enemy, ally.Cell))
            .Select(ally => ally.Weight).DefaultIfEmpty().Max();
        return 1.4f + Mathf.Min(2f, pressure);
    }

    public static bool BlastHasClearPath(Vector3 origin, Vector3 point, float radius, int coverMask)
    {
        return Vector3.Distance(origin, point) <= radius * GameLoop.cellSize
            && !Physics.Linecast(origin, point, coverMask);
    }

    private bool BlastReaches(Vector3 origin, GameObject victim, float radius)
    {
        Vector3 point = victim.transform.position;
        if (!BlastHasClearPath(origin, point, radius, CoverMask))
            return false;
        Ray ray = new(origin, point - origin);
        foreach (GameObject other in visibleEnemyUnits.Values)
        {
            if (other != victim && other.TryGetComponent(out Collider body)
                && body.Raycast(ray, out _, Vector3.Distance(origin, point)))
                return false;
        }
        return true;
    }

    private IEnumerable<GameObject> ProjectileHits(GameObject caster, UnitData data, Vector3 direction,
        bool barrage)
    {
        GameObject prefab = TeamIndex == GameLoop.HostTeamIndex ? data.blueBulletPrefab : data.redBulletPrefab;
        float radius = Shooting.GetProjectileCollisionRadius(prefab);
        int enemyLayer = LayerMask.GetMask(GameLoop.GetTeamName(GameLoop.GetEnemyTeamIndex(TeamIndex)));
        Vector3 origin = caster.transform.position;
        float range = data.bulletRange * GameLoop.cellSize;
        return TraceProjectiles(origin, direction, range, radius, CoverMask, enemyLayer,
            visibleEnemyUnits.Values, barrage);
    }

    public static IEnumerable<GameObject> TraceProjectiles(
        Vector3 origin, Vector3 direction, float range, float radius, int coverMask,
        int enemyLayer, ICollection<GameObject> visible, bool barrage
    )
    {
        int mask = coverMask | enemyLayer;
        RaycastHit[] hits = radius > 0f
            ? Physics.SphereCastAll(origin, radius, direction.normalized, range, mask, QueryTriggerInteraction.Ignore)
            : Physics.RaycastAll(origin, direction.normalized, range, mask, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits.OrderBy(hit => hit.distance))
        {
            GameObject obstacle = hit.collider.gameObject;
            if ((enemyLayer & (1 << obstacle.layer)) != 0)
            {
                if (!visible.Contains(obstacle))
                    continue;
                yield return obstacle;
                if (!barrage)
                    continue;
            }
            if (barrage && obstacle.layer == LayerMask.NameToLayer("Walls"))
            {
                Vector2Int wall = GridSystem.ConvertToGridCoords(hit.collider.bounds.center);
                Vector2Int offset = wall - GridSystem.ConvertToGridCoords(origin);
                if (Mathf.Abs(offset.x) <= 1 && Mathf.Abs(offset.y) <= 1)
                    continue;
            }
            yield break;
        }
    }

    public static IEnumerable<Vector2Int> InterceptionCells(
        IReadOnlyCollection<Vector2Int> enemies,
        IReadOnlyList<BotShooter> allies
    )
    {
        foreach (BotShooter ally in allies)
        {
            foreach (Vector2Int enemy in enemies)
            {
                if (GridDistance(enemy, ally.Cell) <= 2
                    || !enemies.Any(other => other != enemy && CanShoot(ally, other)))
                    continue;
                List<Vector2Int> route = GridSystem.FindPath(enemy, ally.Cell);
                if (route != null && route.Count > 2 && !allies.Any(other => other.Cell == route[1]))
                    yield return route[1];
            }
        }
    }

    public static float EscapePressure(
        Vector2Int aim, float radius, IEnumerable<Vector2Int> reachable, IReadOnlyList<BotShooter> allies
    )
    {
        int exits = 0;
        int covered = 0;
        foreach (Vector2Int cell in reachable)
        {
            if (IsWithin(aim, cell, radius))
                continue;
            exits++;
            if (allies.Any(ally => CanShoot(ally, cell)))
                covered++;
        }
        return exits == 0 ? 1.6f : 1.4f * covered / exits;
    }

    private static bool CanShoot(BotShooter shooter, Vector2Int cell) =>
        shooter.ShotRange > 0f && IsWithin(shooter.Cell, cell, shooter.ShotRange)
        && GridSystem.HasGridLineOfSight(shooter.Cell, cell);

    internal static bool InFireLane(Vector2Int start, Vector2 direction, Vector2Int cell, float width)
    {
        Vector2 offset = cell - start;
        float along = Vector2.Dot(offset, direction.normalized);
        return along > 0f && (offset - along * direction.normalized).sqrMagnitude <= width * width
            && GridSystem.HasGridLineOfSight(start, cell);
    }

    public static bool InBarrage(Vector2Int start, Vector2Int aim, Vector2Int cell, float range)
    {
        return cell != start && aim != start && IsWithin(start, cell, range)
            && Vector2.Angle(aim - start, cell - start) <= SuppressingFire.BarrageSpreadDegrees
            && !GridSystem.DoesCellSegmentCrossCells(start, cell, GameLoop.wallLayout
                .Where(wall => Mathf.Abs(wall.x - start.x) > 1 || Mathf.Abs(wall.y - start.y) > 1)
                .ToHashSet());
    }

    public static bool InVolley(Vector2Int start, Vector2Int direction, Vector2Int cell, float range)
    {
        return IsWithin(start, cell, range)
            && TripleVolley.ComputeFanDirections(new Vector3(direction.x, 0, direction.y))
                .Any(ray => InFireLane(start, new Vector2(ray.x, ray.z), cell, 0.5f));
    }

    private bool TryEvaluateDirectional(
        Vector2Int start,
        UnitData data,
        Ability ability,
        List<BotShooter> allies,
        out Vector2Int target,
        out bool needsTarget,
        out float value
    )
    {
        target = default;
        needsTarget = true;
        value = 0f;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            Vector2Int direction = new(dx, dy);
            if (direction == Vector2Int.zero || !GridSystem.IsCellInBounds(start + direction))
                continue;
            float score;
            if (ability is TripleVolley)
            {
                HashSet<GameObject> hits = new();
                foreach (Vector3 ray in TripleVolley.ComputeFanDirections(new Vector3(dx, 0f, dy)))
                    hits.UnionWith(ProjectileHits(ability.gameObject, data, ray, false));
                score = 1.45f * hits.Count;
            }
            else
            {
                Vector2Int end = GridSystem.GetDirectionalDestination(
                    start, direction, data.abilityFixedDistance, GameLoop.wallLayout);
                if (end == start || WouldAbandonHill(gameLoop.Options.gameMode, start, end))
                    continue;
                int hits = DashRush.GetSweptCells(start, end, direction).Count(visibleEnemyCells.Contains);
                if (hits == 0)
                    continue;
                score = 2.6f * hits + 0.5f * allies.Count(ally => IsWithin(end, ally.Cell, ally.ShotRange));
            }
            if (score > value)
            {
                value = score;
                target = start + direction;
            }
        }
        value *= DamageBias;
        return value > 0f;
    }

    private bool TryEvaluateShield(
        Vector2Int start,
        List<BotShooter> allies,
        out Vector2Int target,
        out bool needsTarget,
        out float value
    )
    {
        target = default;
        needsTarget = false;
        value = 0f;
        List<Vector2Int> shooters = visibleEnemyCells
            .Where(cell =>
                IsWithin(
                    cell,
                    start,
                    (visibleEnemyUnits.TryGetValue(cell, out GameObject enemy)
                        ? ShotRangeOf(enemy)
                        : DefaultEnemyShotRange) + SmokeThreatStepAllowance
                )
                && GridSystem.HasGridLineOfSight(cell, start)
            )
            .ToList();
        if (shooters.Count == 0)
            return false;

        float bestCovered = 0;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                Vector2Int direction = new(dx, dy);
                if (direction == Vector2Int.zero || !GridSystem.IsCellInBounds(start + direction))
                    continue;
                Vector2 facing = ((Vector2)direction).normalized;
                float covered = 0f;
                foreach (Vector2Int shooter in shooters)
                {
                    if (Vector2.Dot(((Vector2)(shooter - start)).normalized, facing) <= 0.7f)
                        continue;
                    covered += 1f + allies.Where(ally =>
                        InFireLane(shooter, ally.Cell - shooter, start, 0.75f)
                        && Vector2.Dot(ally.Cell - start, facing) <= 0f
                        && IsWithin(shooter, ally.Cell, visibleEnemyUnits.TryGetValue(shooter, out GameObject enemy) ? ShotRangeOf(enemy) : 0f))
                        .Sum(ally => ally.Weight);
                }
                if (covered <= bestCovered)
                    continue;
                bestCovered = covered;
                target = start + direction;
            }
        }
        if (bestCovered == 0)
            return false;

        needsTarget = true;
        value = (1.5f * bestCovered) * SupportBias;
        return true;
    }

    private bool TryEvaluatePogo(
        Vector2Int start,
        UnitData data,
        IReadOnlyList<BotShooter> allies,
        out Vector2Int target,
        out bool needsTarget,
        out float value
    )
    {
        target = default;
        needsTarget = false;
        value = 0f;
        HashSet<Vector2Int> occupied = new(allies.Select(ally => ally.Cell).Concat(visibleEnemyCells)) { start };
        bool alreadyHasShot = visibleEnemyCells.Any(cell =>
            IsWithin(start, cell, data.targetRange) && GridSystem.HasGridLineOfSight(start, cell)
        );
        float bestScore = float.NegativeInfinity;

        foreach (KeyValuePair<Vector2Int, GameObject> quarry in visibleEnemyUnits)
        {
            bool supported = allies.Any(ally => CanShoot(ally, quarry.Key));
            Vector2 enemyFacing = new(
                quarry.Value.transform.forward.x,
                quarry.Value.transform.forward.z
            );
            for (int column = 0; column < GridSystem.ColumnCount; column++)
            {
                for (int row = 0; row < GridSystem.RowCount; row++)
                {
                    Vector2Int landing = new(column, row);
                    float distance = Vector2.Distance(landing, quarry.Key);
                    if (
                        distance < 2f
                        || !IsWithin(landing, quarry.Key, data.targetRange)
                        || GridDistance(start, landing) > data.abilitySquareRange
                        || occupied.Contains(landing)
                        || GameLoop.wallLayout.Contains(landing)
                        || WouldAbandonHill(gameLoop.Options.gameMode, start, landing)
                        || !GridSystem.HasGridLineOfSight(landing, quarry.Key)
                    )
                    {
                        continue;
                    }

                    bool behind = Vector2.Dot(enemyFacing, landing - quarry.Key) < 0f;
                    int exposure = visibleEnemyUnits.Count(other =>
                        other.Key != quarry.Key
                        && IsWithin(other.Key, landing, ShotRangeOf(other.Value))
                        && GridSystem.HasGridLineOfSight(other.Key, landing)
                    );
                    float score =
                        (behind ? 1.5f : 0f)
                        - 0.6f * exposure
                        + (1f - HealthFractionAt(quarry.Key))
                        + (supported ? 0.5f : 0f);
                    if (score <= bestScore)
                        continue;
                    bestScore = score;
                    target = landing;
                }
            }
        }

        if (float.IsNegativeInfinity(bestScore))
            return false;

        needsTarget = true;
        value = (alreadyHasShot ? 0.5f : 1.5f) + Mathf.Max(0f, bestScore);
        return true;
    }

    // Required line drops walled cells; preferred line only breaks distance ties, since abilitySquareRange can exceed an ability's effect range.
    public static IEnumerable<Vector2Int> OrderAimCandidates(
        Vector2Int casterCell,
        IEnumerable<Vector2Int> enemyCells,
        AbilityLineOfFire lineOfFire
    )
    {
        return enemyCells
            .Where(cell => HasUsableLineOfFire(casterCell, cell, lineOfFire))
            .OrderBy(cell => GridDistance(casterCell, cell))
            .ThenByDescending(cell =>
                lineOfFire == AbilityLineOfFire.Preferred
                && GridSystem.HasGridLineOfSight(casterCell, cell)
            )
            .ThenBy(cell => cell.x)
            .ThenBy(cell => cell.y);
    }

    // A preferred line still fires through walls; it only scores worse in OrderAimCandidates.
    public static bool HasUsableLineOfFire(
        Vector2Int casterCell,
        Vector2Int target,
        AbilityLineOfFire lineOfFire
    )
    {
        return lineOfFire != AbilityLineOfFire.Required
            || GridSystem.HasGridLineOfSight(casterCell, target);
    }

    public static bool TryChooseSmokeCenter(
        Vector2Int casterCell,
        int castRange,
        IEnumerable<BotShooter> allies,
        IEnumerable<BotShooter> knownEnemies,
        IEnumerable<Vector2Int> currentlyVisibleEnemyCells,
        IEnumerable<Vector2Int> activeSmokeCells,
        out Vector2Int selectedCenter,
        out float selectedScore,
        System.Random random = null
    )
    {
        List<BotShooter> allyList = (allies ?? Enumerable.Empty<BotShooter>())
            .Where(ally => GridSystem.IsCellInBounds(ally.Cell))
            .ToList();
        List<BotShooter> enemyList = (knownEnemies ?? Enumerable.Empty<BotShooter>())
            .Where(enemy => GridSystem.IsCellInBounds(enemy.Cell))
            .ToList();
        List<Vector2Int> visibleEnemies = (
            currentlyVisibleEnemyCells ?? Enumerable.Empty<Vector2Int>()
        )
            .Where(GridSystem.IsCellInBounds)
            .Distinct()
            .ToList();
        HashSet<Vector2Int> existingSmoke = new(
            (activeSmokeCells ?? Enumerable.Empty<Vector2Int>()).Where(GridSystem.IsCellInBounds)
        );

        selectedCenter = default;
        selectedScore = 0f;
        if (!GridSystem.IsCellInBounds(casterCell) || allyList.Count == 0 || enemyList.Count == 0)
            return false;

        List<(Vector2Int enemy, Vector2Int ally, float weight)> threatLanes = new();
        foreach (BotShooter enemy in enemyList)
        {
            foreach (BotShooter ally in allyList)
            {
                if (
                    IsWithin(enemy.Cell, ally.Cell, enemy.ShotRange + SmokeThreatStepAllowance)
                    && IsOpenShotLine(enemy.Cell, ally.Cell, existingSmoke)
                )
                {
                    threatLanes.Add((enemy.Cell, ally.Cell, ally.Weight));
                }
            }
        }
        if (threatLanes.Count == 0)
            return false;

        List<(Vector2Int ally, Vector2Int enemy)> ownShots = new();
        foreach (Vector2Int enemyCell in visibleEnemies)
        {
            foreach (BotShooter ally in allyList)
            {
                if (
                    IsWithin(ally.Cell, enemyCell, ally.ShotRange)
                    && IsOpenShotLine(ally.Cell, enemyCell, existingSmoke)
                )
                {
                    ownShots.Add((ally.Cell, enemyCell));
                }
            }
        }

        List<(Vector2Int center, float score)> scored = new();
        int legalCastRange = Mathf.Max(0, castRange);
        for (int column = 0; column < GridSystem.ColumnCount; column++)
        {
            for (int row = 0; row < GridSystem.RowCount; row++)
            {
                Vector2Int center = new(column, row);
                if (
                    GridDistance(casterCell, center) > legalCastRange
                    || GameLoop.wallLayout.Contains(center)
                )
                {
                    continue;
                }

                HashSet<Vector2Int> footprint = new(
                    GridSystem.GetBoardSquareFootprint(center, Smoke.FootprintRadius)
                );
                float score =
                    threatLanes
                        .Where(lane =>
                            GridSystem.DoesCellSegmentCrossCells(lane.enemy, lane.ally, footprint)
                        )
                        .Sum(lane => lane.weight)
                    - LostShotPenalty
                        * ownShots.Count(shot =>
                            GridSystem.DoesCellSegmentCrossCells(shot.ally, shot.enemy, footprint)
                        );
                if (score >= MinimumSmokeScore)
                    scored.Add((center, score));
            }
        }
        if (scored.Count == 0)
            return false;

        float best = scored.Max(option => option.score);
        List<(Vector2Int center, float score)> contenders = scored
            .Where(option => option.score >= best - (random == null ? 0f : 0.25f))
            .ToList();
        (selectedCenter, selectedScore) =
            random == null ? contenders[0] : contenders[random.Next(contenders.Count)];
        return true;
    }

    private static bool IsOpenShotLine(
        Vector2Int start,
        Vector2Int end,
        ISet<Vector2Int> activeSmokeCells
    )
    {
        return start != end
            && GridSystem.HasGridLineOfSight(start, end)
            && !GridSystem.DoesCellSegmentCrossCells(start, end, activeSmokeCells);
    }

    public static List<Vector2Int> BuildMovementPath(
        Vector2Int start,
        IEnumerable<Vector2Int> targetCells,
        ISet<Vector2Int> currentlyVisibleEnemyCells,
        ISet<Vector2Int> blockedCells,
        int maxSteps,
        IEnumerable<Vector2Int> observedCells = null,
        IReadOnlyDictionary<Vector2Int, int> observationEpochs = null,
        System.Random random = null
    )
    {
        List<(List<Vector2Int> path, bool isVisibleEnemy)> routes = new();
        foreach (
            Vector2Int candidate in (targetCells ?? Enumerable.Empty<Vector2Int>())
                .Distinct()
                .OrderBy(cell => cell.x)
                .ThenBy(cell => cell.y)
        )
        {
            bool isVisibleEnemy =
                currentlyVisibleEnemyCells != null
                && currentlyVisibleEnemyCells.Contains(candidate);
            if (
                candidate != start
                && blockedCells != null
                && blockedCells.Contains(candidate)
                && !isVisibleEnemy
            )
            {
                continue;
            }

            List<Vector2Int> path = GridSystem.FindPath(start, candidate, blockedCells);
            if (path != null)
                routes.Add((path, isVisibleEnemy));
        }

        List<Vector2Int> bestPath = null;
        bool stopShortOfBestTarget = false;
        if (routes.Count > 0)
        {
            (bestPath, stopShortOfBestTarget) = PickNearBest(
                routes,
                route => route.path.Count,
                random,
                RandomRouteSlack
            );
        }
        else
        {
            bestPath = FindExplorationPath(
                start,
                observedCells,
                observationEpochs,
                blockedCells,
                random
            );
        }

        if (bestPath == null || bestPath.Count == 0)
            return new List<Vector2Int> { start };

        int availableSteps = bestPath.Count - 1;
        if (stopShortOfBestTarget)
            availableSteps = Mathf.Max(0, availableSteps - 1);

        int steps = Mathf.Min(Mathf.Max(0, maxSteps), availableSteps);
        return bestPath.GetRange(0, steps + 1);
    }

    // Options must arrive in deterministic order; with random, any option within slack of the best may be picked.
    private static T PickNearBest<T>(
        IReadOnlyList<T> options,
        Func<T, int> cost,
        System.Random random,
        int slack
    )
    {
        int best = options.Min(cost);
        List<T> contenders = options
            .Where(option => cost(option) <= best + (random == null ? 0 : slack))
            .ToList();
        return random == null ? contenders[0] : contenders[random.Next(contenders.Count)];
    }

    public static void ReservePathCells(
        ISet<Vector2Int> reservedCells,
        IEnumerable<Vector2Int> path
    )
    {
        if (reservedCells == null || path == null)
            return;

        foreach (Vector2Int cell in path)
            reservedCells.Add(cell);
    }

    private static List<Vector2Int> FindExplorationPath(
        Vector2Int start,
        IEnumerable<Vector2Int> observedCells,
        IReadOnlyDictionary<Vector2Int, int> observationEpochs,
        ISet<Vector2Int> blockedCells,
        System.Random random
    )
    {
        HashSet<Vector2Int> observed = new(
            (observedCells ?? Enumerable.Empty<Vector2Int>()).Where(GridSystem.IsCellInBounds)
        );
        List<Vector2Int> unobserved = new();
        List<Vector2Int> frontier = new();

        for (int column = 0; column < GridSystem.ColumnCount; column++)
        {
            for (int row = 0; row < GridSystem.RowCount; row++)
            {
                Vector2Int candidate = new(column, row);
                if (
                    candidate == start
                    || GameLoop.wallLayout.Contains(candidate)
                    || observed.Contains(candidate)
                    || (blockedCells != null && blockedCells.Contains(candidate))
                )
                {
                    continue;
                }

                unobserved.Add(candidate);
                if (observed.Count == 0 || observed.Any(cell => GridDistance(cell, candidate) == 1))
                {
                    frontier.Add(candidate);
                }
            }
        }

        IReadOnlyList<Vector2Int> candidates;
        bool preferLongestPath = observed.Count == 0;
        bool patrolObservedCells = false;
        if (frontier.Count > 0)
        {
            candidates = frontier;
        }
        else if (unobserved.Count > 0)
        {
            candidates = unobserved;
        }
        else
        {
            // Patrol the least recently observed region so full coverage never idles the bot.
            patrolObservedCells = true;
            candidates = observed
                .Where(cell =>
                    cell != start
                    && !GameLoop.wallLayout.Contains(cell)
                    && (blockedCells == null || !blockedCells.Contains(cell))
                )
                .OrderBy(cell => cell.x)
                .ThenBy(cell => cell.y)
                .ToList();
        }

        List<(List<Vector2Int> path, int epoch)> routes = new();
        foreach (Vector2Int candidate in candidates)
        {
            List<Vector2Int> path = GridSystem.FindPath(start, candidate, blockedCells);
            if (path == null)
                continue;
            routes.Add(
                (
                    path,
                    observationEpochs != null && observationEpochs.TryGetValue(candidate, out int epoch)
                        ? epoch
                        : int.MinValue
                )
            );
        }
        if (routes.Count == 0)
            return null;

        if (patrolObservedCells)
        {
            int stalest = routes.Min(route => route.epoch);
            routes = routes.Where(route => route.epoch == stalest).ToList();
        }

        return PickNearBest(
                routes,
                route => preferLongestPath ? -route.path.Count : route.path.Count,
                random,
                RandomExplorationSlack
            )
            .path;
    }

    private static BotDodgeThreat DodgeThreat(GameObject caster, Vector3 square, UnitData data)
    {
        Vector2Int start = GetCell(caster);
        Vector2Int aim = GridSystem.ConvertToGridCoords(square);
        Ability ability = caster.GetComponent<Ability>();
        if (ability is TripleVolley)
            return new BotDodgeThreat(cell => InVolley(start, aim - start, cell, data.bulletRange) ? 2f : 0f);
        if (ability is SuppressingFire)
            return new BotDodgeThreat(cell => InBarrage(start, aim, cell, data.bulletRange) ? 3f : 0f);
        if (ability is BunkerBuster rocket)
        {
            Vector3 impact = rocket.ResolvePlannedImpactPoint(square);
            impact.y = 0f;
            return new BotDodgeThreat(cell =>
                Vector3.Distance(impact, GameLoop.gridCoordToWorld(cell)) <= data.abilityRadius * GameLoop.cellSize
                    ? 4f : 0f);
        }
        if (ability is ArcSurge surge)
            return new BotDodgeThreat(cell => IsWithin(start, cell, data.abilityRadius)
                ? surge.DamageAt(GameLoop.gridCoordToWorld(start), GameLoop.gridCoordToWorld(cell),
                    data.abilityRadius) / 25f : 0f);
        return new BotDodgeThreat(data.responseDistLine, start, aim,
            data.responseDistLine ? data.responseRange : data.abilityRadius);
    }

    private static float DodgeDanger(
        Vector2Int start,
        Vector2Int planned,
        IReadOnlyList<BotDodgeThreat> threats
    )
    {
        float current = threats.Sum(threat => threat.Risk(start));
        return planned == start
            ? current
            : Mathf.Max(current * 0.5f, threats.Sum(threat => threat.Risk(planned)));
    }

    // What a dive gives up: the shot from this cell, worth most when the enemy in it can shoot back.
    public static float FiringCommitment(
        Vector2Int cell,
        float shotRange,
        IEnumerable<BotShooter> visibleEnemies
    )
    {
        float commitment = 0f;
        foreach (BotShooter enemy in visibleEnemies)
        {
            if (!CanShoot(new BotShooter(cell, shotRange), enemy.Cell))
                continue;
            commitment = Mathf.Max(
                commitment,
                CanShoot(enemy, cell) ? DuelCommitment : FreeShotCommitment
            );
        }
        return commitment;
    }

    public static Vector2Int ChooseSafestDodgeCell(
        Vector2Int start,
        IEnumerable<Vector2Int> reachableCells,
        IReadOnlyList<BotDodgeThreat> threats,
        Func<Vector2Int, float> positionCost,
        bool casting = false,
        Vector2Int? plannedEnd = null,
        bool vulnerable = false,
        float commitment = 0f
    )
    {
        float Risk(Vector2Int cell) => threats.Sum(threat => threat.Risk(cell));
        Vector2Int planned = plannedEnd ?? start;
        float danger = DodgeDanger(start, planned, threats);
        if (danger <= 0f)
            return start;

        Vector2Int best = start;
        float bestCost = danger + positionCost(planned) + (vulnerable ? 2f : 0f);
        foreach (Vector2Int cell in reachableCells)
        {
            if (cell == start)
                continue;
            float risk = Risk(cell);
            if (risk >= danger)
                continue;
            float cost = risk + (vulnerable && risk > 0f ? 2f : 0f) + positionCost(cell)
                + (casting ? 2f : 0.6f) + commitment
                + 0.15f * GridDistance(start, cell);
            if (cost >= bestCost)
                continue;
            bestCost = cost;
            best = cell;
        }
        return best;
    }

    private static int GridDistance(Vector2Int left, Vector2Int right)
    {
        return Mathf.Abs(left.x - right.x) + Mathf.Abs(left.y - right.y);
    }

    private static bool IsLiving(GameObject unit)
    {
        if (unit == null || !unit.activeInHierarchy)
            return false;
        Health health = unit.GetComponent<Health>();
        return health == null || health.IsAlive;
    }

    private static Vector2Int GetCell(GameObject unit)
    {
        return GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
    }

    private static ulong GetStableUnitId(GameObject unit)
    {
        NetworkObject networkObject = unit != null ? unit.GetComponent<NetworkObject>() : null;
        return networkObject != null && networkObject.IsSpawned
            ? networkObject.NetworkObjectId
            : (unit != null ? unit.GetEntityId().GetRawData() : 0UL);
    }
}
