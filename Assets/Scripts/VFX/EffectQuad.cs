using UnityEngine;

internal static class EffectQuad
{
    private static readonly Vector3[] Vertices =
    {
        new(-0.5f, -0.5f, 0f),
        new(0.5f, -0.5f, 0f),
        new(-0.5f, 0.5f, 0f),
        new(0.5f, 0.5f, 0f),
    };

    private static readonly Vector2[] Uvs = { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
    private static readonly int[] Triangles = { 0, 2, 1, 2, 3, 1 };

    // A primitive's collider can intercept line-of-sight queries before deferred destruction.
    public static Mesh Create(string name, HideFlags hideFlags = HideFlags.None)
    {
        return new Mesh
        {
            name = name,
            hideFlags = hideFlags,
            vertices = Vertices,
            uv = Uvs,
            triangles = Triangles,
        };
    }

    public static Mesh CreateBillboard(string name)
    {
        Mesh mesh = Create(name);
        // Flat bounds can cull a rotating billboard at the edge of the camera.
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one);
        return mesh;
    }
}
