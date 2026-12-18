using UnityEngine;

// Lives on the pinned object so it keeps running on peers where the controlling Ability is disabled. A child's
// local position still rotates with its parent, so anything that must stay put while its parent turns needs
// the offset pinned as well.
[DisallowMultipleComponent]
public class FixedWorldFacing : MonoBehaviour
{
    public Vector3 worldForward = Vector3.forward;

    public bool pinsWorldOffset;

    // Already rotated into world space by whoever assigned it.
    public Vector3 worldOffset;

    private void LateUpdate()
    {
        if (pinsWorldOffset && transform.parent != null)
            transform.position = transform.parent.position + worldOffset;

        Vector3 flattened = new(worldForward.x, 0f, worldForward.z);
        if (flattened.sqrMagnitude < 0.0001f)
            return;
        transform.rotation = Quaternion.LookRotation(flattened.normalized, Vector3.up);
    }
}
