using UnityEngine;

// Purely cosmetic and deterministic per cell. Cells fold about the board's centre lines because the
// wall layout is mirror-symmetric and the camera flips per team, so both players see the same board.
[ExecuteAlways]
[DisallowMultipleComponent]
public class CoverVariant : MonoBehaviour
{
    [Tooltip("Variant roots in build order. Exactly one is enabled at spawn.")]
    public GameObject[] variants = new GameObject[0];

    [Tooltip("Variant index used for each folded wall group, in the order listed in the builder.")]
    public int forcedVariant = -1;

#if UNITY_EDITOR
    // DEV: forces one silhouette on every wall, for capture.
    public static int devForcedVariant = -1;
#endif

    private void OnEnable() => Apply();

    private void OnValidate() => Apply();

    public void Apply()
    {
        if (variants == null || variants.Length == 0)
            return;
        // Nothing to choose while this is a prefab asset rather than a placed wall.
        if (!gameObject.scene.IsValid())
            return;

        int column = Mathf.RoundToInt(transform.position.x / GameLoop.cellSize);
        int row = Mathf.RoundToInt(transform.position.z / GameLoop.cellSize);
        int chosen = forcedVariant >= 0 ? forcedVariant : VariantForCell(column, row);
#if UNITY_EDITOR
        if (devForcedVariant >= 0)
            chosen = devForcedVariant;
#endif
        Quaternion facing = Quaternion.Euler(0f, YawForCell(column, row), 0f);

        for (int i = 0; i < variants.Length; i++)
        {
            if (variants[i] == null)
                continue;
            if (variants[i].activeSelf != (i == chosen))
                variants[i].SetActive(i == chosen);
            if (i == chosen)
                variants[i].transform.localRotation = facing;
        }
    }

    // Static and side-effect free so the arena builder can call it in edit mode.
    public static int VariantForWorldPosition(Vector3 world)
    {
        int column = Mathf.RoundToInt(world.x / GameLoop.cellSize);
        int row = Mathf.RoundToInt(world.z / GameLoop.cellSize);
        return VariantForCell(column, row);
    }

    // Only the visual child is rotated; the root transform and collider are never touched.
    public static float YawForCell(int column, int row)
    {
        float toCentreX = (GridSystem.ColumnCount - 1) * 0.5f - column;
        float toCentreZ = (GridSystem.RowCount - 1) * 0.5f - row;
        return Mathf.Abs(toCentreX) > Mathf.Abs(toCentreZ) ? 90f : 0f;
    }

    public static int VariantForCell(int column, int row)
    {
        int foldedColumn = Mathf.Min(column, GridSystem.ColumnCount - 1 - column);
        int foldedRow = Mathf.Min(row, GridSystem.RowCount - 1 - row);

        if (foldedColumn == 7)
            return 3; // Central approach plug
        if (foldedRow <= 1)
            return 1; // Deployment-rank shoulder
        if (foldedColumn == 5)
            return 2; // Hill shoulder
        return 0; // Flank spine and edge closers
    }
}
