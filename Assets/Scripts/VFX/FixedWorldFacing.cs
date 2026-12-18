using UnityEngine;

// Lives on the pinned object so it keeps running on peers where the controlling Ability is disabled.
[DisallowMultipleComponent]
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
