using System;
using System.Collections.Generic;
using UnityEngine;

// Attached by GameLoop only on the loopback host, so it reads server state and the local planner directly instead of through RPCs.
public class TutorialDirector : MonoBehaviour
{
    public enum Cue
    {
        None,
        DrawRoute,
        LockIn,
        UseAbility,
        PickTarget,
        Dodge,
        DismissLesson,
    }

    public const string AutoShootLesson = "Units fire once they stop";
    public const string EnemyDodgedLesson = "Abilities force enemies to move";
    public static string ClosingLesson =>
        $"Real matches are {RosterRules.UnitsPerPlayer} v {RosterRules.UnitsPerPlayer}";

    public static TutorialDirector Current { get; private set; }

    public Cue ActiveCue { get; private set; }

    private enum Stage
    {
        Move,
        Ability,
        Dodge,
        Closing,
        Done,
    }

    private const int MaxRoundsWaitingToThrow = 3;

    private const int PreferredApproachDistance = 3;

    private Stage stage = Stage.Move;
    private GameLoop.Phase? lastPhase;
    private string activeLesson = string.Empty;
    private bool playerQueuedAbility;
    private bool enemyWasAlerted;
    private bool playerWasAlerted;
    private bool hudPrepared;
    private int roundsWaitingToThrow;
    private Vector2Int incomingBlastCell;
    private float incomingBlastRadius;
    private readonly List<Vector3> guideRoute = new();
    private (Cue cue, Vector2Int player, Vector2Int enemy) guideRouteKey;
    private bool guideRouteValid;
    private bool guideRouteSearched;

    private void OnEnable()
    {
        Current = this;
    }

    private void OnDisable()
    {
        GameHUDController.Instance?.TutorialGuide?.Hide();
        if (Current == this)
            Current = null;
    }

    private void Update()
    {
        if (!TutorialSession.IsActive)
        {
            ApplyCue(Cue.None);
            return;
        }

        PrepareHud();

        GameLoop.Phase phase = GameLoop.currentPhase;
        if (phase != lastPhase)
        {
            OnPhaseEntered(phase);
            lastPhase = phase;
        }

        if (phase == GameLoop.Phase.Planning)
            playerQueuedAbility |= HasQueuedAbility();
        else if (phase == GameLoop.Phase.Dodging)
            LatchDodgeAlerts();

        ApplyCue(ResolveCue(phase));
    }

    // The HUD appears on its own schedule relative to the match spawn, so this applies on the first frame it exists.
    private void PrepareHud()
    {
        if (hudPrepared)
            return;

        GameHUDController hud = GameHUDController.Instance;
        if (hud == null)
            return;

        hud.SuppressTimer(true);
        hud.SetFieldedCardCount(TutorialSession.UnitsPerTeam);
        hud.ShowExitMatch("Exit tutorial", LeaveTutorial);
        hudPrepared = true;
    }

    // Not marked completed; the title screen ends the session on arrival.
    private static void LeaveTutorial()
    {
        GameHUDController.Instance?.TutorialGuide?.Hide();
        GameHUDController.Instance?.SetLessonPopup(string.Empty);
        GameLoop.Instance?.ExitToMainMenu();
    }

    private void OnPhaseEntered(GameLoop.Phase phase)
    {
        switch (phase)
        {
            case GameLoop.Phase.Planning:
                playerQueuedAbility = false;
                enemyWasAlerted = false;
                playerWasAlerted = false;
                if (stage == Stage.Closing)
                    ShowLesson(ClosingLesson);
                break;

            case GameLoop.Phase.Dodging:
                LatchDodgeAlerts();
                break;

            case GameLoop.Phase.Executing:
                // A dodge window can open and close without surfacing to Update, so the round record is re-read here.
                LatchDodgeAlerts();
                ShowLesson(ExecutionLesson());
                AdvanceStage();
                break;
        }
    }

    private void OnClosingLessonDismissed()
    {
        activeLesson = string.Empty;
        stage = Stage.Done;
        GameLoop.Instance?.FinishTutorial();
    }

    private Cue ResolveCue(GameLoop.Phase phase)
    {
        bool canEdit = PlanMovement.Instance?.CanEditPlan == true;
        switch (phase)
        {
            case GameLoop.Phase.Planning:
                if (!string.IsNullOrEmpty(activeLesson))
                    return Cue.DismissLesson;
                return canEdit ? PlanningCue() : Cue.None;

            case GameLoop.Phase.Dodging:
                return stage == Stage.Dodge && playerWasAlerted && canEdit ? Cue.Dodge : Cue.None;

            default:
                return Cue.None;
        }
    }

    private Cue PlanningCue()
    {
        switch (stage)
        {
            case Stage.Move:
                return HasQueuedAbility() ? Cue.LockIn : MovementCue();

            case Stage.Ability:
                if (!IsEnemyWithinAbilityReach())
                    return MovementCue();
                if (!TryGetLocalPlan(out (bool ability, List<Vector3> cells) plan) || !plan.ability)
                    return Cue.UseAbility;
                return plan.cells.Count >= 2 ? Cue.LockIn : Cue.PickTarget;

            case Stage.Dodge:
                return Cue.LockIn;

            default:
                return Cue.None;
        }
    }

    private Cue MovementCue()
    {
        return TryGetLocalPlan(out (bool ability, List<Vector3> cells) plan)
            && !plan.ability
            && plan.cells.Count > 1
            && RouteClosesOnEnemy(plan.cells)
            ? Cue.LockIn
            : Cue.DrawRoute;
    }

    private void ApplyCue(Cue cue)
    {
        ActiveCue = cue;
        GameHUDController hud = GameHUDController.Instance;
        TutorialGuide guide = hud != null ? hud.TutorialGuide : null;
        if (guide == null)
            return;

        if (cue == Cue.DrawRoute && !TryGetGuideRoute(cue, out _))
        {
            cue = Cue.LockIn;
            ActiveCue = cue;
        }

        switch (cue)
        {
            case Cue.DrawRoute:
            case Cue.Dodge:
                if (TryGetGuideRoute(cue, out List<Vector3> route))
                    guide.ShowDrag(route);
                else
                    guide.Hide();
                break;

            case Cue.LockIn:
                guide.ShowTap(hud.LockInButton);
                break;

            case Cue.UseAbility:
                guide.ShowTap(hud.GetCardElement(0));
                break;

            case Cue.PickTarget:
                GameObject enemy = FirstLivingUnit(GameLoop.OpponentTeamIndex);
                if (enemy != null)
                    guide.ShowTap(GameLoop.gridCoordToWorld(CellOf(enemy)));
                else
                    guide.Hide();
                break;

            case Cue.DismissLesson:
                guide.ShowTap(hud.LessonDismissButton);
                break;

            default:
                guide.Hide();
                break;
        }
    }

    // Recomputed only when the board changes, reusing the same list so the hand's loop is not restarted.
    private bool TryGetGuideRoute(Cue cue, out List<Vector3> route)
    {
        route = guideRoute;
        GameObject player = FirstLivingUnit(GameLoop.HostTeamIndex);
        GameObject enemy = FirstLivingUnit(GameLoop.OpponentTeamIndex);
        if (player == null || enemy == null)
            return false;

        (Cue, Vector2Int, Vector2Int) key = (cue, CellOf(player), CellOf(enemy));
        if (guideRouteSearched && key == guideRouteKey)
            return guideRouteValid;

        guideRouteSearched = true;
        guideRouteKey = key;
        guideRoute.Clear();
        guideRouteValid =
            cue == Cue.Dodge
                ? TryBuildDodgeRoute(player, enemy, guideRoute)
                : TryBuildApproachRoute(player, enemy, guideRoute);
        return guideRouteValid;
    }

    private static bool TryBuildApproachRoute(GameObject player, GameObject enemy, List<Vector3> route)
    {
        UnitData data = player.GetComponent<Movement>()?.unitData;
        if (data == null)
            return false;

        Vector2Int from = CellOf(player);
        Vector2Int target = CellOf(enemy);
        int currentDistance = GridDistance(from, target);
        int preferred = Mathf.Min(PreferredApproachDistance, currentDistance - 1);
        return TryBuildRoute(
            from,
            data.moveDist,
            target,
            cell => GridDistance(cell, target) < currentDistance,
            cell => Mathf.Abs(GridDistance(cell, target) - preferred),
            route
        );
    }

    private bool TryBuildDodgeRoute(GameObject player, GameObject enemy, List<Vector3> route)
    {
        UnitData data = player.GetComponent<Movement>()?.unitData;
        if (data == null)
            return false;

        Vector2Int thrower = CellOf(enemy);
        Vector2Int blast = incomingBlastCell;
        float radius = incomingBlastRadius;
        return TryBuildRoute(
            CellOf(player),
            data.diveRange,
            thrower,
            cell => Vector2Int.Distance(cell, blast) > radius,
            cell => -GridDistance(cell, thrower),
            route
        );
    }

    // Breadth-first within maxSteps; lowest score wins, fewest steps breaking ties.
    private static bool TryBuildRoute(
        Vector2Int from,
        int maxSteps,
        Vector2Int occupied,
        Func<Vector2Int, bool> qualifies,
        Func<Vector2Int, int> score,
        List<Vector3> route
    )
    {
        Dictionary<Vector2Int, (Vector2Int parent, int depth)> visited = new()
        {
            [from] = (from, 0),
        };
        Queue<Vector2Int> frontier = new();
        frontier.Enqueue(from);
        bool found = false;
        Vector2Int best = from;
        (int score, int depth) bestRank = (int.MaxValue, int.MaxValue);

        while (frontier.Count > 0)
        {
            Vector2Int cell = frontier.Dequeue();
            int depth = visited[cell].depth;
            if (cell != from && qualifies(cell))
            {
                (int, int) rank = (score(cell), depth);
                if (!found || rank.CompareTo(bestRank) < 0)
                {
                    found = true;
                    best = cell;
                    bestRank = rank;
                }
            }

            if (depth >= maxSteps)
                continue;

            foreach (Vector2Int step in Steps)
            {
                Vector2Int next = cell + step;
                if (
                    visited.ContainsKey(next)
                    || next == occupied
                    || !GridSystem.IsCellInBounds(next)
                    || GameLoop.wallLayout.Contains(next)
                )
                {
                    continue;
                }

                visited[next] = (cell, depth + 1);
                frontier.Enqueue(next);
            }
        }

        if (!found)
            return false;

        List<Vector2Int> cells = new();
        for (Vector2Int cursor = best; cursor != from; cursor = visited[cursor].parent)
            cells.Add(cursor);
        cells.Add(from);
        cells.Reverse();
        foreach (Vector2Int cell in cells)
            route.Add(GameLoop.gridCoordToWorld(cell));
        return true;
    }

    private string ExecutionLesson()
    {
        if (stage == Stage.Move)
            return AutoShootLesson;
        if (stage == Stage.Ability && playerQueuedAbility && enemyWasAlerted)
            return EnemyDodgedLesson;
        return string.Empty;
    }

    private void AdvanceStage()
    {
        switch (stage)
        {
            case Stage.Move:
                stage = playerQueuedAbility ? Stage.Dodge : Stage.Ability;
                break;

            case Stage.Ability:
                if (playerQueuedAbility)
                {
                    stage = Stage.Dodge;
                    roundsWaitingToThrow = 0;
                }
                break;

            case Stage.Dodge:
                if (playerWasAlerted || ++roundsWaitingToThrow >= MaxRoundsWaitingToThrow)
                    stage = Stage.Closing;
                break;
        }
    }

    // An all-answered window can open and close within a frame, so alerts come from the round-scoped record, not the live sets.
    private void LatchDodgeAlerts()
    {
        GameLoop loop = GameLoop.Instance;
        if (loop == null)
            return;

        enemyWasAlerted |= loop.WasTeamAlertedToDodgeThisRound(GameLoop.OpponentTeamIndex);
        playerWasAlerted |= loop.WasTeamAlertedToDodgeThisRound(GameLoop.HostTeamIndex);
    }

    // Latched by the caller, since the plan is cleared as the round resolves.
    private bool HasQueuedAbility()
    {
        return TryGetLocalPlan(out (bool ability, List<Vector3> cells) plan)
            && plan.ability
            && plan.cells.Count >= 2;
    }

    private bool RouteClosesOnEnemy(List<Vector3> route)
    {
        GameObject player = FirstLivingUnit(GameLoop.HostTeamIndex);
        GameObject enemy = FirstLivingUnit(GameLoop.OpponentTeamIndex);
        if (player == null || enemy == null || route == null || route.Count == 0)
            return true;

        Vector2Int target = CellOf(enemy);
        return GridDistance(GridSystem.ConvertToGridCoords(route[^1]), target)
            < GridDistance(CellOf(player), target);
    }

    private bool IsEnemyWithinAbilityReach()
    {
        GameObject player = FirstLivingUnit(GameLoop.HostTeamIndex);
        GameObject enemy = FirstLivingUnit(GameLoop.OpponentTeamIndex);
        UnitData data = player != null ? player.GetComponent<Movement>()?.unitData : null;
        if (player == null || enemy == null || data == null)
            return true;

        return GridDistance(CellOf(player), CellOf(enemy)) <= data.abilitySquareRange;
    }

    private bool TryGetLocalPlan(out (bool ability, List<Vector3> cells) plan)
    {
        plan = default;
        GameObject unit = FirstLivingUnit(GameLoop.HostTeamIndex);
        PlanMovement planner = PlanMovement.Instance;
        if (unit == null || planner == null)
            return false;
        if (!planner.plans.TryGetValue(unit, out (bool, List<Vector3>) stored))
            return false;

        plan = (stored.Item1, stored.Item2);
        return plan.cells != null;
    }

    // Lesson cards persist until dismissed, so an empty lesson is ignored rather than clearing the card.
    private void ShowLesson(string lesson)
    {
        if (string.IsNullOrEmpty(lesson) || lesson == activeLesson)
            return;

        activeLesson = lesson;
        bool closing = lesson == ClosingLesson;
        GameHUDController.Instance?.SetLessonPopup(
            lesson,
            closing ? "Finish" : "Got it",
            closing ? OnClosingLessonDismissed : ClearActiveLesson,
            FigureFor(lesson)
        );
    }

    private static TutorialLessonFigure.Kind FigureFor(string lesson)
    {
        if (lesson == AutoShootLesson)
            return TutorialLessonFigure.Kind.AutoFire;
        if (lesson == EnemyDodgedLesson)
            return TutorialLessonFigure.Kind.ForcedDodge;
        return TutorialLessonFigure.Kind.FullCrews;
    }

    private void ClearActiveLesson()
    {
        activeLesson = string.Empty;
    }

    // Server-only.
    public PathsDict CreateEnemyPlan()
    {
        PathsDict plans = new();
        GameObject enemy = FirstLivingUnit(GameLoop.OpponentTeamIndex);
        if (enemy == null)
            return plans;

        Vector3 start = GridSystem.GetNearestGridCell(enemy);
        if (stage == Stage.Dodge && TryGetThrowTarget(enemy, out Vector3 target))
        {
            incomingBlastCell = GridSystem.ConvertToGridCoords(target);
            incomingBlastRadius = enemy.GetComponent<Movement>().unitData.abilityRadius;
            plans[enemy] = (true, new List<Vector3> { start, target });
            return plans;
        }

        plans[enemy] = (false, new List<Vector3> { start });
        return plans;
    }

    // Server-only.
    public PathsDict CreateEnemyDodge(
        IReadOnlyCollection<GameObject> alerted,
        IReadOnlyList<(GameObject unit, Vector3 square, UnitData data)> activations,
        int diveRange
    )
    {
        PathsDict dives = new();
        GameObject player = FirstLivingUnit(GameLoop.HostTeamIndex);
        if (player == null || alerted == null)
            return dives;

        Vector2Int playerCell = CellOf(player);
        foreach (GameObject unit in alerted)
        {
            if (unit == null)
                continue;

            Vector2Int from = CellOf(unit);
            FindNearestBlast(from, activations, out Vector2Int blast, out float blastRadius);
            if (TryPlanDive(from, blast, blastRadius, playerCell, diveRange, out List<Vector3> dive))
                dives[unit] = (false, dive);
        }
        return dives;
    }

    private static bool TryPlanDive(
        Vector2Int from,
        Vector2Int blast,
        float blastRadius,
        Vector2Int playerCell,
        int diveRange,
        out List<Vector3> dive
    )
    {
        dive = null;
        Dictionary<Vector2Int, Vector2Int> cameFrom = new() { [from] = from };
        List<Vector2Int> reachable = new();
        Queue<(Vector2Int cell, int depth)> frontier = new();
        frontier.Enqueue((from, 0));

        while (frontier.Count > 0)
        {
            (Vector2Int cell, int depth) = frontier.Dequeue();
            if (depth >= diveRange)
                continue;

            foreach (Vector2Int step in Steps)
            {
                Vector2Int next = cell + step;
                if (
                    cameFrom.ContainsKey(next)
                    || !GridSystem.IsCellInBounds(next)
                    || GameLoop.wallLayout.Contains(next)
                    || next == playerCell
                )
                {
                    continue;
                }

                cameFrom[next] = cell;
                reachable.Add(next);
                frontier.Enqueue((next, depth + 1));
            }
        }

        int bestEscaped = -1;
        int bestCloseness = int.MaxValue;
        Vector2Int best = from;
        foreach (Vector2Int cell in reachable)
        {
            // The blast resolves on radius, not step count.
            int escaped = Vector2Int.Distance(cell, blast) > blastRadius ? 1 : 0;
            int closeness = GridDistance(cell, playerCell);
            if (escaped < bestEscaped || (escaped == bestEscaped && closeness >= bestCloseness))
                continue;

            bestEscaped = escaped;
            bestCloseness = closeness;
            best = cell;
        }

        if (bestEscaped < 0)
            return false;

        List<Vector2Int> cells = new();
        for (Vector2Int cursor = best; cursor != from; cursor = cameFrom[cursor])
            cells.Add(cursor);
        cells.Add(from);
        cells.Reverse();

        dive = new List<Vector3>(cells.Count);
        foreach (Vector2Int cell in cells)
            dive.Add(GameLoop.gridCoordToWorld(cell));
        return dive.Count > 1;
    }

    private static void FindNearestBlast(
        Vector2Int from,
        IReadOnlyList<(GameObject unit, Vector3 square, UnitData data)> activations,
        out Vector2Int blast,
        out float blastRadius
    )
    {
        blast = from;
        blastRadius = 0f;
        int best = int.MaxValue;
        if (activations == null)
            return;

        foreach ((GameObject _, Vector3 square, UnitData data) in activations)
        {
            Vector2Int cell = GridSystem.ConvertToGridCoords(square);
            int distance = GridDistance(from, cell);
            if (distance >= best)
                continue;

            best = distance;
            blast = cell;
            blastRadius = data != null ? data.abilityRadius : 0f;
        }
    }

    private static readonly Vector2Int[] Steps =
    {
        Vector2Int.up,
        Vector2Int.down,
        Vector2Int.left,
        Vector2Int.right,
    };

    private bool TryGetThrowTarget(GameObject enemy, out Vector3 target)
    {
        target = default;
        GameObject player = FirstLivingUnit(GameLoop.HostTeamIndex);
        UnitData data = enemy.GetComponent<Movement>()?.unitData;
        if (player == null || data == null || enemy.GetComponent<Unit>()?.CanUseAbility != true)
            return false;

        Vector2Int to = CellOf(player);
        if (GridDistance(CellOf(enemy), to) > data.abilitySquareRange)
            return false;

        target = GameLoop.gridCoordToWorld(to);
        return true;
    }

    private static int GridDistance(Vector2Int from, Vector2Int to)
    {
        return Mathf.Abs(from.x - to.x) + Mathf.Abs(from.y - to.y);
    }

    private static Vector2Int CellOf(GameObject unit)
    {
        return GridSystem.ConvertToGridCoords(unit.transform.position);
    }

    private static GameObject FirstLivingUnit(int teamIndex)
    {
        foreach (GameObject unit in GameLoop.GetTeamUnits(teamIndex))
        {
            if (unit != null && unit.GetComponent<Health>()?.IsAlive == true)
                return unit;
        }
        return null;
    }
}
