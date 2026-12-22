using UnityEngine;

// Lives on the pinned object so it keeps running on peers where the controlling Ability is disabled. Runs after
// every other LateUpdate so scripts that pose the parent's children, such as HitReaction, cannot override the pin.
[DisallowMultipleComponent]
[DefaultExecutionOrder(10000)]
public class FixedWorldFacing : MonoBehaviour
{
    public Vector3 worldForward = Vector3.forward;

    public bool pinsWorldPosition;

    public Vector3 worldPosition;

    private void LateUpdate() => Apply();

    public void Apply()
    {
        if (pinsWorldPosition)
            transform.position = worldPosition;

        Vector3 flattened = new(worldForward.x, 0f, worldForward.z);
        if (flattened.sqrMagnitude < 0.0001f)
            return;
        transform.rotation = Quaternion.LookRotation(flattened.normalized, Vector3.up);
    }
}
