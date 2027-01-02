using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// The round's SphereCollider is gameplay: Shooting.GetProjectileCollisionRadius reads it off the prefab.
// Bullet.ApplyTeamPresentation repaints the first material on the first renderer.
public static class ProjectileBuilder
{
    private const string MeshFolder = "Assets/Meshes/Projectiles/";
    private const string RoundMeshPath = MeshFolder + "Projectile_Round.asset";
    private const string PelletMeshPath = MeshFolder + "Projectile_Pellet.asset";
    private const string GrenadeMeshPath = MeshFolder + "Projectile_Grenade.asset";

    // BulletRed, SniperSuperRed and SniperSuperBlue are variants of BulletBlue and inherit its mesh.
    private const string RoundPrefabPath = "Assets/Prefabs/Projectiles/BulletBlue.prefab";
    private const string RoundRedPrefabPath = "Assets/Prefabs/Projectiles/BulletRed.prefab";
    private const string PelletBluePrefabPath = "Assets/Prefabs/Projectiles/PelletBlue.prefab";
    private const string PelletRedPrefabPath = "Assets/Prefabs/Projectiles/PelletRed.prefab";
    private const string RamrodDataPath = "Assets/UnitStats/Ramrod.asset";
    private const string GrenadePrefabPath = "Assets/Prefabs/Projectiles/Grenade.prefab";

    private const string GrenadeMaterialPath = "Assets/Materials/Projectiles/Grenade.mat";
    private const string FittingsMaterialPath =
        "Assets/Materials/Projectiles/GrenadeFittings.mat";

    private const int Segments = 10;

    // Authored at twice size to match the prefab's 0.5 scale, which the collider also depends on.
    private const float RoundPrefabScale = 0.5f;

    [MenuItem("Battle Plan/Art/Build Projectiles", false, 11)]
    public static void BuildProjectiles()
    {
        EnsureFolder(MeshFolder);

        Mesh round = WriteMesh(BuildRound(), RoundMeshPath);
        Mesh pellet = WriteMesh(BuildPellet(), PelletMeshPath);
        Mesh grenade = WriteMesh(BuildGrenade(), GrenadeMeshPath);

        Material fittings = EnsureFittingsMaterial();

        int written = 0;
        written += ApplyRound(round) ? 1 : 0;
        written += ApplyPellets(pellet) ? 2 : 0;
        written += BuildBreachRockets() ? 2 : 0;
        written += BuildFarsightArrows() ? 4 : 0;
        written += ApplyGrenade(grenade, fittings) ? 1 : 0;

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Bounds r = round.bounds;
        Bounds p = pellet.bounds;
        Bounds g = grenade.bounds;
        Debug.Log(
            $"[Projectiles] Built {written} prefab(s). "
                + $"Round {r.size * RoundPrefabScale} world, {round.triangles.Length / 3} tris. "
                + $"Pellet {p.size * RoundPrefabScale} world, {pellet.triangles.Length / 3} tris. "
                + $"Grenade {g.size} world, {grenade.triangles.Length / 3} tris."
        );
    }

    // ================================================================= the round

    // Nose along +Z: Shooting.CreateBullet spawns it with Quaternion.LookRotation(direction).
    private static Mesh BuildRound()
    {
        var m = new Builder();

        // (z, radius) pairs from tail to nose.
        var profile = new[]
        {
            new Vector2(-0.72f, 0.18f),
            new Vector2(-0.52f, 0.30f),
            new Vector2(0.16f, 0.30f),
            new Vector2(0.40f, 0.27f),
            new Vector2(0.62f, 0.19f),
            new Vector2(0.76f, 0.10f),
            new Vector2(0.84f, 0.00f),
        };

        m.AddLathe(profile, Vector3.forward, Vector3.right, Vector3.up, Segments, capStart: true);
        return m.Build("Projectile_Round");
    }

    // ================================================================= the pellet

    private static Mesh BuildPellet()
    {
        // The prefab carries a 0.5 scale, so a local radius is a world diameter.
        const float Radius = 0.36f;
        const int Rings = 5;

        var profile = new Vector2[Rings + 1];
        for (int i = 0; i <= Rings; i++)
        {
            float theta = i / (float)Rings * Mathf.PI;
            profile[i] = new Vector2(Radius * Mathf.Cos(theta), Radius * Mathf.Sin(theta));
        }

        var m = new Builder();
        m.AddLathe(profile, Vector3.up, Vector3.right, Vector3.forward, 8);
        return m.Build("Projectile_Pellet");
    }

    // ================================================================= the grenade

    // Stands on +Y.
    private static Mesh BuildGrenade()
    {
        var m = new Builder();

        // Submesh 0, the body.
        var body = new[]
        {
            new Vector2(-0.390f, 0.115f),
            new Vector2(-0.345f, 0.220f),
            new Vector2(-0.230f, 0.310f),
            new Vector2(-0.045f, 0.345f),
            new Vector2(0.140f, 0.335f),
            new Vector2(0.280f, 0.275f),
            new Vector2(0.345f, 0.185f),
        };
        m.AddLathe(body, Vector3.up, Vector3.right, Vector3.forward, Segments, capStart: true);

        // Submesh 1, the fittings. The housing closes the body's open shoulder, so the barrel above
        // needs no cap of its own.
        m.Submesh = 1;
        var housing = new[]
        {
            new Vector2(0.345f, 0.185f),
            new Vector2(0.375f, 0.150f),
            new Vector2(0.505f, 0.150f),
        };
        m.AddLathe(housing, Vector3.up, Vector3.right, Vector3.forward, Segments, capEnd: true);

        // The lever: an arm down the side and a hook across the housing.
        m.AddBox(new Vector3(0.310f, -0.045f, -0.075f), new Vector3(0.375f, 0.370f, 0.075f));
        m.AddBox(new Vector3(0.115f, 0.370f, -0.075f), new Vector3(0.375f, 0.430f, 0.075f));

        return m.Build("Projectile_Grenade");
    }

    // ================================================================= prefab wiring

    private static bool ApplyRound(Mesh mesh)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(RoundPrefabPath);
        if (root == null)
        {
            Debug.LogError($"[Projectiles] Missing {RoundPrefabPath}.");
            return false;
        }

        try
        {
            var filter = root.GetComponent<MeshFilter>();
            if (filter == null)
            {
                Debug.LogError("[Projectiles] BulletBlue has no MeshFilter.");
                return false;
            }

            filter.sharedMesh = mesh;
            PrefabUtility.SaveAsPrefabAsset(root, RoundPrefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    public static bool BuildBreachRockets()
    {
        var m = new Builder();
        void Shell(int slot, params Vector2[] rings)
        {
            m.Submesh = slot;
            m.AddLathe(rings, Vector3.forward, Vector3.right, Vector3.up, 12, true, true);
        }

        Shell(0, new(-0.78f, 0.21f), new(-0.58f, 0.29f), new(0.34f, 0.29f));
        Shell(1, new(0.34f, 0.29f), new(0.4f, 0.34f), new(0.5f, 0.34f));
        Shell(2, new(0.5f, 0.34f), new(0.69f, 0.32f), new(0.96f, 0.2f));
        Shell(0, new(0.96f, 0.2f), new(1.16f, 0.06f), new(1.18f, 0f));
        Shell(1, new(-1f, 0.29f), new(-0.8f, 0.24f), new(-0.72f, 0.25f));
        Shell(3, new(-1.68f, 0f), new(-1.17f, 0.19f), new(-1f, 0.17f));

        m.Submesh = 1;
        for (int i = 0; i < 4; i++)
        {
            Quaternion spin = Quaternion.AngleAxis(45f + 90f * i, Vector3.forward);
            Vector3 a = spin * new Vector3(0.2f, -0.045f, -0.91f);
            Vector3 b = spin * new Vector3(0.58f, -0.045f, -1.04f);
            Vector3 c = spin * new Vector3(0.58f, -0.045f, -0.76f);
            Vector3 d = spin * new Vector3(0.22f, -0.045f, -0.18f);
            Vector3 thickness = spin * Vector3.up * 0.09f;
            m.AddQuad(a, b, c, d, -thickness);
            m.AddQuad(a + thickness, b + thickness, c + thickness, d + thickness, thickness);
            m.AddQuad(a, b, b + thickness, a + thickness, Vector3.back);
            m.AddQuad(b, c, c + thickness, b + thickness, spin * Vector3.right);
            m.AddQuad(c, d, d + thickness, c + thickness, Vector3.forward);
        }

        Mesh mesh = WriteMesh(m.Build("BreachRocket"), MeshFolder + "BreachRocket.asset");
        const string blue = "Assets/Prefabs/Projectiles/BreachRocketBlue.prefab";
        const string red = "Assets/Prefabs/Projectiles/BreachRocketRed.prefab";
        Material[] details =
        {
            EnsureFittingsMaterial(),
            AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Characters/Char_White.mat"),
            AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Placeholder/RocketFlame.mat"),
        };
        if (!WriteRoundVariant(RoundPrefabPath, blue, "BreachRocketBlue", mesh, details)
            || !WriteRoundVariant(RoundRedPrefabPath, red, "BreachRocketRed", mesh, details))
            return false;

        var data = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/UnitStats/Breach.asset");
        data.blueBulletPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(blue);
        data.redBulletPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(red);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssetIfDirty(mesh);
        AssetDatabase.SaveAssetIfDirty(data);
        return true;
    }

    public static bool BuildFarsightArrows()
    {
        const string folder = "Assets/Prefabs/Projectiles/";
        const string blue = folder + "ArrowBlue.prefab";
        const string red = folder + "ArrowRed.prefab";
        const string volleyBlue = folder + "FarsightVolleyArrowBlue.prefab";
        const string volleyRed = folder + "FarsightVolleyArrowRed.prefab";

        Mesh arrow = WriteMesh(BuildArrow(), MeshFolder + "FarsightArrow.asset");
        Mesh volley = WriteMesh(BuildVolleyArrow(), MeshFolder + "FarsightVolleyArrow.asset");
        Material wood = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/Materials/Characters/Char_KhakiGear.mat"
        );
        Material head = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/Materials/Characters/Char_White.mat"
        );
        Material fittings = EnsureFittingsMaterial();

        if (!ApplyArrow(blue, arrow, wood, head)
            || !ApplyArrow(red, arrow, wood, head)
            || !WriteRoundVariant(blue, volleyBlue, "FarsightVolleyArrowBlue", volley, fittings, head)
            || !WriteRoundVariant(red, volleyRed, "FarsightVolleyArrowRed", volley, fittings, head))
            return false;

        var data = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/UnitStats/Farsight.asset");
        data.blueAbilityProjectilePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(volleyBlue);
        data.redAbilityProjectilePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(volleyRed);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssetIfDirty(arrow);
        AssetDatabase.SaveAssetIfDirty(volley);
        AssetDatabase.SaveAssetIfDirty(data);
        return true;
    }

    // Arrow submeshes: 0 team colour, 1 shaft and nock, 2 head. Authored for the prefab's 0.35 scale.
    private static Mesh BuildArrow()
    {
        var m = new Builder();
        AddRod(m, 8, 0.65f, 0.95f, 0.19f);
        for (int i = 0; i < 4; i++)
            m.AddPlate(
                Quaternion.AngleAxis(90f * i, Vector3.forward),
                0.07f,
                new(0.05f, -1.4f),
                new(0.42f, -1.68f),
                new(0.42f, -1.1f),
                new(0.05f, -0.65f)
            );

        m.Submesh = 1;
        AddRod(m, 8, -1.62f, 1f, 0.11f);
        AddNock(m, -1.78f, -1.6f, 0.13f);

        m.Submesh = 2;
        var head = new Vector2[] { new(0.95f, 0.42f), new(1.8f, 0f) };
        m.AddLathe(head, Vector3.forward, Vector3.right, Vector3.up * 0.5f, 4, capStart: true);
        return m.Build("FarsightArrow");
    }

    private static Mesh BuildVolleyArrow()
    {
        var m = new Builder();
        AddRod(m, 10, 0.75f, 1.05f, 0.26f);
        AddRod(m, 10, 1.35f, 1.65f, 0.26f);
        for (int i = 0; i < 4; i++)
            m.AddPlate(
                Quaternion.AngleAxis(90f * i, Vector3.forward),
                0.1f,
                new(0.05f, -2.8f),
                new(0.52f, -3.2f),
                new(0.52f, -2.4f),
                new(0.05f, -1.4f)
            );

        m.Submesh = 1;
        AddRod(m, 10, -3.12f, 2.3f, 0.15f);
        AddNock(m, -3.3f, -3.1f, 0.18f);

        m.Submesh = 2;
        var spike = new Vector2[] { new(2.15f, 0.32f), new(3.4f, 0f) };
        m.AddLathe(spike, Vector3.forward, Vector3.right, Vector3.up, 4, capStart: true);
        for (int i = 0; i < 4; i++)
            m.AddPlate(
                Quaternion.AngleAxis(90f * i, Vector3.forward),
                0.16f,
                new(0f, 2.1f),
                new(i % 2 == 0 ? 0.65f : 0.42f, 1.65f),
                new(0f, 2.95f)
            );
        return m.Build("FarsightVolleyArrow");
    }

    private static void AddRod(Builder m, int segments, float back, float front, float radius)
    {
        var rings = new Vector2[] { new(back, radius), new(front, radius) };
        m.AddLathe(rings, Vector3.forward, Vector3.right, Vector3.up, segments, true, true);
    }

    private static void AddNock(Builder m, float back, float front, float radius)
    {
        float slot = radius * 0.35f;
        m.AddBox(new Vector3(-radius, -radius, back), new Vector3(-slot, radius, front));
        m.AddBox(new Vector3(slot, -radius, back), new Vector3(radius, radius, front));
    }

    private static bool ApplyArrow(string path, Mesh mesh, params Material[] details)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            Transform visual = root.transform.Find("Visual");
            if (visual == null)
            {
                Debug.LogError($"[Projectiles] {path} has no Visual child.");
                return false;
            }

            visual.localRotation = Quaternion.identity;
            visual.localScale = Vector3.one;
            SetVisual(visual.GetComponent<MeshFilter>(), mesh, details);
            PrefabUtility.SaveAsPrefabAsset(root, path);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // Keeps the first material and replaces the rest with the details.
    private static void SetVisual(MeshFilter filter, Mesh mesh, Material[] details)
    {
        filter.sharedMesh = mesh;
        if (details.Length == 0)
            return;

        var renderer = filter.GetComponent<MeshRenderer>();
        var materials = new List<Material> { renderer.sharedMaterial };
        materials.AddRange(details);
        renderer.sharedMaterials = materials.ToArray();
    }

    // Pellets are variants of the two rounds so Bullet, the rigidbody, team materials and the SphereCollider stay inherited.
    private static bool ApplyPellets(Mesh mesh)
    {
        bool blue = WriteRoundVariant(RoundPrefabPath, PelletBluePrefabPath, "PelletBlue", mesh);
        bool red = WriteRoundVariant(RoundRedPrefabPath, PelletRedPrefabPath, "PelletRed", mesh);
        if (!blue || !red)
            return false;

        var data = AssetDatabase.LoadAssetAtPath<UnitData>(RamrodDataPath);
        if (data == null)
        {
            Debug.LogError($"[Projectiles] Missing {RamrodDataPath}.");
            return false;
        }

        data.blueBulletPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PelletBluePrefabPath);
        data.redBulletPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PelletRedPrefabPath);
        EditorUtility.SetDirty(data);
        return true;
    }

    private static bool WriteRoundVariant(
        string basePath,
        string variantPath,
        string variantName,
        Mesh mesh,
        params Material[] details
    )
    {
        var baseAsset = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
        if (baseAsset == null)
        {
            Debug.LogError($"[Projectiles] Missing {basePath}.");
            return false;
        }

        // Staged in a preview scene so building does not dirty whichever scene is open.
        Scene staging = EditorSceneManager.NewPreviewScene();
        try
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(baseAsset, staging);
            instance.name = variantName;

            var filter = instance.GetComponentInChildren<MeshFilter>();
            if (filter == null)
            {
                Debug.LogError($"[Projectiles] {basePath} has no MeshFilter.");
                return false;
            }

            SetVisual(filter, mesh, details);
            PrefabUtility.SaveAsPrefabAsset(instance, variantPath);
            return true;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(staging);
        }
    }

    private static bool ApplyGrenade(Mesh mesh, Material fittings)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(GrenadePrefabPath);
        if (root == null)
        {
            Debug.LogError($"[Projectiles] Missing {GrenadePrefabPath}.");
            return false;
        }

        try
        {
            var filter = root.GetComponent<MeshFilter>();
            var renderer = root.GetComponent<MeshRenderer>();
            if (filter == null || renderer == null)
            {
                Debug.LogError("[Projectiles] Grenade has no MeshFilter/MeshRenderer.");
                return false;
            }

            filter.sharedMesh = mesh;

            Material shell = AssetDatabase.LoadAssetAtPath<Material>(GrenadeMaterialPath);
            if (shell == null)
                shell = renderer.sharedMaterial;
            renderer.sharedMaterials = new[] { shell, fittings };

            PrefabUtility.SaveAsPrefabAsset(root, GrenadePrefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static Material EnsureFittingsMaterial()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(FittingsMaterialPath);
        if (existing != null)
            return existing;

        Material shell = AssetDatabase.LoadAssetAtPath<Material>(GrenadeMaterialPath);
        Shader shader =
            shell != null ? shell.shader : Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            Debug.LogError("[Projectiles] No URP Lit shader for the fittings material.");
            return shell;
        }

        var material = new Material(shader) { name = "GrenadeFittings" };
        var ink = new Color(0.105f, 0.115f, 0.125f, 1f);
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", ink);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", ink);
        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", 0.35f);
        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", 0f);

        AssetDatabase.CreateAsset(material, FittingsMaterialPath);
        return material;
    }

    // ================================================================= asset plumbing

    // Rewrites in place so every prefab already pointing at the asset keeps pointing at it.
    private static Mesh WriteMesh(Mesh mesh, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        existing.Clear();
        existing.vertices = mesh.vertices;
        existing.normals = mesh.normals;
        existing.uv = mesh.uv;
        existing.subMeshCount = mesh.subMeshCount;
        for (int i = 0; i < mesh.subMeshCount; i++)
            existing.SetTriangles(mesh.GetTriangles(i), i);
        existing.RecalculateBounds();
        EditorUtility.SetDirty(existing);
        return existing;
    }

    private static void EnsureFolder(string folder)
    {
        string trimmed = folder.TrimEnd('/');
        if (AssetDatabase.IsValidFolder(trimmed))
            return;

        string parent = Path.GetDirectoryName(trimmed)?.Replace('\\', '/');
        string leaf = Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    // ================================================================= geometry

    // Winding comes from a normal hint, as in ArenaBuilder.MeshBuilder.
    private class Builder
    {
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector3> normals = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<List<int>> submeshes = new() { new List<int>() };

        public int Submesh { get; set; }

        private List<int> Triangles
        {
            get
            {
                while (submeshes.Count <= Submesh)
                    submeshes.Add(new List<int>());
                return submeshes[Submesh];
            }
        }

        public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normalHint)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f)
                return;
            n.Normalize();
            if (Vector3.Dot(n, normalHint) < 0f)
            {
                (b, c) = (c, b);
                n = -n;
            }

            int at = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            normals.Add(n);
            normals.Add(n);
            normals.Add(n);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(0.5f, 1f));
            Triangles.Add(at);
            Triangles.Add(at + 1);
            Triangles.Add(at + 2);
        }

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normalHint)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f)
                return;
            n.Normalize();
            if (Vector3.Dot(n, normalHint) < 0f)
            {
                (b, d) = (d, b);
                n = -n;
            }

            int at = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            for (int i = 0; i < 4; i++)
                normals.Add(n);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(1f, 1f));
            uvs.Add(new Vector2(0f, 1f));
            Triangles.Add(at);
            Triangles.Add(at + 1);
            Triangles.Add(at + 2);
            Triangles.Add(at);
            Triangles.Add(at + 2);
            Triangles.Add(at + 3);
        }

        // Profile is (distance along axis, radius) pairs; a zero-radius ring closes itself with a fan.
        public void AddLathe(
            IReadOnlyList<Vector2> profile,
            Vector3 axis,
            Vector3 u,
            Vector3 v,
            int segments,
            bool capStart = false,
            bool capEnd = false
        )
        {
            if (profile.Count < 2 || segments < 3)
                return;

            Vector3 Point(Vector2 ring, int segment)
            {
                float angle = segment / (float)segments * Mathf.PI * 2f;
                return axis * ring.x + (u * Mathf.Cos(angle) + v * Mathf.Sin(angle)) * ring.y;
            }

            for (int i = 0; i < profile.Count - 1; i++)
            {
                Vector2 lo = profile[i];
                Vector2 hi = profile[i + 1];

                for (int s = 0; s < segments; s++)
                {
                    int t = (s + 1) % segments;

                    // The outward hint is the ring's own direction, tilted along the axis by how
                    // much the profile is opening or closing across this band.
                    Vector3 mid = (Point(lo, s) + Point(lo, t) + Point(hi, s) + Point(hi, t)) * 0.25f;
                    Vector3 outward = Vector3.ProjectOnPlane(mid, axis);
                    if (outward.sqrMagnitude < 1e-10f)
                        outward = u;
                    Vector3 hint = (outward.normalized + axis * (lo.y - hi.y)).normalized;

                    if (lo.y <= 1e-6f)
                        AddTriangle(Point(lo, s), Point(hi, s), Point(hi, t), hint);
                    else if (hi.y <= 1e-6f)
                        AddTriangle(Point(lo, s), Point(lo, t), Point(hi, s), hint);
                    else
                        AddQuad(Point(lo, s), Point(lo, t), Point(hi, t), Point(hi, s), hint);
                }
            }

            if (capStart && profile[0].y > 1e-6f)
                Cap(profile[0], -axis);
            if (capEnd && profile[profile.Count - 1].y > 1e-6f)
                Cap(profile[profile.Count - 1], axis);

            void Cap(Vector2 ring, Vector3 facing)
            {
                Vector3 centre = axis * ring.x;
                for (int s = 0; s < segments; s++)
                {
                    int t = (s + 1) % segments;
                    AddTriangle(centre, Point(ring, s), Point(ring, t), facing);
                }
            }
        }

        public void AddBox(Vector3 min, Vector3 max)
        {
            var a = new Vector3(min.x, min.y, min.z);
            var b = new Vector3(max.x, min.y, min.z);
            var c = new Vector3(max.x, min.y, max.z);
            var d = new Vector3(min.x, min.y, max.z);
            var e = new Vector3(min.x, max.y, min.z);
            var f = new Vector3(max.x, max.y, min.z);
            var g = new Vector3(max.x, max.y, max.z);
            var h = new Vector3(min.x, max.y, max.z);

            AddQuad(a, b, f, e, Vector3.back);
            AddQuad(d, c, g, h, Vector3.forward);
            AddQuad(b, c, g, f, Vector3.right);
            AddQuad(a, d, h, e, Vector3.left);
            AddQuad(e, f, g, h, Vector3.up);
            AddQuad(a, b, c, d, Vector3.down);
        }

        // Outline is a convex loop of (distance from axis, z) points, extruded to a closed slab.
        public void AddPlate(Quaternion spin, float thickness, params Vector2[] outline)
        {
            Vector3 up = spin * Vector3.up * (thickness * 0.5f);
            Vector3 centre = Vector3.zero;
            var points = new Vector3[outline.Length];
            for (int i = 0; i < outline.Length; i++)
            {
                points[i] = spin * new Vector3(outline[i].x, 0f, outline[i].y);
                centre += points[i] / outline.Length;
            }

            for (int i = 0; i < points.Length; i++)
            {
                Vector3 a = points[i];
                Vector3 b = points[(i + 1) % points.Length];
                AddTriangle(centre + up, a + up, b + up, up);
                AddTriangle(centre - up, a - up, b - up, -up);
                AddQuad(a - up, b - up, b + up, a + up, (a + b) * 0.5f - centre);
            }
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++)
                mesh.SetTriangles(submeshes[i], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
