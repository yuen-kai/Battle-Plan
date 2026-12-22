using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class ArenaBuilder
{
    // ---------------------------------------------------------------- gameplay-derived geometry
    internal const float Cell = 2.7f;
    private const int Columns = 11;
    private const int Rows = 8;

    private const float BoardMinX = -Cell * 0.5f;
    private const float BoardMaxX = (Columns - 0.5f) * Cell;
    private const float BoardMinZ = -Cell * 0.5f;
    private const float BoardMaxZ = (Rows - 0.5f) * Cell;
    private const float BoardCentreX = (Columns - 1) * Cell * 0.5f;
    private const float BoardCentreZ = (Rows - 1) * Cell * 0.5f;

    private const float YCellSeparator = 0.000f;

    // cover kit envelope — all four variants share it exactly.
    private const float CoverHeight = 2.0f;
    private const float CoverBodyTop = 1.94f;   // the 0.12 cap occupies 1.94 → 2.06, centred on 2.0
    private const float CoverChamfer = 0.06f;
    private const int CoverTriBudget = 240;

    private const float BackdropBaseY = -0.8f;
    private const int BackdropBlockBudget = 40;
    private const int BackdropSeed = 20260725;


    // ================================================================================
    // LOOK VALUES — hexes are display sRGB; conversion to linear happens at bind time.
    // ================================================================================

    // Deliberately not const: a compile-time constant would make one branch unreachable code.
    private static readonly bool ApplyLookPass = true;

    // ---- sun ------------------------------------------------------------------
    private const float SunElevation = 52f;
    private const float SunAzimuth = 90f;
    internal static readonly Vector3 SunEuler = new(SunElevation, SunAzimuth, 0f);

    internal const float SunShadowStrength = 0.72f;
    internal const float SunShadowBias = 0.05f;
    internal const float SunShadowNormalBias = 0.4f;

    // ---- recorded environment (asserted, never overwritten) ---------------------
    internal const float RecordedSunIntensity = 1.25f;
    internal static readonly Color RecordedSunColour = new(1f, 0.97f, 0.91f, 1f);
    internal static readonly Color RecordedAmbientSky = new(0.72f, 0.84f, 0.91f, 1f);
    internal static readonly Color RecordedAmbientEquator = new(0.43f, 0.61f, 0.7f, 1f);
    internal static readonly Color RecordedAmbientGround = new(0.2f, 0.29f, 0.35f, 1f);
    internal const float RecordedAmbientIntensity = 0.78f;
    internal const float RecordedReflectionIntensity = 0.6f;
    // Clear Flags = Solid Color, background --bp-sky, no skybox.
    private const string SkyHex = "#CAD1D4";
    private static Color ClearColour => Hex(SkyHex);
    private const float EnvironmentDriftTolerance = 0.02f;

    // ---- material palette -------------------------------------------------------
    // Hex is display sRGB.
    private readonly struct MatSpec
    {
        public readonly string Name;
        public readonly string Hex;
        public readonly string Token;
        public readonly float Alpha;
        public readonly float Metallic;
        public readonly float Smoothness;
        public readonly string EmissionHex;   // null for non-emissive
        public readonly float EmissionGain;

        public MatSpec(string name, string token, string hex, float metallic, float smoothness,
            float alpha = 1f, string emissionHex = null, float emissionGain = 0f)
        {
            Name = name; Token = token; Hex = hex; Alpha = alpha; Metallic = metallic;
            Smoothness = smoothness; EmissionHex = emissionHex; EmissionGain = emissionGain;
        }
    }

    private static readonly MatSpec[] MapPalette =
    {
        new("Map_DeckA",        "--bp-ground-a",     "#A8B3B8", 0.00f, 0.12f),
        new("Map_DeckB",        "--bp-ground-b",     "#9FAAB0", 0.00f, 0.12f),
        new("Map_GridLine",     "--bp-ground-line",  "#6E7A80", 0.00f, 0.05f),

        new("Map_Cover",        "--bp-cover",        "#46525A", 0.00f, 0.18f),
        new("Map_WallCap",      "--bp-cover-cap",    "#ADC7D1", 0.00f, 0.18f),
        new("Map_CoverPlate",   "--bp-ground-paint", "#E8E2D4", 0.00f, 0.18f),

        new("Map_Backdrop",     "--bp-sky (-2)",     "#9BA1A3", 0.00f, 0.05f),
        new("Map_Void",         "--bp-table",        "#5E5346", 0.00f, 0.08f),
    };

    // ---- post stack -------------------------------------------------------------
    // Written into the volume profile asset by its own menu item.
    private const TonemappingMode Tonemap = TonemappingMode.Neutral;
    private const float PostExposure = 0f;
    private const float PostContrast = 14f;
    private const float PostSaturation = 8f;

    private const float BloomThreshold = 1.8f;
    private const float BloomIntensity = 0.5f;
    private const float BloomScatter = 0.55f;
    private const float BloomClamp = 8f;

    private const float WhiteBalanceTemperature = 6f;
    private const float WhiteBalanceTint = 0f;
    private static readonly Color SplitToningShadows = new(0.2431f, 0.3569f, 0.4510f, 1f);   // #3E5B73
    private static readonly Color SplitToningHighlights = new(1f, 0.9373f, 0.8235f, 1f);     // #FFEFD2
    private const float SplitToningBalance = 12f;

    private static readonly Color VignetteColour = new(0.2431f, 0.2980f, 0.3333f, 1f);       // #3E4C55
    private const float VignetteIntensity = 0.16f;
    private const float VignetteSmoothness = 0.45f;

    // URP shadow settings, applied by their own menu item.
    private const float UrpShadowDistance = 60f;
    private const int UrpShadowCascades = 2;
    private const float UrpCascade2Split = 0.15f;
    private const float UrpShadowDepthBias = 1.0f;
    private const float UrpShadowNormalBias = 1.0f;
    private const int UrpSoftShadowQuality = 2; // Medium

    // ============================ end look values ===================================

    // ---------------------------------------------------------------- asset paths
    internal const string ScenePath = "Assets/Scenes/Game.unity";
    private const string GridCellPrefabPath = "Assets/Prefabs/Map/GridCell.prefab";
    private const string WallPrefabPath = "Assets/Prefabs/Map/Wall.prefab";
    private const string MapMaterials = "Assets/Materials/Map/";
    private const string MeshFolder = "Assets/Meshes/Arena/";
    private const string VolumeProfilePath = "Assets/Settings/GameDaylight Volume Profile.asset";

    private const string ArenaRootName = "BattlePlanArena";
    private const string DeckRootName = "GridCells";
    private const string GeometryAssetPath = MeshFolder + "ArenaGeometry.asset";

    // Never list "Walls" (in-scene NetworkObjects) or "Directional Light" here.
    private static readonly string[] LegacyRoots = { "ArenaDressing" };

    // ================================================================= menu entry points

    [MenuItem("Battle Plan/Art/Build Arena", false, 10)]
    public static void BuildArena()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            EditorUtility.DisplayDialog(
                "Battle Plan arena",
                $"Open {ScenePath} before running this. The builder only ever edits the active scene.",
                "OK");
            return;
        }

        if (!VerifyGameplayInvariants())
            return;

        try
        {
            EditorUtility.DisplayProgressBar("Arena", "Applying the material palette", 0.03f);
            ApplyMaterialPalette();

            EditorUtility.DisplayProgressBar("Arena", "Building cover kit meshes", 0.20f);
            Dictionary<string, Mesh> kit = BuildCoverKitMeshes();

            EditorUtility.DisplayProgressBar("Arena", "Rebuilding the wall prefab", 0.35f);
            RebuildWallPrefab(kit);

            EditorUtility.DisplayProgressBar("Arena", "Rebuilding the deck", 0.50f);
            GameObject arena = ResetArenaRoot(scene);
            BeginGeometryLibrary();
            RebuildDeck(scene);

            EditorUtility.DisplayProgressBar("Arena", "Placing the backdrop", 0.70f);
            BuildBackdrop(arena);

            EditorUtility.DisplayProgressBar("Arena", "Lighting and post", 0.90f);
            if (ApplyLookPass)
            {
                AimSun();
                VerifyEnvironment();
                ApplyPostStack();
                ApplyCameraAndVolume();
            }
            else
            {
                Debug.Log("[Arena] Look pass skipped (ApplyLookPass is false). Structure only.");
            }
            RetireLegacyRoots(scene);
            EndGeometryLibrary();

            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log(
                "[Arena] Arena rebuilt. Remaining broker work: run 'Apply URP Shadow Settings' "
                + "and save the scene. HDR is already on across all four pipeline assets, and "
                + "reflections come from the skybox rather than a baked probe.");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    [MenuItem("Battle Plan/Art/Apply URP Shadow Settings", false, 30)]
    public static void ApplyUrpShadowSettings()
    {
        string[] guids = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset");
        int touched = 0;
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset == null)
                continue;

            var so = new SerializedObject(asset);
            SetIfPresent(so, "m_ShadowDistance", 60f);
            SetIfPresent(so, "m_ShadowCascadeCount", 2);
            SetIfPresent(so, "m_Cascade2Split", 0.15f);
            SetIfPresent(so, "m_ShadowDepthBias", 1.0f);
            SetIfPresent(so, "m_ShadowNormalBias", 1.0f);
            SetIfPresent(so, "m_SoftShadowsSupported", true);
            SetIfPresent(so, "m_SoftShadowQuality", 2); // Medium
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            touched++;
            Debug.Log($"[Arena] Shadow settings applied to {path}. HDR left untouched — that is a broker decision.");
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[Arena] URP shadow settings written to {touched} pipeline asset(s).");
    }

    private static bool VerifyGameplayInvariants()
    {
        var problems = new List<string>();

        if (!Mathf.Approximately(GameLoop.cellSize, Cell))
            problems.Add($"GameLoop.cellSize is {GameLoop.cellSize}, this builder is written for {Cell}.");
        // Read through locals so the compiler cannot fold the check away as unreachable.
        int columns = GridSystem.ColumnCount;
        int rows = GridSystem.RowCount;
        if (columns != Columns || rows != Rows)
            problems.Add($"Board is {columns}x{rows}, this builder is written for {Columns}x{Rows}.");
        foreach (MapDefinition map in MapCatalog.All)
        {
            if (map.Walls.Count == 0)
                problems.Add($"{map.DisplayName} has no walls; the cover kit would have nothing to place.");
            foreach (Vector2Int cell in map.Walls)
            {
                if (!GridSystem.IsCellInBounds(cell))
                    problems.Add($"{map.DisplayName} wall {cell} is off the board.");
            }
            if (map.HillCells.Count != 12)
                problems.Add($"{map.DisplayName} hill has {map.HillCells.Count} cells, expected 12.");
        }

        if (problems.Count == 0)
            return true;

        Debug.LogError("[Arena] Refusing to build:\n  " + string.Join("\n  ", problems));
        EditorUtility.DisplayDialog("Battle Plan arena",
            "Gameplay constants have moved. See the console.", "OK");
        return false;
    }

    // ================================================================= cover kit

    private static Dictionary<string, Mesh> BuildCoverKitMeshes()
    {
        EnsureFolder(MeshFolder);
        var kit = new Dictionary<string, Mesh>
        {
            ["Cover_Block"] = BuildCoverBody("Cover_Block"),
            ["Cover_Container"] = BuildCoverBody("Cover_Container"),
            ["Cover_Stack"] = BuildCoverBody("Cover_Stack"),
            ["Cover_Pillar"] = BuildCoverPillar(),
        };

        var saved = new Dictionary<string, Mesh>();
        foreach (var pair in kit)
        {
            int tris = pair.Value.triangles.Length / 3;
            if (tris > CoverTriBudget)
                Debug.LogWarning($"[Arena] {pair.Key} is {tris} tris, over the {CoverTriBudget} budget.");
            else
                Debug.Log($"[Arena] {pair.Key}: {tris} tris.");
            saved[pair.Key] = WriteMesh(pair.Value, MeshFolder + pair.Key + ".asset");
        }

        saved["Cover_PillarPlate"] = WriteMesh(BuildPillarPlate(), MeshFolder + "Cover_PillarPlate.asset");
        return saved;
    }

    private static Mesh BuildCoverBody(string name)
    {
        var m = new MeshBuilder();
        m.AddChamferedBox(Vector3.zero, Cell, Cell, 0f, CoverBodyTop, CoverChamfer);
        return m.Build(name);
    }

    private static Mesh BuildCoverPillar()
    {
        const float PillarChamfer = 0.25f;
        var m = new MeshBuilder();
        m.AddChamferedBox(Vector3.zero, Cell, Cell, 0f, CoverBodyTop, PillarChamfer);
        return m.Build("Cover_Pillar");
    }

    // Mounted 2 mm proud of the face to avoid z-fighting.
    private static Mesh BuildPillarPlate()
    {
        const float StripWidth = 0.90f;
        const float StripHeight = 0.06f;
        const float StripY = 1.10f;
        float z = -(Cell * 0.5f + 0.002f);

        var m = new MeshBuilder();
        m.AddQuad(
            new Vector3(-StripWidth * 0.5f, StripY - StripHeight * 0.5f, z),
            new Vector3(StripWidth * 0.5f, StripY - StripHeight * 0.5f, z),
            new Vector3(StripWidth * 0.5f, StripY + StripHeight * 0.5f, z),
            new Vector3(-StripWidth * 0.5f, StripY + StripHeight * 0.5f, z),
            Vector3.back);
        return m.Build("Cover_PillarPlate");
    }

    // ================================================================= wall prefab

    // Helper.heightOffset reads the collider's bounds to place spawned walls, so only the visuals may change.
    private static void RebuildWallPrefab(Dictionary<string, Mesh> kit)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(WallPrefabPath);
        if (root == null)
        {
            Debug.LogError($"[Arena] Could not open {WallPrefabPath}.");
            return;
        }

        try
        {
            var collider = root.GetComponent<MeshCollider>();
            if (collider == null || !collider.convex)
            {
                Debug.LogError("[Arena] Wall.prefab lost its convex MeshCollider. Aborting the prefab edit.");
                return;
            }
            Vector3 scale = root.transform.localScale;
            if (!Mathf.Approximately(scale.x, Cell) || !Mathf.Approximately(scale.y, CoverHeight)
                || !Mathf.Approximately(scale.z, Cell))
            {
                Debug.LogError($"[Arena] Wall.prefab scale is {scale}, expected ({Cell}, {CoverHeight}, {Cell}). Aborting.");
                return;
            }

            // Variants live on children; removing the root renderer leaves the collider and NetworkObject alone.
            var rootFilter = root.GetComponent<MeshFilter>();
            var rootRenderer = root.GetComponent<MeshRenderer>();
            if (rootRenderer != null) Object.DestroyImmediate(rootRenderer);
            if (rootFilter != null) Object.DestroyImmediate(rootFilter);

            Material cover = LoadMaterial("Map_Cover");
            Material plate = LoadMaterial("Map_CoverPlate");

            if (FindDescendant(root.transform, "TopCap") == null)
                Debug.LogWarning("[Arena] Wall.prefab has no TopCap child; the cover tops will be open.");

            string[] order = { "Cover_Block", "Cover_Container", "Cover_Stack", "Cover_Pillar" };
            var variantObjects = new GameObject[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                string name = order[i];
                Transform existing = FindDescendant(root.transform, name);
                if (existing != null) Object.DestroyImmediate(existing.gameObject);

                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                // Cancel the root's non-uniform scale so the kit meshes stay in world units, and
                // drop the child a full unit because the wall root sits at the block's centre.
                go.transform.localScale = new Vector3(1f / Cell, 1f / CoverHeight, 1f / Cell);
                go.transform.localPosition = new Vector3(0f, -0.5f, 0f);
                go.layer = root.layer;

                go.AddComponent<MeshFilter>().sharedMesh = kit[name];
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = cover;

                if (name == "Cover_Pillar")
                {
                    var strip = new GameObject("IDPlate");
                    strip.transform.SetParent(go.transform, false);
                    strip.layer = root.layer;
                    strip.AddComponent<MeshFilter>().sharedMesh = kit["Cover_PillarPlate"];
                    strip.AddComponent<MeshRenderer>().sharedMaterial = plate;
                }

                variantObjects[i] = go;
                go.SetActive(i == 0);
            }

            var chooser = root.GetComponent<CoverVariant>();
            if (chooser == null)
                chooser = root.AddComponent<CoverVariant>();
            chooser.variants = variantObjects;
            chooser.forcedVariant = -1;

            PrefabUtility.SaveAsPrefabAsset(root, WallPrefabPath);
            Debug.Log("[Arena] Wall.prefab rebuilt with the four-variant cover kit; collider and NetworkObject untouched.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ================================================================= deck

    private static void RebuildDeck(Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GridCellPrefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[Arena] Missing {GridCellPrefabPath}.");
            return;
        }

        RetuneGridCellPrefab();
        prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GridCellPrefabPath);

        Material deckA = LoadMaterial("Map_DeckA");
        Material deckB = LoadMaterial("Map_DeckB");

        GameObject deckRoot = FindRoot(scene, DeckRootName);
        if (deckRoot == null)
        {
            deckRoot = new GameObject(DeckRootName);
            SceneManager.MoveGameObjectToScene(deckRoot, scene);
        }
        deckRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        deckRoot.transform.localScale = Vector3.one;
        deckRoot.layer = LayerMask.NameToLayer("Grid");
        for (int i = deckRoot.transform.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(deckRoot.transform.GetChild(i).gameObject);

        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                var tile = (GameObject)PrefabUtility.InstantiatePrefab(prefab, deckRoot.transform);
                tile.name = $"Deck_{column:00}_{row:00}";
                tile.transform.localPosition = new Vector3(column * Cell, YCellSeparator, row * Cell);

                Material face = (column + row) % 2 == 1 ? deckB : deckA;

                Transform inner = FindDescendant(tile.transform, "Inner");
                if (inner != null && inner.TryGetComponent(out MeshRenderer innerRenderer))
                    innerRenderer.sharedMaterial = face;

                GameObjectUtility.SetStaticEditorFlags(tile, StaticEditorFlags.BatchingStatic);
            }
        }

        Debug.Log($"[Arena] Deck rebuilt: {Columns * Rows} checker tiles.");
    }

    // Mouse.GetGridCellUnderMouse raycasts this prefab's full-cell collider on the Grid layer; only the separator changes.
    private static void RetuneGridCellPrefab()
    {
        const float InnerScale = 0.9556f; // 0.9556 * 2.7 = 2.58 inner face -> 0.12 separator

        GameObject root = PrefabUtility.LoadPrefabContents(GridCellPrefabPath);
        if (root == null) return;

        try
        {
            if (root.layer != LayerMask.NameToLayer("Grid"))
                Debug.LogError("[Arena] GridCell.prefab is not on the Grid layer; board input will break.");
            if (root.GetComponent<MeshCollider>() == null)
                Debug.LogError("[Arena] GridCell.prefab lost its MeshCollider; board input will break.");

            if (root.TryGetComponent(out MeshRenderer separator))
                separator.sharedMaterial = LoadMaterial("Map_GridLine");

            Transform inner = FindDescendant(root.transform, "Inner");
            if (inner != null)
            {
                inner.localScale = Vector3.one * InnerScale;
                if (inner.TryGetComponent(out MeshRenderer innerRenderer))
                    innerRenderer.sharedMaterial = LoadMaterial("Map_DeckA");
            }

            PrefabUtility.SaveAsPrefabAsset(root, GridCellPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void BuildBackdrop(GameObject arena)
    {
        var group = Child(arena, "Backdrop");
        Material backdrop = LoadMaterial("Map_Backdrop");
        Material voidMat = LoadMaterial("Map_Void");

        AddBoxObject(group, "VoidFloor", voidMat,
            new Vector3(BoardCentreX - 90f, BackdropBaseY - 0.6f, BoardCentreZ - 90f),
            new Vector3(BoardCentreX + 90f, BackdropBaseY - 0.1f, BoardCentreZ + 90f));

        var rings = new[]
        {
            (inner: 6f, outer: 11f, minH: 1.5f, maxH: 2.4f, count: 16),
            (inner: 12f, outer: 17f, minH: 2.2f, maxH: 3.4f, count: 13),
            (inner: 18f, outer: 22f, minH: 3.0f, maxH: 5.0f, count: 11),
        };

        var rng = new System.Random(BackdropSeed);
        int placed = 0;
        for (int r = 0; r < rings.Length; r++)
        {
            var ring = rings[r];
            for (int i = 0; i < ring.count && placed < BackdropBlockBudget; i++)
            {
                float angle = (i + (r * 0.37f)) / ring.count * Mathf.PI * 2f;
                float height = Mathf.Lerp(ring.minH, ring.maxH, (float)rng.NextDouble());
                float width = Mathf.Lerp(2.2f, 6.5f, (float)rng.NextDouble());
                float depth = Mathf.Lerp(2.2f, 6.5f, (float)rng.NextDouble());
                // Clear the block's own half-size so the *face* honours the ring's inner radius,
                // not just its pivot.
                float distance = Mathf.Lerp(ring.inner, ring.outer, (float)rng.NextDouble())
                                 + Mathf.Max(width, depth) * 0.5f;

                // Project onto the board's own rectangle expanded by the ring distance. A circular
                // ring would dip inside the long edges and drop blocks on top of the rail.
                float halfX = (BoardMaxX - BoardMinX) * 0.5f + distance;
                float halfZ = (BoardMaxZ - BoardMinZ) * 0.5f + distance;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                float t = 1f / Mathf.Max(Mathf.Abs(cos) / halfX, Mathf.Abs(sin) / halfZ);
                float x = BoardCentreX + cos * t;
                float z = BoardCentreZ + sin * t;

                AddChamferedBoxObject(group, $"Backdrop_{r}_{i:00}", backdrop,
                    new Vector3(x - width * 0.5f, BackdropBaseY, z - depth * 0.5f),
                    new Vector3(x + width * 0.5f, BackdropBaseY + height, z + depth * 0.5f), 0.12f);
                placed++;
            }
        }
        Debug.Log($"[Arena] Backdrop: {placed} silhouette blocks (budget {BackdropBlockBudget}).");
    }

    // ================================================================= lighting, camera, post

    private static void AimSun()
    {
        Light sun = FindSun();
        if (sun == null)
        {
            Debug.LogError("[Arena] No directional light in the scene. The board's readability depends "
                           + "on real cast shadows; add one before building.");
            return;
        }

        sun.transform.rotation = Quaternion.Euler(SunEuler);
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = SunShadowStrength;
        sun.shadowBias = SunShadowBias;
        sun.shadowNormalBias = SunShadowNormalBias;
        EditorUtility.SetDirty(sun);

        float shadowLength = CoverHeight / Mathf.Tan(SunElevation * Mathf.Deg2Rad);
        Debug.Log($"[Arena] Sun aimed to elevation {SunElevation}, azimuth {SunAzimuth}. "
                  + $"Cover casts {shadowLength:0.00} m, {shadowLength / Cell:0.00} of a cell.");

        if (!Approximately(sun.intensity, RecordedSunIntensity))
        {
            Debug.LogWarning($"[Arena] Sun intensity is {sun.intensity}, not the recorded {RecordedSunIntensity}. "
                             + "The builder does not change it — flagging in case it drifted by accident.");
        }
        if (!Approximately(sun.color, RecordedSunColour))
        {
            Debug.LogWarning($"[Arena] Sun colour is {sun.color}, not the recorded {RecordedSunColour}. "
                             + "Left as found.");
        }
    }

    private static Light FindSun()
    {
        if (RenderSettings.sun != null)
            return RenderSettings.sun;

        return Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .FirstOrDefault(l => l.type == LightType.Directional);
    }

    private static void VerifyEnvironment()
    {
        if (RenderSettings.ambientMode != AmbientMode.Trilight)
        {
            Debug.LogWarning($"[Arena] Ambient mode is {RenderSettings.ambientMode}, not Gradient. "
                             + "The recorded daylight environment is a gradient; left as found.");
        }

        WarnOnDrift("ambient sky", RenderSettings.ambientSkyColor, RecordedAmbientSky);
        WarnOnDrift("ambient equator", RenderSettings.ambientEquatorColor, RecordedAmbientEquator);
        WarnOnDrift("ambient ground", RenderSettings.ambientGroundColor, RecordedAmbientGround);

        if (!Approximately(RenderSettings.ambientIntensity, RecordedAmbientIntensity))
            Debug.LogWarning($"[Arena] Ambient intensity is {RenderSettings.ambientIntensity}, recorded {RecordedAmbientIntensity}.");
        if (!Approximately(RenderSettings.reflectionIntensity, RecordedReflectionIntensity))
            Debug.LogWarning($"[Arena] Reflection intensity is {RenderSettings.reflectionIntensity}, recorded {RecordedReflectionIntensity}.");

        if (RenderSettings.skybox == null)
        {
            Debug.LogWarning("[Arena] No skybox material. Default reflections are sourced from it at "
                             + $"{RecordedReflectionIntensity} intensity, so clearing it flattens every "
                             + "smooth surface on the board.");
        }
    }

    private static void WarnOnDrift(string label, Color actual, Color recorded)
    {
        if (Approximately(actual, recorded)) return;
        Debug.LogWarning($"[Arena] Scene {label} is {actual}, recorded {recorded}. Left as found.");
    }

    private static bool Approximately(float a, float b) =>
        Mathf.Abs(a - b) <= EnvironmentDriftTolerance;

    private static bool Approximately(Color a, Color b) =>
        Approximately(a.r, b.r) && Approximately(a.g, b.g) && Approximately(a.b, b.b);

    private static void ApplyCameraAndVolume()
    {
        Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Camera cam in cameras)
        {
            // Scoped to Solid Color so overlay and skybox cameras are left alone.
            if (cam.clearFlags != CameraClearFlags.SolidColor)
            {
                Debug.LogWarning($"[Arena] '{cam.name}' clears with {cam.clearFlags}. The board wants "
                                 + "Solid Color and no skybox. Left as found — a non-solid clear is "
                                 + "a deliberate rig choice, not drift.");
            }
            else if (!Approximately(cam.backgroundColor, ClearColour))
            {
                Color was = cam.backgroundColor;
                cam.backgroundColor = ClearColour;
                EditorUtility.SetDirty(cam);
                Debug.Log($"[Arena] '{cam.name}' clear colour {was} -> --bp-sky {SkyHex} = {ClearColour}.");
            }

            var data = cam.GetUniversalAdditionalCameraData();
            if (data != null && !data.renderPostProcessing)
            {
                data.renderPostProcessing = true;
                EditorUtility.SetDirty(cam);
                Debug.Log($"[Arena] Enabled post-processing on '{cam.name}'. It was off, so the volume profile was doing nothing.");
            }
        }

        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
        if (profile == null)
        {
            Debug.LogError($"[Arena] Missing {VolumeProfilePath}.");
            return;
        }

        Volume[] volumes = Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Volume global = volumes.FirstOrDefault(v => v.isGlobal) ?? volumes.FirstOrDefault();
        if (global == null)
        {
            Debug.LogWarning("[Arena] No Volume in the scene; add one or the profile will not apply.");
            return;
        }

        global.sharedProfile = profile;
        global.isGlobal = true;
        global.priority = Mathf.Max(global.priority, 1f);
        EditorUtility.SetDirty(global);
        Debug.Log($"[Arena] '{global.name}' now points at {Path.GetFileNameWithoutExtension(VolumeProfilePath)} "
                  + "(scene override only; the Color Grade prefab asset and GameDaylight are untouched).");
    }

    // ================================================================= material palette

    // Mesh assets are overwritten in place so the GUIDs the wall prefab holds survive.
    [MenuItem("Battle Plan/Art/Build Cover Kit", false, 11)]
    public static void BuildCoverKit()
    {
        foreach (var pair in BuildCoverKitMeshes())
            Debug.Log($"[Arena] {pair.Key}: {pair.Value.triangles.Length / 3} tris.");
        AssetDatabase.SaveAssets();
    }

    [MenuItem("Battle Plan/Art/Apply Material Palette", false, 12)]
    public static void ApplyMaterialPalette()
    {
        int written = 0;
        foreach (MatSpec spec in MapPalette)
        {
            string path = MapMaterials + spec.Name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Debug.LogError($"[Arena] Palette row '{spec.Name}' has no material at {path}.");
                continue;
            }

            Color srgb = Hex(spec.Hex);
            srgb.a = spec.Alpha;

            mat.SetColor("_BaseColor", srgb);
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", srgb);
            mat.SetFloat("_Metallic", spec.Metallic);
            mat.SetFloat("_Smoothness", spec.Smoothness);
            ClearAlbedoMap(mat);

            if (spec.EmissionHex != null)
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                mat.SetColor("_EmissionColor", Hex(spec.EmissionHex) * spec.EmissionGain);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", Color.black);
            }

            EditorUtility.SetDirty(mat);
            written++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[Arena] Material palette applied to {written} materials.");
    }

    private static void ClearAlbedoMap(Material mat)
    {
        foreach (string property in new[] { "_BaseMap", "_MainTex" })
        {
            if (!mat.HasProperty(property))
                continue;
            if (mat.GetTexture(property) != null)
                Debug.Log($"[Arena] Cleared {property} on {mat.name}; palette rows are flat colour.");
            mat.SetTexture(property, null);
            mat.SetTextureScale(property, Vector2.one);
            mat.SetTextureOffset(property, Vector2.zero);
        }
    }

    [MenuItem("Battle Plan/Art/Apply Post Stack", false, 13)]
    public static void ApplyPostStack()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
        if (profile == null)
        {
            Debug.LogError($"[Arena] Missing {VolumeProfilePath}.");
            return;
        }

        if (profile.TryGet(out Tonemapping tonemapping))
        {
            tonemapping.active = true;
            Override(tonemapping.mode, Tonemap);
        }

        if (profile.TryGet(out ColorAdjustments grade))
        {
            grade.active = true;
            Override(grade.postExposure, PostExposure);
            Override(grade.contrast, PostContrast);
            Override(grade.saturation, PostSaturation);
            Override(grade.colorFilter, Color.white);
        }

        if (profile.TryGet(out Bloom bloom))
        {
            bloom.active = true;
            Override(bloom.threshold, BloomThreshold);
            Override(bloom.intensity, BloomIntensity);
            Override(bloom.scatter, BloomScatter);
            Override(bloom.clamp, BloomClamp);
            Override(bloom.highQualityFiltering, true);
        }

        if (profile.TryGet(out Vignette vignette))
        {
            vignette.active = true;
            Override(vignette.color, VignetteColour);
            Override(vignette.intensity, VignetteIntensity);
            Override(vignette.smoothness, VignetteSmoothness);
            Override(vignette.rounded, false);
        }

        // Absent from the shipped profile, so these must be added rather than fetched.
        WhiteBalance whiteBalance = GetOrAdd<WhiteBalance>(profile);
        whiteBalance.active = true;
        Override(whiteBalance.temperature, WhiteBalanceTemperature);
        Override(whiteBalance.tint, WhiteBalanceTint);

        SplitToning splitToning = GetOrAdd<SplitToning>(profile);
        splitToning.active = true;
        Override(splitToning.shadows, SplitToningShadows);
        Override(splitToning.highlights, SplitToningHighlights);
        Override(splitToning.balance, SplitToningBalance);

        DisableIfPresent<FilmGrain>(profile);
        DisableIfPresent<ChromaticAberration>(profile);
        DisableIfPresent<DepthOfField>(profile);
        DisableIfPresent<MotionBlur>(profile);

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Arena] Post stack written to {Path.GetFileNameWithoutExtension(VolumeProfilePath)}: "
                  + $"{Tonemap} tonemapping, saturation {PostSaturation}, bloom threshold {BloomThreshold}.");
    }

    private static void Override<T>(VolumeParameter<T> parameter, T value)
    {
        parameter.overrideState = true;
        parameter.value = value;
    }

    private static void DisableIfPresent<T>(VolumeProfile profile) where T : VolumeComponent
    {
        if (profile.TryGet(out T component))
            component.active = false;
    }

    private static T GetOrAdd<T>(VolumeProfile profile) where T : VolumeComponent
        => profile.TryGet(out T component) ? component : profile.Add<T>(true);

    private static void RetireLegacyRoots(Scene scene)
    {
        foreach (string name in LegacyRoots)
        {
            GameObject go = FindRoot(scene, name);
            if (go == null) continue;
            Object.DestroyImmediate(go);
            Debug.Log($"[Arena] Retired legacy root '{name}'.");
        }

        GameObject walls = FindRoot(scene, "Walls");
        if (walls != null)
        {
            walls.SetActive(false);
            Debug.LogWarning("[Arena] Scene root 'Walls' still holds disabled in-scene Wall "
                             + "NetworkObjects from the old board. Left in place and inactive — "
                             + "removing in-scene NetworkObjects is a multiplayer call, not an art one.");
        }
    }

    // ================================================================= scene / asset helpers

    private static GameObject ResetArenaRoot(Scene scene)
    {
        GameObject existing = FindRoot(scene, ArenaRootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var arena = new GameObject(ArenaRootName);
        SceneManager.MoveGameObjectToScene(arena, scene);
        arena.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        return arena;
    }

    private static GameObject FindRoot(Scene scene, string name) =>
        scene.GetRootGameObjects().FirstOrDefault(go => go.name == name);

    private static GameObject Child(GameObject parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        return go;
    }

    private static Transform FindDescendant(Transform root, string name) =>
        root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name && t != root);

    private static Material LoadMaterial(string name)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MapMaterials + name + ".mat");
        if (mat == null)
            Debug.LogError($"[Arena] Missing material {MapMaterials}{name}.mat");
        return mat;
    }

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
        existing.triangles = mesh.triangles;
        existing.RecalculateBounds();
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(mesh);
        return existing;
    }

    private static void EnsureFolder(string folder)
    {
        string trimmed = folder.TrimEnd('/');
        if (AssetDatabase.IsValidFolder(trimmed)) return;
        string parent = Path.GetDirectoryName(trimmed)?.Replace('\\', '/');
        string leaf = Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    private static void SetIfPresent(SerializedObject so, string property, float value)
    {
        SerializedProperty p = so.FindProperty(property);
        if (p != null) p.floatValue = value;
    }

    private static void SetIfPresent(SerializedObject so, string property, int value)
    {
        SerializedProperty p = so.FindProperty(property);
        if (p != null) p.intValue = value;
    }

    private static void SetIfPresent(SerializedObject so, string property, bool value)
    {
        SerializedProperty p = so.FindProperty(property);
        if (p != null) p.boolValue = value;
    }

    private static Color Hex(string hex)
    {
        if (!ColorUtility.TryParseHtmlString(hex, out Color c))
            Debug.LogError($"[Arena] Bad hex {hex}");
        return c;
    }

    // ================================================================= geometry emitters

    private static void AddBoxObject(GameObject parent, string name, Material material,
        Vector3 min, Vector3 max) => AddChamferedBoxObject(parent, name, material, min, max, 0f);

    private static void AddChamferedBoxObject(GameObject parent, string name, Material material,
        Vector3 min, Vector3 max, float chamfer)
    {
        Vector3 centre = (min + max) * 0.5f;
        var builder = new MeshBuilder();
        builder.AddChamferedBox(
            Vector3.zero, max.x - min.x, max.z - min.z,
            min.y - centre.y, max.y - centre.y, chamfer);

        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        go.transform.position = centre;

        go.AddComponent<MeshFilter>().sharedMesh = RegisterGeometry(builder.Build(name));
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
    }

    // ================================================================= generated geometry library

    // Generated meshes are sub-assets of one file; otherwise they would not survive a scene reload.
    private static Mesh geometryRoot;

    private static void BeginGeometryLibrary()
    {
        EnsureFolder(MeshFolder);
        geometryRoot = AssetDatabase.LoadAssetAtPath<Mesh>(GeometryAssetPath);
        if (geometryRoot == null)
        {
            geometryRoot = new Mesh { name = "ArenaGeometry" };
            AssetDatabase.CreateAsset(geometryRoot, GeometryAssetPath);
            return;
        }

        foreach (Object sub in AssetDatabase.LoadAllAssetRepresentationsAtPath(GeometryAssetPath))
            Object.DestroyImmediate(sub, true);
    }

    private static Mesh RegisterGeometry(Mesh mesh)
    {
        if (geometryRoot == null)
        {
            Debug.LogError("[Arena] Geometry library was not opened; mesh would not survive a scene reload.");
            return mesh;
        }
        AssetDatabase.AddObjectToAsset(mesh, geometryRoot);
        return mesh;
    }

    private static void EndGeometryLibrary()
    {
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(GeometryAssetPath, ImportAssetOptions.ForceUpdate);
        geometryRoot = null;
    }

    // Winding is derived from a normal hint so a mis-ordered corner can never produce an inside-out face.
    private class MeshBuilder
    {
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector3> normals = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<int> triangles = new();

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normalHint)
            => AddQuad(a, b, c, d, normalHint, Vector2.one);

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normalHint, Vector2 tiling)
        {
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            if (Vector3.Dot(n, normalHint) < 0f)
            {
                (b, d) = (d, b);
                n = -n;
            }

            int baseIndex = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (int i = 0; i < 4; i++) normals.Add(n);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(tiling.x, 0f));
            uvs.Add(new Vector2(tiling.x, tiling.y));
            uvs.Add(new Vector2(0f, tiling.y));
            triangles.Add(baseIndex); triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex); triangles.Add(baseIndex + 2); triangles.Add(baseIndex + 3);
        }

        public void AddChamferedBox(Vector3 centre, float sizeX, float sizeZ,
            float yMin, float yMax, float chamfer)
        {
            float hx = sizeX * 0.5f;
            float hz = sizeZ * 0.5f;
            chamfer = Mathf.Clamp(chamfer, 0f, Mathf.Min(Mathf.Min(hx, hz) * 0.5f, (yMax - yMin) * 0.5f));
            float shoulderY = yMax - chamfer;

            Vector3 O(float x, float y, float z) => centre + new Vector3(x, y, z);

            var bottom = new[] { O(-hx, yMin, -hz), O(hx, yMin, -hz), O(hx, yMin, hz), O(-hx, yMin, hz) };
            var shoulder = new[] { O(-hx, shoulderY, -hz), O(hx, shoulderY, -hz), O(hx, shoulderY, hz), O(-hx, shoulderY, hz) };

            var sideNormals = new[] { Vector3.back, Vector3.right, Vector3.forward, Vector3.left };
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                AddQuad(bottom[i], bottom[j], shoulder[j], shoulder[i], sideNormals[i]);
            }

            if (chamfer <= 0f)
            {
                AddQuad(shoulder[0], shoulder[1], shoulder[2], shoulder[3], Vector3.up);
            }
            else
            {
                float tx = hx - chamfer;
                float tz = hz - chamfer;
                var top = new[] { O(-tx, yMax, -tz), O(tx, yMax, -tz), O(tx, yMax, tz), O(-tx, yMax, tz) };
                // Adjacent chamfer quads share the corner diagonal exactly, so the surface closes
                // without corner triangles. Adding them would double-cover the corner.
                for (int i = 0; i < 4; i++)
                {
                    int j = (i + 1) % 4;
                    AddQuad(shoulder[i], shoulder[j], top[j], top[i], (sideNormals[i] + Vector3.up).normalized);
                }
                AddQuad(top[0], top[1], top[2], top[3], Vector3.up);
            }

            AddQuad(bottom[0], bottom[1], bottom[2], bottom[3], Vector3.down);
        }

        public void AddOpenBox(Vector3 min, Vector3 max, bool skipMinY = false, bool skipMaxY = false)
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
            if (!skipMaxY) AddQuad(e, f, g, h, Vector3.up);
            if (!skipMinY) AddQuad(a, b, c, d, Vector3.down);
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
