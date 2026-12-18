using System.Collections.Generic;
using UnityEngine;

public class PathSelection : MonoBehaviour
{
    public static PathSelection Instance { get; private set; }

    private bool pathDragActive;

    private bool reportedHeldCell;

    // Held apart from the selection: switching units ends a drag after the selection has already moved on.
    private GameObject draggedUnit;

    // Selected unit pressed with nothing drawn; releasing on it without drawing switches it to its ability.
    private GameObject abilityTapUnit;

    private List<Vector3> CurrentPlan =>
        PlanMovement.Instance != null ? PlanMovement.Instance.currentPlan : null;
    private PathRibbon CurrentRibbon =>
        PlanMovement.Instance != null ? PlanMovement.Instance.currentRibbon : null;
    private GameObject SelectedUnit =>
        PlanMovement.Instance != null ? PlanMovement.Instance.selectedUnit : null;
    private float CellSize => GameLoop.cellSize;

    void Awake()
    {
        Instance = this;
    }

    public void MovementSelection(int moveDist)
    {
        if (Mouse.CameraGestureActive)
        {
            CancelCurrentDrag();
            return;
        }

        if (PlanMovement.Instance?.CanEditPlan != true)
        {
            pathDragActive = false;
            return;
        }

        moveDist =
            moveDist == -1 ? SelectedUnit.GetComponent<Movement>().unitData.moveDist : moveDist;
        if (Mouse.PrimaryPointerDown)
        {
            TryStartPath();
        }
        else if (Mouse.PrimaryPointerHeld && pathDragActive)
        {
            ExtendPath(moveDist);
        }
        else if (Mouse.PrimaryPointerUp)
        {
            SettleRouteEnd();
            pathDragActive = false;
            ResolveAbilityTap();
        }
    }

    // Trims the route back to its last stoppable cell; drags may pass through a team-mate's end cell but not stop there.
    void SettleRouteEnd()
    {
        ClearHeldCellNotice();
        GameObject unit = draggedUnit;
        draggedUnit = null;
        if (!pathDragActive || unit == null)
            return;

        PlanMovement.Instance?.TrimRouteToLastFreeCell(unit);
    }

    public bool TryStartPath()
    {
        if (PlanMovement.Instance?.CanEditPlan != true)
        {
            pathDragActive = false;
            return false;
        }

        pathDragActive = StartPath();
        draggedUnit = pathDragActive ? SelectedUnit : null;
        return pathDragActive;
    }

    // Like StartPath, but for a press that already resolved its unit elsewhere.
    public bool BeginRouteDrag()
    {
        if (
            PlanMovement.Instance?.CanEditPlan != true
            || SelectedUnit == null
            || CurrentRibbon == null
            || CurrentPlan == null
            || CurrentPlan.Count == 0
        )
        {
            pathDragActive = false;
            return false;
        }

        // This press just switched the unit to movement, so releasing must not switch it back.
        abilityTapUnit = null;
        pathDragActive = true;
        draggedUnit = SelectedUnit;
        return true;
    }

    public void CancelCurrentDrag()
    {
        abilityTapUnit = null;
        SettleRouteEnd();
        pathDragActive = false;
    }

    void ResolveAbilityTap()
    {
        GameObject unit = abilityTapUnit;
        abilityTapUnit = null;
        if (unit == null)
            return;

        Vector3? released = Mouse.GetGridCellUnderMouse();
        if (released == null || released.Value != GridSystem.GetNearestGridCell(unit))
            return;

        PlanMovement.Instance?.TrySwitchToAbilityPlan(unit);
    }

    bool StartPath()
    {
        abilityTapUnit = null;
        Vector3? pointer = Mouse.GetGridPointUnderMouse();
        if (pointer == null)
            return false;

        Vector3 pressedCell = GridSystem.GetNearestGridCell(pointer.Value);

        // Only the release can tell an ability tap from the start of a route drag.
        if (
            SelectedUnit != null
            && CurrentPlan?.Count == 1
            && pressedCell == GridSystem.GetNearestGridCell(SelectedUnit)
        )
        {
            abilityTapUnit = SelectedUnit;
        }

        // A unit on the pressed square outranks any route drawn across it, including its own.
        if (PlanMovement.Instance.TrySelectUnitForMovementAtCell(pressedCell))
        {
            TruncatePlan(0);
            return CurrentRibbon != null;
        }

        // Grabs and trims a drawn route; the pick uses the exact pointer position so shared cells resolve to the route under it.
        if (
            PlanMovement.Instance.TryFindPlannedRouteAtPoint(
                pointer.Value,
                out GameObject owner,
                out int planIndex
            )
        )
        {
            if (!PlanMovement.Instance.TrySelectUnitForRoute(owner))
                return false;

            TruncatePlan(planIndex);
            return CurrentRibbon != null;
        }

        if (SelectedUnit != null)
            PlanMovement.Instance.SwitchToUnit(null);
        return false;
    }

    void ExtendPath(int moveDist)
    {
        // Ignore drags without a route for the selected unit rather than mutating the plan and throwing every frame.
        if (
            !pathDragActive
            || CurrentPlan == null
            || CurrentPlan.Count == 0
            || CurrentRibbon == null
        )
        {
            pathDragActive = false;
            return;
        }

        Vector3? selectedTile = Mouse.GetGridCellUnderMouse();
        if (selectedTile == null)
            return;
        Vector3 currentTile = selectedTile.Value;

        //Undo movementPath
        if (CurrentPlan.Count >= 2 && CurrentPlan[^2] == currentTile)
        {
            TruncatePlan(CurrentPlan.Count - 2);
            ReportRouteEnd();
            return;
        }

        Vector3 last = CurrentPlan[^1];
        if (!ValidMove(last, currentTile, moveDist))
            return;

        CurrentPlan.Add(currentTile);
        abilityTapUnit = null;
        PlanMovement.Instance.NotifyCurrentRouteChanged();
        ReportRouteEnd();
    }

    void ReportRouteEnd()
    {
        bool blocked = PlanMovement.Instance?.IsRouteEndBlocked(SelectedUnit) == true;
        if (!blocked)
        {
            ClearHeldCellNotice();
            return;
        }

        if (reportedHeldCell)
            return;

        reportedHeldCell = true;
        GameHUDController.Instance?.SetTargetFeedback(
            "Another unit ends its move there — your route will stop short.",
            true
        );
    }

    void ClearHeldCellNotice()
    {
        if (!reportedHeldCell)
            return;

        reportedHeldCell = false;
        GameHUDController.Instance?.ClearTargetFeedback();
    }

    void TruncatePlan(int keepThroughIndex)
    {
        List<Vector3> plan = CurrentPlan;
        if (plan == null || plan.Count == 0)
            return;

        int keep = Mathf.Clamp(keepThroughIndex, 0, plan.Count - 1);
        if (plan.Count > keep + 1)
            plan.RemoveRange(keep + 1, plan.Count - (keep + 1));

        PlanMovement.Instance.NotifyCurrentRouteChanged();
    }

    // A team-mate's end cell is allowed here; stopping on one is rejected when the drag ends.
    bool ValidMove(Vector3 last, Vector3 currentTile, int moveDist)
    {
        bool withinMoveDistance = CurrentPlan.Count - 1 < moveDist;
        bool exactlyOneTileAway = Mathf.Abs(Vector3.Distance(last, currentTile) - CellSize) <= 0.1f;
        bool notInWall = !GameLoop.wallLayout.Contains(GridSystem.ConvertToGridCoords(currentTile));
        bool notAlreadyInPath = !CurrentPlan.Contains(currentTile);

        return withinMoveDistance && exactlyOneTileAway && notInWall && notAlreadyInPath;
    }
}
