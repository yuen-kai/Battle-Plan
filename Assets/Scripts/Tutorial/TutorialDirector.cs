using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Runs the sandboxed tutorial match: decides which gesture the ghost hand should be performing off
/// live match state, and supplies the scripted opponent's orders. <see cref="GameLoop"/> attaches
/// this at runtime when a <see cref="TutorialSession"/> is active, and only ever on the loopback
/// host, so it reads server state and the local planner directly instead of going through RPCs.
/// </summary>
public class TutorialDirector : MonoBehaviour
{
    /// <summary>What the student is being shown how to do right now.</summary>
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

    /// <summary>
    /// The script advances on what the player has actually done, never on a round number, so
    /// ignoring a cue stalls that lesson instead of desyncing the script from the board.
    /// </summary>
    private enum Stage
    {
        Move,
        Ability,
        Dodge,
        Closing,
        Done,
    }

    /// <summary>
    /// A player who walks out of the scripted opponent's throwing range would otherwise hold the
    /// dodge lesson open forever. After this many rounds waiting for the shot, the tutorial gives
    /// up on it and moves on.
    /// </summary>
    private const int MaxRoundsWaitingToThrow = 3;

    /// <summary>
    /// Where the demonstrated route stops short of the opponent: inside Soldier rifle reach, but
    /// not so close that the next round has nowhere left to go.
    /// </summary>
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

    /// <summary>
    /// The HUD comes up on its own schedule relative to the match spawn, so the sandbox's chrome
    /// changes are applied on the first frame it exists rather than fired once and hoped for.
    /// </summary>
    private void PrepareHud()
    {
        if (hudPrepared)
            return;

        GameHUDController hud = GameHUDController.Instance;
        if (hud == null)
            return;

        hud.SuppressTimer(true);
        hud.SetFieldedCardCount(TutorialSession.UnitsPerTeam);
        // The sandbox cannot be won or lost and its clock is hidden, so it never reaches the
        // results overlay every other match is left from. Without this there is no way out of it
        // short of closing the game.
        hud.ShowExitMatch("Exit tutorial", LeaveTutorial);
        hudPrepared = true;
    }

    /// <summary>
    /// Leaves partway through. The session is not marked completed — a tutorial walked out of has
    /// not been taken — and the title screen ends the session on arrival, so nothing here has to
    /// unwind the sandbox by hand.
    /// </summary>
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
                // A dodge window can open and close without ever surfacing to Update, so the round
                // record is read again here rather than relying on having seen the phase.
                LatchDodgeAlerts();
                ShowLesson(ExecutionLesson());
                AdvanceStage();
                break;
        }
    }

    /// <summary>
    /// The sandbox exists to teach three things, so it closes when the last card is dismissed
    /// rather than running on until a crew dies.
    /// </summary>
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
                // A card left up into planning is pointed at before anything else, so the next
                // gesture is never demonstrated underneath an unread lesson.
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
                // A student who aimed the ability early has already had the next lesson; the cue
                // only has to get them to commit it.
                return HasQueuedAbility() ? Cue.LockIn : MovementCue();

            case Stage.Ability:
                // Out of throwing reach the ability is a dead end, so the student is walked back
                // into range first.
                if (!IsEnemyWithinAbilityReach())
                    return MovementCue();
                if (!TryGetLocalPlan(out (bool ability, List<Vector3> cells) plan) || !plan.ability)
                    return Cue.UseAbility;
                return plan.cells.Count >= 2 ? Cue.LockIn : Cue.PickTarget;

            case Stage.Dodge:
                // Nothing to teach until the opponent throws, which happens once this round runs.
                return Cue.LockIn;

            default:
                return Cue.None;
        }
    }

    /// <summary>
    /// Withholding the lock-in from a route that backs away is the whole nudge toward the opponent.
    /// Nothing is blocked: a player who insists can still commit it, and the next round asks again.
    /// </summary>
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
            // Already as close as a route can usefully take it: holding is the right order.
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

    /// <summary>
    /// The demonstrated route is searched only when the board under it changes, not every frame,
    /// and is the same list instance each time so the hand's loop is not restarted needlessly.
    /// </summary>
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

    /// <summary>
    /// The route the hand draws to teach movement: toward the opponent, stopping inside rifle
    /// reach, and within what the unit can walk this round.
    /// </summary>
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

    /// <summary>
    /// The dive the hand draws during the dodge window: the fewest steps that clear the incoming
    /// blast, preferring cells further from the thrower.
    /// </summary>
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

    /// <summary>
    /// Breadth-first over open cells within <paramref name="maxSteps"/>, then the qualifying cell
    /// with the lowest score, fewest steps breaking ties.
    /// </summary>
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
                // A student who threw during the movement lesson has already had the next one, and
                // the cooldown would otherwise hold the tutorial open for rounds.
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
                // The opponent throws during this round's execution, so the lesson is spent either
                // way: the player either answered the alert or watched the blast land.
                if (playerWasAlerted || ++roundsWaitingToThrow >= MaxRoundsWaitingToThrow)
                    stage = Stage.Closing;
                break;
        }
    }

    /// <summary>
    /// A window every alerted team answers at once (the opponent always does) can open and close
    /// inside a single frame, so who was warned comes from the round-scoped record rather than from
    /// the live alert sets.
    /// </summary>
    private void LatchDodgeAlerts()
    {
        GameLoop loop = GameLoop.Instance;
        if (loop == null)
            return;

        enemyWasAlerted |= loop.WasTeamAlertedToDodgeThisRound(GameLoop.OpponentTeamIndex);
        playerWasAlerted |= loop.WasTeamAlertedToDodgeThisRound(GameLoop.HostTeamIndex);
    }

    /// <summary>
    /// True once the student has an ability order with a target on it. Latched by the caller, since
    /// the plan is cleared as the round resolves.
    /// </summary>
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

    /// <summary>
    /// Lesson cards have no clock: they stay up across phase changes until the player dismisses
    /// them, which is why an empty lesson is ignored rather than treated as "clear the card".
    /// </summary>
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

    /// <summary>
    /// The scripted opponent's orders for the round about to be planned. It holds position through
    /// the movement and ability lessons so the student always has a still target, then throws its
    /// own Grenade at them to open the dodge window. Server-only.
    /// </summary>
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

    /// <summary>
    /// The scripted opponent's answer to an incoming ability. It dives clear of the blast but
    /// biases toward the student, so the round it throws back opens from a range that actually
    /// reaches them instead of from wherever "away" happened to land it. Server-only.
    /// </summary>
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

    /// <summary>
    /// Picks the dive that clears the blast and finishes nearest the student. Searched breadth
    /// first rather than as four straight runs, because the cell that both escapes and closes the
    /// gap is usually round a corner: stepping straight at the student is blocked by the student.
    /// </summary>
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
            // The blast resolves on a radius, not on step count, so a diagonal neighbour is still
            // inside it however many moves it took to get there.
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
