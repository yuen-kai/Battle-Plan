using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Fills the collider's corner chamfer back in wherever a diagonal neighbour wall would otherwise form a projectile-sized slot with it.
[DisallowMultipleComponent]
public class WallCornerPlugs : MonoBehaviour
{
    public const float ChamferWorld = 0.4f;

    public static readonly Vector2Int[] DiagonalOffsets =
    {
        new(1, 1),
        new(1, -1),
        new(-1, 1),
        new(-1, -1),
    };

    private readonly Dictionary<Vector2Int, GameObject> plugsByOffset = new();

    public Vector2Int Cell =>
        new(
            Mathf.RoundToInt(transform.position.x / GameLoop.cellSize),
            Mathf.RoundToInt(transform.position.z / GameLoop.cellSize)
        );

    private void OnEnable()
    {
        Apply();
        // A replicated wall and its map can arrive in the same frame in either order, so settle again once the frame has landed.
        if (gameObject.activeInHierarchy)
            StartCoroutine(ApplyNextFrame());
    }

    private IEnumerator ApplyNextFrame()
    {
        yield return null;
        Apply();
    }

    public void Apply()
    {
        if (!gameObject.scene.IsValid())
            return;

        HashSet<Vector2Int> walls = GameLoop.wallLayout;
        if (walls == null)
            return;

        Vector2Int cell = Cell;
        foreach (Vector2Int offset in DiagonalOffsets)
            SetPlug(offset, walls.Contains(cell + offset));
    }

    private void SetPlug(Vector2Int offset, bool wanted)
    {
        plugsByOffset.TryGetValue(offset, out GameObject plug);
        if (!wanted)
        {
            if (plug != null)
            {
                if (Application.isPlaying)
                    Destroy(plug);
                else
                    DestroyImmediate(plug);
            }
            plugsByOffset.Remove(offset);
            return;
        }

        if (plug != null)
            return;

        float chamfer = ChamferWorld / GameLoop.cellSize;
        plug = new GameObject($"CornerPlug_{offset.x}_{offset.y}") { layer = gameObject.layer };
        plug.transform.SetParent(transform, false);
        plug.transform.localPosition = new Vector3(
            offset.x * (0.5f - chamfer * 0.5f),
            0f,
            offset.y * (0.5f - chamfer * 0.5f)
        );
        plug.AddComponent<BoxCollider>().size = new Vector3(chamfer, 1f, chamfer);
        plugsByOffset[offset] = plug;
    }
}
