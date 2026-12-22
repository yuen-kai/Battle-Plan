using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

public partial class PlanMovement
{
    // Needed during dodge windows, where the unit cards don't map to the alerted set.
    public bool TrySelectUnitForMovementAtCell(Vector3 cell)
    {
        GameObject unit = FindPlanningUnitAtCell(cell);
        if (unit == null)
            return false;

        return unit == selectedUnit || TrySetSelectionMode(unit, false);
    }

    // Null for an empty square.
    public GameObject FindPlanningUnitAtCell(Vector3 cell)
    {
        if (!CanEditPlan)
            return null;

        foreach (GameObject character in teamCharacters)
        {
            if (!IsPlanningUnitAvailable(character))
                continue;
            if (GridSystem.GetNearestGridCell(character) == cell)
                return character;
        }
        return null;
    }

    // Two routes drawn closer together than this within one cell count as pointed at equally.
    private const float LaneTieDistance = 0.02f;

    // Compares against where each ribbon actually drew; the selected unit only breaks a genuine tie.
    public bool TryFindPlannedRouteAtPoint(
        Vector3 worldPoint,
        out GameObject unit,
        out int planIndex
    )
    {
        unit = null;
        planIndex = -1;
        if (!CanEditPlan)
            return false;

        Vector3 cell = GridSystem.GetNearestGridCell(worldPoint);
        float bestDistance = float.MaxValue;

        foreach (GameObject character in teamCharacters)
        {
            if (!TryFindRouteCellForUnit(character, cell, out int index))
                continue;

            float distance = GetDrawnRouteDistance(character, index, worldPoint, cell);
            bool clearlyCloser = distance < bestDistance - LaneTieDistance;
            bool tiedButSelected =
                character == selectedUnit && distance <= bestDistance + LaneTieDistance;
            if (unit != null && !clearlyCloser && !tiedButSelected)
                continue;

            unit = character;
            planIndex = index;
            bestDistance = Mathf.Min(bestDistance, distance);
        }
        return unit != null;
    }

    // Falls back to the cell centre for a plan too short to have been drawn.
    private float GetDrawnRouteDistance(
        GameObject unit,
        int planIndex,
        Vector3 worldPoint,
        Vector3 cell
    )
    {
        Vector3 reference = cell;
        if (
            planVisuals.TryGetValue(unit, out PathRibbon ribbon)
            && ribbon != null
            && ribbon.TryGetDrawnPoint(planIndex, out Vector3 drawn)
        )
        {
            reference = drawn;
        }

        Vector2 delta = new(worldPoint.x - reference.x, worldPoint.z - reference.z);
        return delta.magnitude;
    }

    private bool TryFindRouteCellForUnit(GameObject unit, Vector3 cell, out int planIndex)
    {
        planIndex = -1;
        if (
            unit == null
            || !IsPlanningUnitAvailable(unit)
            || !plans.TryGetValue(unit, out (bool, List<Vector3>) plan)
            || plan.Item1
            || plan.Item2 == null
        )
        {
            return false;
        }

        planIndex = plan.Item2.IndexOf(cell);
        return planIndex >= 0;
    }

    public bool TrySelectUnitForRoute(GameObject unit)
    {
        if (!CanEditPlan || unit == null)
            return false;

        return unit == selectedUnit || TrySetSelectionMode(unit, false);
    }

    public bool TrySwitchToAbilityPlan(GameObject unit)
    {
        // The server discards ability-flagged dodge plans, so this is offered only in the window the cards are.
        if (!CanEditPlan || !useUnitCards || unit == null || unit != selectedUnit)
            return false;
        if (!plans.TryGetValue(unit, out (bool, List<Vector3>) plan))
            return false;
        if (plan.Item1 || (plan.Item2?.Count ?? 0) > 1)
            return false;

        return TrySetSelectionMode(unit, true);
    }

    // Returns true when the click was spent on the selection and must not also be read as naming a square.
    public bool TrySelectPlanningUnit(GameObject unit)
    {
        // teamCharacters is the set that may be given orders, which during a dodge window is only
        // the alerted units — the rest of the team is on the board but is not taking any.
        if (!CanEditPlan || unit == null || !teamCharacters.Contains(unit))
            return false;
        if (!IsPlanningUnitAvailable(unit))
            return false;

        if (unit != selectedUnit)
        {
            SwitchToUnit(unit);
            return selectedUnit == unit;
        }

        bool abilityMode = plans.TryGetValue(unit, out (bool, List<Vector3>) plan) && plan.Item1;
        return abilityMode
            ? TrySetSelectionMode(unit, false)
            : TrySwitchToAbilityPlan(unit);
    }

    private static bool IsPlanningUnitAvailable(GameObject unit)
    {
        if (unit == null || !unit.activeInHierarchy)
            return false;

        if (TutorialSession.IsActive && unit.GetComponent<Unit>().RosterSlot != TutorialSession.SoldierSlot)
            return false;

        Health health = unit.GetComponent<Health>();
        return health == null || health.IsAlive;
    }

    // Ordered by team then roster slot to match the card strips.
    private List<GameObject> PopulateTeamCharacters()
    {
        List<GameObject> commandedCharacters = new();

        if (NetworkManager.Singleton == null || NetworkManager.Singleton.SpawnManager == null)
        {
            Debug.LogWarning(
                "[PlanMovement] NetworkManager not available, cannot populate team characters"
            );
            return commandedCharacters;
        }

        int localTeamIndex = LocalTeamIndex;
        if (localTeamIndex < 0)
            return commandedCharacters;

        commandedCharacters.AddRange(
            NetworkManager
                .Singleton.SpawnManager.SpawnedObjectsList.Where(netObj => netObj != null)
                .Select(netObj => netObj.GetComponent<Unit>())
                .Where(unit =>
                    unit != null
                    && (DualControl || unit.TeamIndex == localTeamIndex)
                    && unit.TeamIndex >= 0
                    && unit.RosterSlot >= 0
                )
                .OrderBy(unit => unit.TeamIndex == localTeamIndex ? 0 : 1)
                .ThenBy(unit => unit.RosterSlot)
                .Select(unit => unit.gameObject)
        );

        return commandedCharacters;
    }

    // Opposing crews may finish on one square (the server shoves them apart); the sandbox must not tighten that.
    private static bool SharesDestinationRules(GameObject unit, GameObject other)
    {
        return !DualControl || TeamOf(unit) == TeamOf(other);
    }

    private bool TryRefreshTeamCharactersForSession(int sessionVersion)
    {
        if (sessionVersion != planningSessionVersion || !planningActive)
            return false;

        teamCharacters = PopulateTeamCharacters();
        reservationUnits = teamCharacters;
        return true;
    }

    // The last route step, or the first cell for an ability plan; -1 for an empty plan.
    public static int GetPlannedEndIndex(bool abilityMode, int planLength)
    {
        if (planLength <= 0)
            return -1;

        return abilityMode ? 0 : planLength - 1;
    }

    // A caster-moving ability holds the square it is aimed at, not the one it launches from.
    public static Vector2Int GetPlannedEndCell(
        GameObject unit,
        bool abilityMode,
        List<Vector3> plan
    )
    {
        int endIndex = GetPlannedEndIndex(abilityMode, plan?.Count ?? 0);
        if (endIndex < 0)
            return GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
        if (abilityMode && TryGetCasterDestinationCell(unit, plan, out Vector2Int landingCell))
            return landingCell;

        return GridSystem.ConvertToGridCoords(plan[endIndex]);
    }

    // An ability plan carries its target square as its last entry; without one it moves nobody.
    private static bool TryGetCasterDestinationCell(
        GameObject unit,
        List<Vector3> plan,
        out Vector2Int destinationCell
    )
    {
        destinationCell = default;
        if (unit == null || plan == null || plan.Count < 2)
            return false;

        Ability ability = unit.GetComponent<Ability>();
        return ability != null
            && ability.TryGetCasterDestination(
                plan[^1],
                unit.GetComponent<Movement>()?.unitData,
                out destinationCell
            );
    }

    private Vector2Int GetPlannedEndCell(GameObject unit)
    {
        plans.TryGetValue(unit, out (bool, List<Vector3>) plan);
        return GetPlannedEndCell(unit, plan.Item1, plan.Item2);
    }

    // A route may pass over this cell but not stop on it.
    public bool IsEndCellHeldByAnotherUnit(Vector3 cell, GameObject excludedUnit)
    {
        Vector2Int target = GridSystem.ConvertToGridCoords(cell);
        foreach (GameObject unit in reservationUnits)
        {
            if (unit == excludedUnit || !IsPlanningUnitAvailable(unit))
                continue;
            if (!SharesDestinationRules(unit, excludedUnit))
                continue;
            if (GetPlannedEndCell(unit) == target)
                return true;
        }
        return false;
    }

    // Reachable mid-drag because routes may run through team-mates' destinations.
    public bool IsRouteEndBlocked(GameObject unit)
    {
        if (unit == null || !plans.TryGetValue(unit, out (bool, List<Vector3>) plan))
            return false;
        if (plan.Item1 || plan.Item2 == null || plan.Item2.Count < 2)
            return false;

        return IsEndCellHeldByAnotherUnit(plan.Item2[^1], unit);
    }

    public void TrimRouteToLastFreeCell(GameObject unit)
    {
        if (unit == null || !plans.TryGetValue(unit, out (bool, List<Vector3>) plan))
            return;

        List<Vector3> route = plan.Item2;
        if (plan.Item1 || route == null || route.Count < 2)
            return;

        int endIndex = route.Count - 1;
        while (endIndex > 0 && IsEndCellHeldByAnotherUnit(route[endIndex], unit))
            endIndex--;
        if (endIndex == route.Count - 1)
            return;

        route.RemoveRange(endIndex + 1, route.Count - (endIndex + 1));
        if (unit == selectedUnit)
            currentPlan = route;
        RefreshAllRibbons();
    }

    // Must match the server's resolution order: shorter orders are honoured first.
    private void TrimAllRoutesToFreeCells()
    {
        if (!DualControl)
        {
            TrimRoutesToFreeCells(-1);
            return;
        }

        // Each crew is settled against itself: the two never compete for the same destination.
        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
            TrimRoutesToFreeCells(teamIndex);
    }

    private void TrimRoutesToFreeCells(int teamIndex)
    {
        HashSet<Vector2Int> claimed = new();
        List<(GameObject unit, int rosterSlot, List<Vector3> route)> movers = new();
        foreach (GameObject unit in reservationUnits)
        {
            if (!IsPlanningUnitAvailable(unit))
                continue;
            if (teamIndex >= 0 && TeamOf(unit) != teamIndex)
                continue;

            bool hasPlan = plans.TryGetValue(unit, out (bool, List<Vector3>) plan);
            if (!hasPlan || plan.Item1 || plan.Item2 == null || plan.Item2.Count < 2)
            {
                claimed.Add(GetPlannedEndCell(unit));
                continue;
            }
            movers.Add((unit, GetRosterSlot(unit), plan.Item2));
        }

        // Must match the order the server resolves these in, or the board the player is shown at
        // commit is not the board the round is run from.
        movers.Sort(
            (left, right) =>
            {
                int lengthComparison = left.route.Count.CompareTo(right.route.Count);
                return lengthComparison != 0
                    ? lengthComparison
                    : left.rosterSlot.CompareTo(right.rosterSlot);
            }
        );
        List<int> lengths = GameLoop.ResolveUniqueEndCellLengths(
            movers
                .Select(mover =>
                    (IReadOnlyList<Vector2Int>)
                        mover.route.Select(GridSystem.ConvertToGridCoords).ToList()
                )
                .ToList(),
            claimed
        );

        bool trimmedAny = false;
        for (int i = 0; i < movers.Count; i++)
        {
            List<Vector3> route = movers[i].route;
            if (lengths[i] >= route.Count)
                continue;

            route.RemoveRange(lengths[i], route.Count - lengths[i]);
            trimmedAny = true;
            if (movers[i].unit == selectedUnit)
                currentPlan = route;
        }

        if (trimmedAny)
            RefreshAllRibbons();
    }
}
