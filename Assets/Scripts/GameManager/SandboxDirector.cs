using UnityEngine;

// Attached by GameLoop only on the loopback host, so it reads server state and the local planner directly instead of through RPCs.
public class SandboxDirector : MonoBehaviour
{
    private GameObject draggedUnit;
    private Vector2Int? pressedWallCell;

#if UNITY_EDITOR
    private SandboxPanel panel;
#endif

    private bool hudPrepared;

    private void OnDisable()
    {
#if UNITY_EDITOR
        panel?.Dispose();
        panel = null;
#endif
        hudPrepared = false;
        SandboxSession.BoardEditActive = false;
    }

    private void Update()
    {
        if (!SandboxSession.IsActive)
            return;

        PrepareHud();
#if UNITY_EDITOR
        panel ??= SandboxPanel.TryCreate();
        panel?.Tick();
#endif
        UpdateBoardEdit();
    }

    private void PrepareHud()
    {
        if (hudPrepared || GameHUDController.Instance == null)
            return;

        hudPrepared = true;
        GameHUDController.Instance.SuppressTimer(true);
        GameHUDController.Instance.ShowExitMatch(
            "Exit",
            () => GameLoop.Instance?.ExitToMainMenu()
        );
    }

    private void UpdateBoardEdit()
    {
        if (Mouse.CameraGestureActive || !SandboxSession.IsBoardEditLive)
        {
            draggedUnit = null;
            pressedWallCell = null;
            return;
        }

        if (SandboxSession.WallEditActive)
            UpdateWallEdit();
        else
            UpdateUnitDrag();
    }

    private void UpdateUnitDrag()
    {
        if (Mouse.PrimaryPointerDown)
            draggedUnit = Mouse.GetUnitUnderMouse();

        if (Mouse.PrimaryPointerUp)
        {
            draggedUnit = null;
            return;
        }

        if (draggedUnit == null || !Mouse.PrimaryPointerHeld)
            return;

        Vector3? hovered = Mouse.GetGridCellUnderMouse();
        if (hovered == null)
            return;

        GameLoop.Instance?.SandboxPlaceUnitAtCell(
            draggedUnit,
            GridSystem.ConvertToGridCoords(hovered.Value)
        );
    }

    // A tap edits the square it was pressed and released on, so a press that wanders off edits nothing.
    private void UpdateWallEdit()
    {
        if (Mouse.PrimaryPointerDown)
            pressedWallCell = GetBoardCellUnderPointer();

        if (!Mouse.PrimaryPointerUp)
            return;

        Vector2Int? pressed = pressedWallCell;
        pressedWallCell = null;
        if (pressed == null || GetBoardCellUnderPointer() != pressed)
            return;

        if (!SandboxSession.TryToggleWall(pressed.Value))
        {
            if (GridSystem.IsCellInBounds(pressed.Value))
                GameHUDController.Instance?.SetTargetFeedback("A unit stands there.", true);
            return;
        }

#if UNITY_EDITOR
        SandboxLauncher.SaveSetup();
#endif
        GameLoop.Instance?.RequestSandboxRebuild();
    }

    // Cover is in the mask so a press on a wall reads as that wall's square, not the floor behind it.
    private static Vector2Int? GetBoardCellUnderPointer()
    {
        RaycastHit? hit = Mouse.GetHitUnderMouse(LayerMask.GetMask("Grid", "Walls"));
        if (hit == null)
            return null;

        CoverVariant wall = hit.Value.collider.GetComponentInParent<CoverVariant>();
        Vector3 point = wall != null ? wall.transform.position : hit.Value.point;
        return GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(point));
    }
}
