using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Mouse : MonoBehaviour
{
    private static bool cameraGestureActive;

    // Planning input stays disabled until every finger lifts after a multi-touch gesture.
    public static bool CameraGestureActive => cameraGestureActive;

    // Unity bottom-left screen coordinates.
    public static Vector2 PointerPosition =>
        Input.touchCount > 0 ? Input.GetTouch(0).position : (Vector2)Input.mousePosition;

    public static bool PrimaryPointerDown =>
        !cameraGestureActive
        && (
            Input.touchCount > 0
                ? Input.GetTouch(0).phase == TouchPhase.Began
                : Input.GetMouseButtonDown(0)
        );

    public static bool PrimaryPointerHeld =>
        !cameraGestureActive
        && (
            Input.touchCount > 0
                ? Input.GetTouch(0).phase is TouchPhase.Began
                    or TouchPhase.Moved
                    or TouchPhase.Stationary
                : Input.GetMouseButton(0)
        );

    public static bool PrimaryPointerUp =>
        !cameraGestureActive
        && (
            Input.touchCount > 0
                ? Input.GetTouch(0).phase is TouchPhase.Ended or TouchPhase.Canceled
                : Input.GetMouseButtonUp(0)
        );

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cameraGestureActive = false;
    }

    public static void SetCameraGestureActive(bool active)
    {
        cameraGestureActive = active;
    }

    public static RaycastHit? GetHitUnderMouse(int layerMask)
    {
        if (cameraGestureActive || GameHUDController.IsPointerOverUI(PointerPosition))
            return null;

        Camera teamCamera = GameLoop.Instance?.TeamCamera;
        if (teamCamera == null)
            return null;

        Ray ray = teamCamera.ScreenPointToRay(PointerPosition);
        if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, layerMask))
        {
            return hit;
        }
        return null;
    }

    public static GameObject GetObjectUnderMouse(int layerMask)
    {
        return GetHitUnderMouse(layerMask)?.collider.gameObject;
    }

    public static GameObject GetObjectUnderMouse(string layerMaskName)
    {
        return GetObjectUnderMouse(LayerMask.GetMask(layerMaskName));
    }

    public static Vector3? GetGridCellUnderMouse()
    {
        RaycastHit? hit = GetHitUnderMouse(LayerMask.GetMask("Grid"));
        return hit == null ? null : GridSystem.GetNearestGridCell(hit.Value.point);
    }

    public static Vector3? GetGridPointUnderMouse()
    {
        return GetHitUnderMouse(LayerMask.GetMask("Grid"))?.point;
    }

    // Own team only: a unit is half a cell wide, so its square keeps clickable ground around it.
    public static GameObject GetFriendlyUnitUnderMouse()
    {
        string teamLayer = GameLoop.Instance != null
            ? GameLoop.GetTeamName(GameLoop.Instance.LocalTeamIndex)
            : null;
        if (string.IsNullOrEmpty(teamLayer))
            return null;

        return PickUnit(teamLayer);
    }

    public static GameObject GetUnitUnderMouse()
    {
        string[] layers = new string[GameLoop.TeamCount];
        for (int teamIndex = 0; teamIndex < layers.Length; teamIndex++)
            layers[teamIndex] = GameLoop.GetTeamName(teamIndex);
        return PickUnit(layers);
    }

    private static GameObject PickUnit(params string[] teamLayers)
    {
        // Walls are in the mask but never accepted, so cover blocks the pick.
        string[] mask = new string[teamLayers.Length + 1];
        System.Array.Copy(teamLayers, mask, teamLayers.Length);
        mask[^1] = "Walls";

        RaycastHit? hit = GetHitUnderMouse(LayerMask.GetMask(mask));
        Unit unit = hit?.collider.GetComponentInParent<Unit>();
        return unit != null ? unit.gameObject : null;
    }
}
