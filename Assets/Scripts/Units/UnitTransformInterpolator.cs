using UnityEngine;

// Client-only: the host moves its units directly and never creates one.
public sealed class UnitTransformInterpolator : MonoBehaviour
{
    // A larger gap snaps instead of easing, e.g. a unit revealed from fog or a rejoin.
    private const float TeleportDistance = 3f;

    private Vector3 targetPosition;
    private float targetYaw;
    private float smoothingSeconds = 0.1f;
    private bool hasTarget;

    public static UnitTransformInterpolator For(GameObject unit)
    {
        UnitTransformInterpolator existing = unit.GetComponent<UnitTransformInterpolator>();
        return existing != null ? existing : unit.AddComponent<UnitTransformInterpolator>();
    }

    public void SetTarget(Vector3 position, float yaw, float intervalSeconds)
    {
        targetPosition = position;
        targetYaw = yaw;
        smoothingSeconds = Mathf.Max(0.01f, intervalSeconds);

        if (!hasTarget || Vector3.Distance(transform.position, position) > TeleportDistance)
        {
            transform.position = position;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        hasTarget = true;
    }

    private void Update()
    {
        if (!hasTarget)
            return;

        // Framerate-independent easing.
        float t = 1f - Mathf.Exp(-Time.deltaTime / smoothingSeconds);
        transform.position = Vector3.Lerp(transform.position, targetPosition, t);
        transform.rotation = Quaternion.Slerp(
            transform.rotation,
            Quaternion.Euler(0f, targetYaw, 0f),
            t
        );
    }
}
