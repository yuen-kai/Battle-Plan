using UnityEngine;

// Attached by GameLoop only on the loopback host, so it reads server state and the local planner directly instead of through RPCs.
public class SandboxDirector : MonoBehaviour
{
    private GameObject draggedUnit;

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
        UpdateBoardEditDrag();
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

    private void UpdateBoardEditDrag()
    {
        if (Mouse.CameraGestureActive)
        {
            draggedUnit = null;
            return;
        }

        if (!SandboxSession.IsBoardEditLive)
        {
            draggedUnit = null;
            return;
        }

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
}
