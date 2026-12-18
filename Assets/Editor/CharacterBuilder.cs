using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Contracts other code relies on:
// - The model hangs off one child of the unit root named Body: HitBody.Collect treats each unrecognised direct child as a body part.
// - Body/Anchors/LeftHand and Body/Anchors/RightHand exist: ArcSurge resolves Voltaic's lightning origin by those paths.
// - Surfaces are URP/Lit with flat _BaseColor and no albedo map: HitFlash, StunPulse and DiveRecoveryPulse push _BaseColor
//   through a property block, which a texture would multiply rather than replace.
// - One node carries the TeamIndicatorProp tag and its own renderer: Unit.SetTeamIndicators swaps slot 0 on that node only.
public static class CharacterBuilder
{
    private const string MeshFolder = "Assets/Meshes/Characters/";
    private const string MaterialFolder = "Assets/Materials/Characters/";
    private const string PrefabFolder = "Assets/Prefabs/Units/";
    private const string PortraitFolder = "Assets/Images/Portraits/Portrait_";

    private const string ModelRootName = "Body";
    private const string SurfaceName = "Mesh";
    private const string TeamPropName = "TeamKit";
    private const string AnchorsName = "Anchors";
    private const string TeamIndicatorTag = "TeamIndicatorProp";

    // Non-uniform; the model root takes the inverse back out (see FitUnderRoot).
    private static readonly Vector3 UnitRootScale = new(1.3f, 1f, 1.3f);

    // Crown to sole; the Roster ladder spreads characters +/-4% around this.
    private const float BaseHeight = 2.95f;

    [MenuItem("Battle Plan/Art/Build Characters", false, 12)]
    public static void BuildCharacters() => BuildAndLog(Roster);

    [MenuItem("Battle Plan/Art/Build Selected Character", true, 13)]
    private static bool ValidateBuildSelectedCharacter() => Find(Selection.activeObject?.name) != null;

    [MenuItem("Battle Plan/Art/Build Selected Character", false, 13)]
    private static void BuildSelectedCharacter() => BuildCharacter(Selection.activeObject.name);

    // Returns false if the name is not one of the generated characters.
    public static bool BuildCharacter(string name)
    {
        CharacterSpec spec = Find(name);
        if (spec == null)
        {
            Debug.LogError($"[Characters] No generated character called {name}.");
            return false;
        }

        return BuildAndLog(new[] { spec }) == 1;
    }

    private static CharacterSpec Find(string name) =>
        string.IsNullOrEmpty(name) ? null : Roster.FirstOrDefault(spec => spec.Name == name);

    private static int BuildAndLog(IReadOnlyList<CharacterSpec> specs)
    {
        EnsureFolder(MeshFolder);

        int written = 0;
        int triangles = 0;
        foreach (CharacterSpec spec in specs)
        {
            Rig rig = new(spec);

            MeshBuilder body = new();
            BuildBody(body, rig);

            // Kit defaults to the weapon hand; packs, cloaks and goggles override it in their own gear pass.
            body.Bone = (int)CharacterBone.HandR;
            spec.Gear(body, rig);

            Mesh bodyMesh = WriteMesh(Bind(body, rig, spec.Name + "_Body"), MeshFolder + spec.Name + "_Body.asset");

            MeshBuilder team = new();
            BuildTeamProp(team, rig);
            Mesh teamMesh = WriteMesh(Bind(team, rig, spec.Name + "_Team"), MeshFolder + spec.Name + "_Team.asset");

            if (!Apply(spec, rig, bodyMesh, teamMesh, body.SubmeshPaints))
                continue;

            written++;
            triangles += CountTriangles(bodyMesh) + CountTriangles(teamMesh);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(
            specs.Count == 1
                ? $"[Characters] Built {specs[0].Name}, {triangles} triangles."
                : $"[Characters] Built {written} of {specs.Count} units, {triangles} triangles total."
        );
        return written;
    }

    // Ramrod's file is still called Shotgunner because UnitData already points at that sprite.
    private static readonly (string Prefab, string Portrait)[] HandMadePortraits =
    {
        ("Soldier", "Soldier"),
        ("Commander", "Commander"),
        ("Sniper", "Sniper"),
        ("Ramrod", "Shotgunner"),
        ("PogoRider", "PogoRider"),
    };

    [MenuItem("Battle Plan/Art/Build Character Portraits", false, 14)]
    public static void BuildPortraits()
    {
        HeadshotFraming framing = HeadshotFraming.Default;
        int written = 0;
        int total = Roster.Length + HandMadePortraits.Length;

        foreach (CharacterSpec spec in Roster)
        {
            if (ShootPortrait(spec.PrefabPath, PortraitFolder + spec.Name + ".png", framing))
                written++;
        }

        foreach ((string prefab, string portrait) in HandMadePortraits)
        {
            if (ShootPortrait(PrefabFolder + prefab + ".prefab", PortraitFolder + portrait + ".png", framing))
                written++;
        }

        AssetDatabase.Refresh();
        Debug.Log($"[Characters] Re-shot {written} of {total} portraits.");
    }

    [MenuItem("Battle Plan/Art/Shoot Selected Character Portrait", true, 15)]
    private static bool ValidateShootSelectedPortrait() => PortraitStem(Selection.activeObject?.name) != null;

    [MenuItem("Battle Plan/Art/Shoot Selected Character Portrait", false, 15)]
    private static void ShootSelectedPortrait() => BuildPortrait(Selection.activeObject.name);

    public static bool BuildPortrait(string name)
    {
        string stem = PortraitStem(name);
        if (stem == null)
        {
            Debug.LogError($"[Characters] No unit prefab called {name}.");
            return false;
        }

        bool shot = ShootPortrait(PrefabFolder + name + ".prefab", PortraitFolder + stem + ".png", HeadshotFraming.Default);
        AssetDatabase.Refresh();
        Debug.Log(shot ? $"[Characters] Re-shot {stem} portrait." : $"[Characters] Could not shoot {name}.");
        return shot;
    }

    // Null if the name is not a unit.
    private static string PortraitStem(string name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        if (Find(name) != null)
            return name;

        foreach ((string prefab, string portrait) in HandMadePortraits)
        {
            if (prefab == name)
                return portrait;
        }
        return null;
    }

    private static bool ShootPortrait(string prefabPath, string portraitPath, HeadshotFraming framing)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            return false;

        GameObject model = Object.Instantiate(prefab);
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            StripForPortrait(model);
            ModelHeadshotRenderer.RenderAndSaveHeadshot(
                model,
                portraitPath,
                ModelHeadshotRenderer.DefaultWidth,
                ModelHeadshotRenderer.DefaultHeight,
                framing
            );
            return true;
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
    }

    // Destroyed rather than deactivated so a shield deployed on the prefab cannot decide the framing; the
    // renderer ignores what is switched off, but not what is switched on.
    private static void StripForPortrait(GameObject model)
    {
        Transform body = model.transform.Find(ModelRootName);
        if (body != null)
        {
            foreach (Transform child in model.transform.Cast<Transform>().ToArray())
            {
                if (child != body)
                    Object.DestroyImmediate(child.gameObject);
            }
            return;
        }

        foreach (Canvas canvas in model.GetComponentsInChildren<Canvas>(true))
            Object.DestroyImmediate(canvas.gameObject);
        foreach (VisionConeVisual cone in model.GetComponentsInChildren<VisionConeVisual>(true))
            Object.DestroyImmediate(cone.gameObject);

        foreach (string name in new[] { "BasePuck", "BasePuckRim", "VisionCone", "Shield" })
        {
            Transform found = model.transform.Find(name);
            if (found != null)
                Object.DestroyImmediate(found.gameObject);
        }
    }

    // ================================================================= palette

    private enum Paint
    {
        Suit,
        Kit,
        Metal,
        Skin,
        Ink,
        Accent,
        Trim,
        Eye,
    }

    // Values are display sRGB; URP converts at bind time. Existing materials are left alone.
    private static readonly (string Name, string Hex, float Metallic, float Smoothness, string EmissionHex, float EmissionGain)[]
        NewPaints =
        {
            ("Char_PlateSteel", "#4E5A63", 0.30f, 0.28f, null, 0f),
            ("Char_SentinelBlue", "#2F5F86", 0.00f, 0.14f, null, 0f),
            ("Char_BreachRust", "#8A4B2B", 0.00f, 0.12f, null, 0f),
            ("Char_FarsightMoss", "#3D5540", 0.00f, 0.10f, null, 0f),
            ("Char_OutriderSand", "#9A8A62", 0.00f, 0.12f, null, 0f),
            ("Char_VoltaicViolet", "#4C3F7A", 0.00f, 0.16f, null, 0f),
            ("Char_BlitzCrimson", "#8E2F36", 0.00f, 0.14f, null, 0f),
            ("Char_BlazerBlack", "#1A1C20", 0.00f, 0.17f, null, 0f),
            ("Char_TieRed", "#A2242A", 0.00f, 0.18f, null, 0f),
            ("Char_TieBlue", "#27477F", 0.00f, 0.20f, null, 0f),
            // Bloom thresholds at 1.8, so the coil sits just under it and only blooms on the frames ArcSurge drives.
            ("Char_ArcCyan", "#59D7E0", 0.00f, 0.55f, "#59D7E0", 1.45f),
        };

    // ================================================================= roster

    private sealed class CharacterSpec
    {
        public string Name;
        public float Height;
        public float Bulk;
        public Pose Pose;
        public Legs Legs;
        public Sleeves Sleeves;

        // Legs are Kit rather than Suit when set.
        public bool Trousers;

        public Crest Crest;

        public Vector3 WeaponNudge;
        public Vector3 WeaponTilt;
        public Vector3 RootScale;
        public string[] Paints;
        public System.Action<MeshBuilder, Rig> Gear;

        public string PrefabPath => PrefabFolder + Name + ".prefab";
    }

    private enum Pose
    {
        Rifle,
        Sidearm,
        Bow,
    }

    private enum Legs
    {
        Human,
        Sprung,
    }

    private enum Sleeves
    {
        Short,
        Long,
    }

    private enum Crest
    {
        Dome,
        Flat,
        Cap,
        Hood,
        Beanie,
    }

    private static readonly CharacterSpec[] Roster =
    {
        new()
        {
            Name = "Sentinel",
            Height = BaseHeight * 1.008f,
            Bulk = 1.26f,
            Pose = Pose.Sidearm,
            Legs = Legs.Human,
            Sleeves = Sleeves.Long,
            Crest = Crest.Dome,
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_SentinelBlue",
                "Char_PlateSteel",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_TealAccent",
                "Char_PlateSteel",
                "Char_White"
            ),
            Gear = GearSentinel,
        },
        new()
        {
            Name = "Breach",
            Height = BaseHeight * 1.036f,
            Bulk = 1.30f,
            Pose = Pose.Rifle,
            Legs = Legs.Human,
            Sleeves = Sleeves.Short,
            Trousers = true,
            Crest = Crest.Flat,
            WeaponNudge = new Vector3(0.006f, 0.062f, -0.014f),
            WeaponTilt = new Vector3(-8f, 17f, 0f),
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_BreachRust",
                "Char_KhakiGear",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_AmberPads",
                "Char_PlateSteel",
                "Char_White"
            ),
            Gear = GearBreach,
        },
        new()
        {
            Name = "Farsight",
            Height = BaseHeight * 1.020f,
            Bulk = 0.94f,
            Pose = Pose.Bow,
            Legs = Legs.Human,
            Sleeves = Sleeves.Long,
            Trousers = true,
            Crest = Crest.Hood,
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_FarsightMoss",
                "Char_CloakGray",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_AmberPads",
                "Char_HairBrown",
                "Char_White"
            ),
            Gear = GearFarsight,
        },
        new()
        {
            Name = "Outrider",
            Height = BaseHeight * 0.986f,
            Bulk = 0.96f,
            Pose = Pose.Rifle,
            Legs = Legs.Human,
            Sleeves = Sleeves.Short,
            Trousers = true,
            Crest = Crest.Cap,
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_OutriderSand",
                "Char_OliveFatigues",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_TealAccent",
                "Char_KhakiGear",
                "Char_White"
            ),
            Gear = GearOutrider,
        },
        new()
        {
            Name = "Salvo",
            Height = BaseHeight * 1.024f,
            Bulk = 1.22f,
            Pose = Pose.Rifle,
            Legs = Legs.Human,
            Sleeves = Sleeves.Short,
            Trousers = true,
            Crest = Crest.Flat,
            WeaponNudge = new Vector3(0f, -0.010f, 0f),
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_OliveFatigues",
                "Char_KhakiGear",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_AmberPads",
                "Char_PlateSteel",
                "Char_White"
            ),
            Gear = GearSalvo,
        },
        new()
        {
            Name = "Voltaic",
            Height = BaseHeight,
            Bulk = 1.00f,
            Pose = Pose.Sidearm,
            Legs = Legs.Human,
            Sleeves = Sleeves.Long,
            Crest = Crest.Beanie,
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_VoltaicViolet",
                "Char_TealAccent",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_ArcCyan",
                "Char_PlateSteel",
                "Char_White"
            ),
            Gear = GearVoltaic,
        },
        new()
        {
            Name = "Blitz",
            Height = BaseHeight * 0.948f,
            Bulk = 0.98f,
            Pose = Pose.Rifle,
            Legs = Legs.Sprung,
            Sleeves = Sleeves.Short,
            Trousers = true,
            Crest = Crest.Beanie,
            WeaponNudge = new Vector3(0f, -0.004f, -0.012f),
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_BlitzCrimson",
                "Char_JumpsuitOrange",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_TealAccent",
                "Char_PlateSteel",
                "Char_White"
            ),
            Gear = GearBlitz,
        },
        new()
        {
            Name = "President",
            Height = BaseHeight * 0.990f,
            Bulk = 0.92f,
            Pose = Pose.Sidearm,
            Legs = Legs.Human,
            Sleeves = Sleeves.Long,
            Crest = Crest.Beanie,
            RootScale = UnitRootScale,
            Paints = Named(
                "Char_BlazerBlack",
                "Char_White",
                "Char_Gunmetal",
                "Char_Skin",
                "Char_Black",
                "Char_TieBlue",
                "Char_CloakGray",
                "Char_White"
            ),
            Gear = GearPresident,
        },
    };

    private static string[] Named(params string[] paints) => paints;

    // ================================================================= the rig

    // Joint positions with the soles at y = 0 and the crown at y = 1, facing +Z.
    private sealed class Rig
    {
        internal readonly float Bulk;
        internal readonly Legs Legs;
        internal readonly Sleeves Sleeves;
        internal readonly Crest Crest;
        internal readonly bool Trousers;

        internal const float AnkleY = 0.158f;
        internal const float KneeY = 0.278f;
        internal const float HipY = 0.412f;
        internal const float WaistY = 0.470f;
        internal const float ChestY = 0.572f;
        internal const float ShoulderY = 0.676f;

        internal const float HeadY = 0.868f;
        internal const float HeadHalfX = 0.108f;
        internal const float HeadHalfY = 0.136f;
        internal const float HeadHalfZ = 0.112f;

        internal const float EyeY = 0.848f;
        internal const float MouthY = 0.800f;

        internal const float CrownY = 0.968f;

        internal readonly float WaistRadius,
            ChestRadius,
            ShoulderRadius;

        internal const float TorsoWidth = 2.02f;

        internal readonly float UpperArmR,
            ForearmR,
            HandR,
            ThighR,
            ShinR;

        internal readonly Vector3 ShoulderL,
            ShoulderR,
            ElbowL,
            ElbowR,
            WristL,
            WristR;
        internal readonly Vector3 HipL,
            HipR,
            KneeL,
            KneeR,
            AnkleL,
            AnkleR;

        internal readonly Vector3 WeaponOrigin;
        internal readonly Quaternion WeaponRot;

        internal Vector3 WeaponAxis => WeaponRot * Vector3.forward;
        internal Vector3 WeaponUp => WeaponRot * Vector3.up;
        internal Vector3 Head => new(0f, HeadY, 0f);
        internal Vector3 Chest => new(0f, ChestY, 0f);
        internal Vector3 Pelvis => new(0f, HipY, 0f);

        internal float ShoulderHalfX => ShoulderRadius * TorsoWidth;

        internal float ChestHalfZ => ChestRadius;

        internal Rig(CharacterSpec spec)
        {
            Bulk = spec.Bulk;
            Legs = spec.Legs;
            Sleeves = spec.Sleeves;
            Crest = spec.Crest;
            Trousers = spec.Trousers;

            WaistRadius = 0.064f * Bulk;
            ChestRadius = 0.070f * Bulk;
            ShoulderRadius = 0.074f * Bulk;

            UpperArmR = 0.063f * Bulk;
            ForearmR = 0.058f * Bulk;
            HandR = 0.062f * Bulk;
            ThighR = 0.058f * Bulk;
            ShinR = 0.050f * Bulk;

            float hipX = 0.052f * Bulk;
            HipL = new Vector3(-hipX, HipY, 0.002f);
            HipR = new Vector3(hipX, HipY, 0.002f);
            KneeL = new Vector3(-0.090f * Bulk, KneeY, 0.008f);
            KneeR = new Vector3(0.090f * Bulk, KneeY, 0.008f);
            AnkleL = new Vector3(-0.118f * Bulk, AnkleY, -0.002f);
            AnkleR = new Vector3(0.118f * Bulk, AnkleY, -0.002f);

            float armX = ShoulderHalfX * 0.78f;
            ShoulderL = new Vector3(-armX, ShoulderY - 0.008f, 0f);
            ShoulderR = new Vector3(armX, ShoulderY - 0.008f, 0f);

            switch (spec.Pose)
            {
                case Pose.Rifle:
                    WeaponOrigin = new Vector3(0.040f, ShoulderY - 0.040f, 0.188f) + spec.WeaponNudge;
                    WeaponRot = Quaternion.Euler(2f + spec.WeaponTilt.x, 16f + spec.WeaponTilt.y, spec.WeaponTilt.z);
                    WristR = WeaponOrigin - WeaponRot * Vector3.forward * 0.010f + new Vector3(0.010f, -0.028f, 0f);
                    WristL = WeaponOrigin + WeaponRot * Vector3.forward * 0.100f + new Vector3(-0.010f, -0.036f, 0f);
                    ElbowR = new Vector3(ShoulderR.x + 0.110f, ShoulderY - 0.050f, 0.020f);
                    ElbowL = new Vector3(ShoulderL.x - 0.090f, ShoulderY - 0.056f, 0.050f);
                    break;

                // The off hand stays free so Sentinel can hang a shield.
                case Pose.Sidearm:
                    WeaponOrigin = new Vector3(0.140f, ShoulderY - 0.020f, 0.210f) + spec.WeaponNudge;
                    WeaponRot = Quaternion.Euler(2f + spec.WeaponTilt.x, 12f + spec.WeaponTilt.y, spec.WeaponTilt.z);
                    WristR = WeaponOrigin - WeaponRot * Vector3.forward * 0.018f + new Vector3(0f, -0.024f, 0f);
                    WristL = new Vector3(ShoulderL.x - 0.150f, ShoulderY - 0.020f, 0.016f);
                    ElbowR = new Vector3(ShoulderR.x + 0.090f, ShoulderY - 0.016f, 0.080f);
                    ElbowL = new Vector3(ShoulderL.x - 0.074f, ShoulderY - 0.012f, 0.008f);
                    break;

                default:
                    WeaponOrigin = new Vector3(-0.100f, ShoulderY - 0.010f, 0.240f) + spec.WeaponNudge;
                    WeaponRot = Quaternion.Euler(spec.WeaponTilt.x, spec.WeaponTilt.y, 7f + spec.WeaponTilt.z);
                    WristL = WeaponOrigin;
                    WristR = new Vector3(0.090f, ShoulderY - 0.010f, 0.016f);
                    ElbowL = new Vector3(ShoulderL.x - 0.050f, ShoulderY - 0.030f, 0.110f);
                    ElbowR = new Vector3(ShoulderR.x + 0.100f, ShoulderY - 0.008f, -0.040f);
                    break;
            }
        }

        internal Vector3 OnWeapon(float distance) => WeaponOrigin + WeaponAxis * distance;

        // Local +Y runs down the weapon.
        internal Quaternion WeaponSection =>
            Quaternion.LookRotation(WeaponAxis, WeaponUp) * Quaternion.Euler(90f, 0f, 0f);
    }

    // ================================================================= the rig

    // Bones sit at the seams two solids interpenetrate at, so a re-proportioned character re-rigs itself.
    private static Vector3 Joint(CharacterBone bone, Rig r) =>
        bone switch
        {
            CharacterBone.Hips => r.Pelvis,

            // The waist rather than the hips, so a lean bends the torso out of the legs.
            CharacterBone.Torso => new Vector3(0f, Rig.WaistY, 0f),

            CharacterBone.Head => r.Head,
            CharacterBone.ShoulderL => r.ShoulderL,
            CharacterBone.ForearmL => r.ElbowL,
            CharacterBone.HandL => r.WristL,
            CharacterBone.ShoulderR => r.ShoulderR,
            CharacterBone.ForearmR => r.ElbowR,
            CharacterBone.HandR => r.WristR,
            CharacterBone.ThighL => r.HipL,
            CharacterBone.FootL => r.AnkleL,
            CharacterBone.ThighR => r.HipR,
            CharacterBone.FootR => r.AnkleR,

            // Both weapon pivots sit on the bore, the axis a rotor turns about.
            _ => r.WeaponOrigin,
        };

    // Body joints rest square; the weapon pivots are turned so local Y lies along the barrel. The aim lands on
    // Weapon and the rotor hangs off it so the rotor rests square, which CharacterSkeleton.IsPosed requires.
    private static Quaternion JointRest(CharacterBone bone, Rig r) =>
        bone == CharacterBone.Weapon || bone == CharacterBone.Rotor ? r.WeaponSection : Quaternion.identity;

    // Written against the parent's rest rotation rather than assuming it is square.
    private static (Vector3 Position, Quaternion Rotation) JointLocal(CharacterBone bone, Rig r)
    {
        if (CharacterSkeleton.IsRoot(bone))
            return (Joint(bone, r), JointRest(bone, r));

        CharacterBone parent = CharacterSkeleton.Parent(bone);
        Quaternion inverse = Quaternion.Inverse(JointRest(parent, r));
        return (inverse * (Joint(bone, r) - Joint(parent, r)), inverse * JointRest(bone, r));
    }

    // Inverse of each bone's rest in model space, so the mesh stays authored in absolute model coordinates.
    private static Matrix4x4[] BindPoses(Rig r)
    {
        Matrix4x4[] poses = new Matrix4x4[CharacterSkeleton.All.Length];
        foreach (CharacterBone bone in CharacterSkeleton.All)
            poses[(int)bone] = Matrix4x4.TRS(Joint(bone, r), JointRest(bone, r), Vector3.one).inverse;
        return poses;
    }

    // Rigid: every vertex is weighted one to a single bone. Skinning keeps every part in one renderer and one
    // mesh asset, which Unit.SetTeamIndicators, HitFlash and StunPulse expect.
    private static Mesh Bind(MeshBuilder builder, Rig r, string name)
    {
        Mesh mesh = builder.Build(name);

        IReadOnlyList<int> vertexBones = builder.VertexBones;
        BoneWeight[] weights = new BoneWeight[vertexBones.Count];
        for (int i = 0; i < weights.Length; i++)
            weights[i] = new BoneWeight { boneIndex0 = vertexBones[i], weight0 = 1f };

        mesh.bindposes = BindPoses(r);
        mesh.boneWeights = weights;
        return mesh;
    }

    // ================================================================= the shared body

    private static void BuildBody(MeshBuilder m, Rig r)
    {
        BuildTorso(m, r);
        BuildLegs(m, r);
        BuildArms(m, r);
        BuildHead(m, r);
        BuildFace(m, r);
    }

    private static void BuildTorso(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Torso;
        m.Paint = (int)Paint.Suit;
        m.AddTube(
            new[]
            {
                new Vector3(0f, Rig.HipY + 0.006f, 0f),
                new Vector3(0f, Rig.WaistY, 0f),
                new Vector3(0f, Rig.ChestY, 0.004f),
                new Vector3(0f, Rig.ShoulderY, 0f),
            },
            new[] { r.WaistRadius * 1.04f, r.WaistRadius, r.ChestRadius, r.ShoulderRadius },
            squash: new Vector3(Rig.TorsoWidth, 1f, 1f)
        );
    }

    private static void BuildLegs(MeshBuilder m, Rig r)
    {
        BuildLeg(m, r, CharacterBone.ThighL, CharacterBone.FootL, r.HipL, r.KneeL, r.AnkleL);
        BuildLeg(m, r, CharacterBone.ThighR, CharacterBone.FootR, r.HipR, r.KneeR, r.AnkleR);
    }

    private static void BuildLeg(
        MeshBuilder m,
        Rig r,
        CharacterBone thigh,
        CharacterBone foot,
        Vector3 hip,
        Vector3 knee,
        Vector3 ankle
    )
    {
        m.Bone = (int)thigh;
        m.Paint = (int)(r.Trousers ? Paint.Kit : Paint.Suit);
        if (r.Legs == Legs.Sprung)
        {
            m.AddTube(new[] { hip, knee }, new[] { r.ThighR, r.ShinR });

            m.Paint = (int)Paint.Metal;
            m.AddHelix(knee + new Vector3(0f, -0.006f, 0.004f), ankle + new Vector3(0f, 0.026f, 0f), r.ShinR * 1.20f, 0.015f, 3, 6);
        }
        else
        {
            m.AddTube(new[] { hip, knee, ankle }, new[] { r.ThighR, r.ShinR * 1.04f, r.ShinR });
        }

        m.Bone = (int)foot;
        m.Paint = (int)Paint.Ink;
        m.AddEllipsoid(
            new Vector3(ankle.x, 0.080f, ankle.z + 0.022f),
            new Vector3(r.ShinR * 1.22f, 0.080f, 0.088f),
            Quaternion.identity,
            12,
            7
        );
    }

    private static void BuildArms(MeshBuilder m, Rig r)
    {
        BuildArm(m, r, left: true, r.ShoulderL, r.ElbowL, r.WristL);
        BuildArm(m, r, left: false, r.ShoulderR, r.ElbowR, r.WristR);
    }

    private static void BuildArm(MeshBuilder m, Rig r, bool left, Vector3 shoulder, Vector3 elbow, Vector3 wrist)
    {
        CharacterBone[] chain = CharacterSkeleton.Arm(left);

        m.Bone = (int)chain[0];
        m.Paint = (int)Paint.Suit;
        m.AddTube(new[] { shoulder, elbow }, new[] { r.UpperArmR, r.ForearmR * 1.08f });

        m.Bone = (int)chain[1];
        m.Paint = (int)(r.Sleeves == Sleeves.Short ? Paint.Skin : Paint.Suit);
        m.AddTube(new[] { elbow, wrist }, new[] { r.ForearmR * 1.02f, r.ForearmR * 0.92f });

        m.Bone = (int)chain[2];
        m.Paint = (int)Paint.Skin;
        m.AddEllipsoid(wrist, Vector3.one * r.HandR, Quaternion.identity, 10, 6);
    }

    private static void BuildHead(MeshBuilder m, Rig r)
    {
        // The neck stays on the torso bone; bound to the head it swings out of the collar.
        m.Bone = (int)CharacterBone.Torso;
        m.Paint = (int)Paint.Skin;
        m.AddTube(
            new[] { new Vector3(0f, Rig.ShoulderY - 0.020f, -0.004f), new Vector3(0f, 0.772f, -0.002f) },
            new[] { 0.046f, 0.043f },
            roundStart: false,
            roundEnd: false
        );

        m.Bone = (int)CharacterBone.Head;
        m.AddEllipsoid(
            new Vector3(0f, Rig.HeadY, 0.002f),
            new Vector3(Rig.HeadHalfX, Rig.HeadHalfY, Rig.HeadHalfZ),
            Quaternion.identity,
            16,
            10
        );
    }

    private static void BuildFace(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Head;
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 eye = new(side * 0.052f, Rig.EyeY, 0.092f);

            m.Paint = (int)Paint.Eye;
            m.AddEllipsoid(eye, new Vector3(0.034f, 0.038f, 0.034f), Quaternion.identity, 10, 7);

            m.Paint = (int)Paint.Ink;
            m.AddEllipsoid(
                eye + new Vector3(side * 0.004f, -0.002f, 0.022f),
                new Vector3(0.016f, 0.017f, 0.016f),
                Quaternion.identity,
                8,
                5
            );
        }

        m.Paint = (int)Paint.Ink;
        m.AddTorus(new Vector3(0f, Rig.MouthY, 0.100f), Quaternion.Euler(90f, 0f, 0f), 0.016f, 0.008f, 12, 6);
    }

    // Its own mesh and renderer because Unit.SetTeamIndicators swaps slot 0 on the tagged node.
    private static void BuildTeamProp(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Head;

        switch (r.Crest)
        {
            case Crest.Dome:
                m.AddEllipsoid(
                    new Vector3(0f, Rig.CrownY, -0.002f),
                    new Vector3(Rig.HeadHalfX * 1.08f, 0.058f, Rig.HeadHalfZ * 1.04f),
                    Quaternion.identity,
                    16,
                    10
                );
                break;

            case Crest.Flat:
                m.AddTube(
                    new[] { new Vector3(0f, 0.952f, -0.002f), new Vector3(0f, 1.018f, -0.004f) },
                    new[] { Rig.HeadHalfX * 1.10f, Rig.HeadHalfX * 1.04f },
                    roundStart: false,
                    roundEnd: true,
                    segments: 16,
                    squash: new Vector3(1f, 1f, Rig.HeadHalfZ / Rig.HeadHalfX)
                );
                break;

            case Crest.Cap:
                m.AddEllipsoid(
                    new Vector3(0f, Rig.CrownY, -0.006f),
                    new Vector3(Rig.HeadHalfX * 1.04f, 0.054f, Rig.HeadHalfZ * 1.00f),
                    Quaternion.identity,
                    16,
                    10
                );
                m.AddEllipsoid(
                    new Vector3(0f, 0.944f, 0.102f),
                    new Vector3(Rig.HeadHalfX * 0.88f, 0.012f, 0.080f),
                    Quaternion.Euler(-8f, 0f, 0f),
                    12,
                    6
                );
                break;

            case Crest.Hood:
                m.AddEllipsoid(
                    new Vector3(0f, Rig.CrownY - 0.008f, -0.042f),
                    new Vector3(Rig.HeadHalfX * 1.10f, 0.062f, Rig.HeadHalfZ * 0.92f),
                    Quaternion.Euler(-14f, 0f, 0f),
                    16,
                    10
                );
                break;

            case Crest.Beanie:
            default:
                m.AddEllipsoid(
                    new Vector3(0f, Rig.CrownY + 0.006f, -0.002f),
                    new Vector3(Rig.HeadHalfX * 1.02f, 0.050f, Rig.HeadHalfZ * 0.98f),
                    Quaternion.identity,
                    16,
                    10
                );
                break;
        }
    }

    // ================================================================= per-character gear

    private static void GearSentinel(MeshBuilder m, Rig r)
    {
        Vector3 face = r.WristL + new Vector3(-0.020f, 0.020f, 0.090f);
        m.Bone = (int)CharacterBone.HandL;
        m.Paint = (int)Paint.Kit;
        m.AddEllipsoid(face, new Vector3(0.118f, 0.168f, 0.028f), Quaternion.Euler(-8f, -12f, 0f), 12, 8);

        Pistol(m, r);
    }

    private static void GearBreach(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Head;
        m.Paint = (int)Paint.Ink;
        m.AddEllipsoid(new Vector3(0f, Rig.MouthY + 0.004f, 0.108f), new Vector3(0.048f, 0.010f, 0.016f), Quaternion.identity, 10, 6);

        m.Bone = (int)CharacterBone.HandR;
        m.Paint = (int)Paint.Metal;
        Barrel(m, r, -0.200f, 0.260f, 0.048f);
        m.AddLathe(
            new[] { new Vector2(0.260f, 0.048f), new Vector2(0.310f, 0.072f), new Vector2(0.328f, 0.068f) },
            r.WeaponAxis,
            r.WeaponRot * Vector3.right,
            r.WeaponUp,
            r.WeaponOrigin,
            12,
            capEnd: true
        );
        m.Paint = (int)Paint.Ink;
        m.AddPrism(r.OnWeapon(-0.040f) - r.WeaponUp * 0.050f, r.WeaponSection, new Vector3(0.022f, 0.036f, 0.028f), 0.010f);
    }

    private static void GearFarsight(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Torso;
        m.Paint = (int)Paint.Kit;
        m.AddTube(
            new[]
            {
                new Vector3(0f, Rig.ShoulderY - 0.010f, -r.ChestHalfZ * 0.80f),
                new Vector3(0f, Rig.WaistY, -r.ChestHalfZ * 1.40f),
                new Vector3(0f, Rig.KneeY + 0.020f, -r.ChestHalfZ * 1.90f),
            },
            new[] { 0.028f, 0.026f, 0.024f },
            segments: 12,
            squash: new Vector3(r.ShoulderHalfX / 0.028f * 0.90f, 1f, 1f)
        );

        m.Paint = (int)Paint.Trim;
        m.AddTube(
            new[]
            {
                new Vector3(-0.070f, Rig.ChestY - 0.080f, -r.ChestHalfZ * 1.50f),
                new Vector3(-0.100f, Rig.ChestY + 0.090f, -r.ChestHalfZ * 1.78f),
            },
            new[] { 0.032f, 0.032f },
            segments: 10
        );

        // The whole bow rides the bow hand, so Farsight's draw arm is held still in the clips to keep the string whole.
        m.Bone = (int)CharacterBone.HandL;
        Quaternion bowRot = r.WeaponRot;
        Vector3[] limb =
        {
            r.WeaponOrigin + bowRot * new Vector3(0f, -0.258f, -0.032f),
            r.WeaponOrigin + bowRot * new Vector3(0f, -0.148f, 0.010f),
            r.WeaponOrigin + bowRot * new Vector3(0f, 0f, 0.024f),
            r.WeaponOrigin + bowRot * new Vector3(0f, 0.148f, 0.010f),
            r.WeaponOrigin + bowRot * new Vector3(0f, 0.258f, -0.032f),
        };
        m.AddTube(limb, new[] { 0.009f, 0.012f, 0.014f, 0.012f, 0.009f }, segments: 8);

        m.Paint = (int)Paint.Ink;
        Vector3 nock = r.WristR + new Vector3(0f, 0.014f, 0.012f);
        m.AddTube(new[] { limb[0], nock }, new[] { 0.004f, 0.004f }, segments: 5);
        m.AddTube(new[] { limb[4], nock }, new[] { 0.004f, 0.004f }, segments: 5);

        m.Paint = (int)Paint.Accent;
        m.AddTube(new[] { nock, nock + (limb[2] - nock) * 1.34f }, new[] { 0.005f, 0.005f }, segments: 6);
    }

    private static void GearOutrider(MeshBuilder m, Rig r)
    {
        Pack(m, r, Paint.Trim, 0.076f, 0.082f, 0.044f);
        Carbine(m, r, 0.320f, 0.034f);
    }

    private const int SalvoBarrels = 6;

    private const float SalvoCluster = 0.044f;

    private static void GearSalvo(MeshBuilder m, Rig r)
    {
        Quaternion stand = Quaternion.LookRotation(r.WeaponAxis, r.WeaponUp);
        Vector3 right = r.WeaponRot * Vector3.right;

        Vector3 Off(float forward, float rise, float side) =>
            r.OnWeapon(forward) + r.WeaponUp * rise + right * side;

        void Plate(float from, float to, float radius) =>
            m.AddLathe(
                new[] { new Vector2(from, radius), new Vector2(to, radius) },
                r.WeaponAxis,
                right,
                r.WeaponUp,
                r.WeaponOrigin,
                16,
                capStart: true,
                capEnd: true
            );

        m.Paint = (int)Paint.Ink;
        Block(m, r, -0.222f, -0.084f, 0.026f, 0.030f);

        m.Paint = (int)Paint.Metal;
        Block(m, r, -0.094f, 0.150f, 0.042f, 0.048f);

        m.Paint = (int)Paint.Ink;
        m.AddPrism(Off(-0.004f, -0.058f, 0f), stand * Quaternion.Euler(-14f, 0f, 0f), new Vector3(0.018f, 0.050f, 0.024f), 0.009f);
        m.AddPrism(Off(0.104f, -0.060f, 0f), stand * Quaternion.Euler(10f, 0f, 0f), new Vector3(0.017f, 0.050f, 0.022f), 0.008f);

        m.AddPrism(Off(0.006f, 0.070f, 0f), stand, new Vector3(0.012f, 0.024f, 0.013f), 0.005f);
        m.AddPrism(Off(0.122f, 0.070f, 0f), stand, new Vector3(0.012f, 0.024f, 0.013f), 0.005f);
        m.Paint = (int)Paint.Metal;
        m.AddPrism(Off(0.064f, 0.100f, 0f), r.WeaponSection, new Vector3(0.014f, 0.074f, 0.011f), 0.005f);

        m.Paint = (int)Paint.Accent;
        m.AddPrism(Off(0.126f, 0.104f, 0f), r.WeaponSection, new Vector3(0.010f, 0.014f, 0.009f), 0.004f);

        m.Paint = (int)Paint.Ink;
        Plate(0.144f, 0.164f, 0.082f);

        m.Paint = (int)Paint.Trim;
        m.AddLathe(
            new[]
            {
                new Vector2(0.150f, 0.052f),
                new Vector2(0.168f, 0.076f),
                new Vector2(0.284f, 0.076f),
                new Vector2(0.300f, 0.058f),
            },
            r.WeaponAxis,
            right,
            r.WeaponUp,
            r.WeaponOrigin,
            16,
            capStart: true,
            capEnd: true
        );

        m.Paint = (int)Paint.Metal;
        m.AddPrism(Off(0.225f, 0.078f, 0f), r.WeaponSection, new Vector3(0.014f, 0.058f, 0.010f), 0.005f);

        m.Paint = (int)Paint.Ink;
        Plate(0.286f, 0.306f, 0.082f);

        // Everything from here to the muzzle is the rotor; the drum behind it stays with the hand.
        m.Bone = (int)CharacterBone.Rotor;

        m.AddTube(
            new[] { r.OnWeapon(0.290f), r.OnWeapon(0.540f) },
            new[] { 0.014f, 0.014f },
            roundStart: false,
            roundEnd: false,
            segments: 10
        );

        m.Paint = (int)Paint.Metal;
        for (int i = 0; i < SalvoBarrels; i++)
        {
            float around = (i + 0.5f) / SalvoBarrels * Mathf.PI * 2f;
            Vector3 offset = right * (Mathf.Cos(around) * SalvoCluster) + r.WeaponUp * (Mathf.Sin(around) * SalvoCluster);
            m.AddTube(
                new[] { r.OnWeapon(0.298f) + offset, r.OnWeapon(0.536f) + offset },
                new[] { 0.0135f, 0.0135f },
                roundStart: false,
                roundEnd: false,
                segments: 9
            );
        }

        m.Paint = (int)Paint.Trim;
        Plate(0.478f, 0.506f, 0.062f);

        m.Paint = (int)Paint.Metal;
        m.AddLathe(
            new[] { new Vector2(0.540f, 0.016f), new Vector2(0.560f, 0.006f) },
            r.WeaponAxis,
            right,
            r.WeaponUp,
            r.WeaponOrigin,
            10,
            capEnd: true
        );

        m.Bone = (int)CharacterBone.HandR;

        m.Paint = (int)Paint.Metal;
        m.AddPrism(Off(0.200f, -0.126f, -0.008f), r.WeaponSection, new Vector3(0.032f, 0.058f, 0.052f), 0.012f);
        m.Paint = (int)Paint.Trim;
        foreach (float along in new[] { 0.156f, 0.244f })
            m.AddPrism(Off(along, -0.126f, -0.008f), r.WeaponSection, new Vector3(0.035f, 0.008f, 0.055f), 0.004f);

        m.Paint = (int)Paint.Accent;
        m.AddTube(
            new[]
            {
                Off(0.152f, -0.148f, 0.012f),
                Off(0.104f, -0.192f, 0.016f),
                Off(0.050f, -0.222f, 0.020f),
            },
            new[] { 0.014f, 0.014f, 0.013f },
            roundStart: false,
            roundEnd: false,
            segments: 8,
            squash: new Vector3(0.62f, 1f, 1f)
        );
    }

    private static void GearVoltaic(MeshBuilder m, Rig r)
    {
        Pack(m, r, Paint.Trim, 0.090f, 0.096f, 0.050f);

        m.Bone = (int)CharacterBone.Torso;
        m.Paint = (int)Paint.Accent;
        foreach (float side in new[] { -1f, 1f })
        {
            m.AddTorus(
                new Vector3(side * 0.094f, Rig.ChestY + 0.046f, -r.ChestHalfZ * 2.10f),
                Quaternion.Euler(0f, 0f, 90f),
                0.042f,
                0.013f,
                12,
                7
            );
        }

        // Emitter on the free forearm, the hand ArcSurge reads its origin from.
        Vector3 emitter = r.WristL + new Vector3(0f, 0.020f, 0.008f);
        m.Bone = (int)CharacterBone.HandL;
        m.Paint = (int)Paint.Accent;
        m.AddTorus(emitter, Quaternion.identity, r.ForearmR * 1.10f, 0.012f, 12, 6);

        m.Bone = (int)CharacterBone.HandR;
        m.Paint = (int)Paint.Metal;
        Block(m, r, -0.032f, 0.086f, 0.028f, 0.032f);
        m.Paint = (int)Paint.Ink;
        m.AddPrism(r.WristR + new Vector3(0f, -0.038f, -0.006f), r.WeaponSection, new Vector3(0.018f, 0.038f, 0.026f), 0.010f);
        m.Paint = (int)Paint.Accent;
        m.AddPrism(r.OnWeapon(0.032f) + r.WeaponUp * 0.030f, r.WeaponSection, new Vector3(0.010f, 0.050f, 0.010f), 0.004f);
        m.AddLathe(
            new[] { new Vector2(0.086f, 0.024f), new Vector2(0.106f, 0.030f), new Vector2(0.114f, 0.026f) },
            r.WeaponAxis,
            r.WeaponRot * Vector3.right,
            r.WeaponUp,
            r.WeaponOrigin,
            10,
            capEnd: true
        );
    }

    private static void GearBlitz(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Head;
        m.Paint = (int)Paint.Ink;
        m.AddTube(
            new[] { new Vector3(-0.098f, 0.902f, 0.016f), new Vector3(0f, 0.912f, 0.106f), new Vector3(0.098f, 0.902f, 0.016f) },
            new[] { 0.013f, 0.015f, 0.013f },
            segments: 7
        );
        m.Paint = (int)Paint.Accent;
        foreach (float side in new[] { -1f, 1f })
        {
            m.AddEllipsoid(
                new Vector3(side * 0.042f, 0.914f, 0.102f),
                new Vector3(0.026f, 0.021f, 0.016f),
                Quaternion.Euler(-28f, 0f, 0f),
                10,
                6
            );
        }

        m.Bone = (int)CharacterBone.HandR;
        m.Paint = (int)Paint.Metal;
        Block(m, r, -0.078f, 0.064f, 0.032f, 0.036f);
        Barrel(m, r, 0.064f, 0.198f, 0.022f);
        m.Paint = (int)Paint.Trim;
        Barrel(m, r, 0.090f, 0.168f, 0.028f);
        m.Paint = (int)Paint.Ink;
        m.AddPrism(r.WristR + new Vector3(0f, -0.038f, -0.006f), r.WeaponSection, new Vector3(0.018f, 0.040f, 0.030f), 0.010f);
        m.AddPrism(r.OnWeapon(-0.110f), r.WeaponSection, new Vector3(0.022f, 0.044f, 0.030f), 0.018f);
    }

    // Read off BuildTorso rather than restated so a panel cannot come loose from the chest.
    private static Vector4[] Chest(Rig r, float from, float to, float clearance, float spanLow, float spanHigh)
    {
        Vector4[] rows = new Vector4[7];
        for (int i = 0; i < rows.Length; i++)
        {
            float t = i / (float)(rows.Length - 1);
            float y = Mathf.Lerp(from, to, t);
            float radius = TorsoRadius(r, y) + clearance;
            rows[i] = new Vector4(y, radius * Rig.TorsoWidth, radius, Mathf.Lerp(spanLow, spanHigh, t));
        }
        return rows;
    }

    // Must match the tube BuildTorso builds.
    private static float TorsoRadius(Rig r, float y)
    {
        if (y <= Rig.WaistY)
            return Mathf.Lerp(r.WaistRadius * 1.04f, r.WaistRadius, Mathf.InverseLerp(Rig.HipY + 0.006f, Rig.WaistY, y));
        if (y <= Rig.ChestY)
            return Mathf.Lerp(r.WaistRadius, r.ChestRadius, Mathf.InverseLerp(Rig.WaistY, Rig.ChestY, y));
        if (y <= Rig.ShoulderY)
            return Mathf.Lerp(r.ChestRadius, r.ShoulderRadius, Mathf.InverseLerp(Rig.ChestY, Rig.ShoulderY, y));

        // Above the shoulder the tube is capped by a dome of its own radius.
        float over = Mathf.Clamp01((y - Rig.ShoulderY) / r.ShoulderRadius);
        return r.ShoulderRadius * Mathf.Sqrt(1f - over * over);
    }

    private static void GearPresident(MeshBuilder m, Rig r)
    {
        PresidentHead(m, r);
        PresidentSuit(m, r);
        Pistol(m, r);
    }

    private static void PresidentHead(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Head;
        m.Paint = (int)Paint.Ink;
        foreach (float side in new[] { -1f, 1f })
        {
            m.AddEllipsoid(
                new Vector3(side * 0.046f, Rig.EyeY + 0.040f, 0.088f),
                new Vector3(0.026f, 0.0075f, 0.012f),
                Quaternion.Euler(0f, 0f, side * 5f),
                8,
                5
            );
        }
    }

    private static void PresidentSuit(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.Torso;
        m.Paint = (int)Paint.Kit;
        m.AddPanel(Chest(r, 0.470f, 0.646f, 0.0015f, 0.34f, 0.46f), 0.002f, 8);
        m.AddPanel(Chest(r, 0.634f, 0.716f, 0.0015f, 0.56f, 0.30f), 0.002f, 8);

        foreach ((CharacterBone hand, Vector3 elbow, Vector3 wrist) in new[]
        {
            (CharacterBone.HandL, r.ElbowL, r.WristL),
            (CharacterBone.HandR, r.ElbowR, r.WristR),
        })
        {
            m.Bone = (int)hand;
            Vector3 along = (wrist - elbow).normalized;
            m.AddTube(
                new[] { wrist - along * 0.062f, wrist - along * 0.034f },
                new[] { r.ForearmR * 1.06f, r.ForearmR * 1.10f },
                roundStart: false,
                roundEnd: false,
                segments: 10
            );
        }

        m.Bone = (int)CharacterBone.Hips;
        m.Paint = (int)Paint.Accent;
        m.AddTaperedPrism(
            new Vector3(0f, 0.668f, 0.066f),
            Quaternion.Euler(-12f, 0f, 0f),
            new Vector2(0.011f, 0.013f),
            new Vector2(0.016f, 0.013f),
            0.024f,
            0.005f
        );
        m.AddTaperedPrism(
            new Vector3(0f, 0.556f, 0.064f),
            Quaternion.Euler(3f, 0f, 0f),
            new Vector2(0.014f, 0.011f),
            new Vector2(0.010f, 0.011f),
            0.090f,
            0.005f
        );

        m.Paint = (int)Paint.Suit;

        m.AddTube(
            new[] { new Vector3(0f, Rig.HipY + 0.024f, 0f), new Vector3(0f, Rig.HipY - 0.070f, 0f) },
            new[] { r.WaistRadius * 1.04f, r.WaistRadius * 1.24f },
            roundStart: false,
            roundEnd: false,
            segments: 14,
            squash: new Vector3(Rig.TorsoWidth, 1f, 1f)
        );
    }

    // ================================================================= shared gear pieces

    // Sized in half-extents.
    private static void Pack(MeshBuilder m, Rig r, Paint paint, float halfX, float halfY, float halfZ)
    {
        m.Bone = (int)CharacterBone.Torso;
        m.Paint = (int)paint;
        m.AddEllipsoid(
            new Vector3(0f, Rig.ChestY - 0.010f, -r.ChestHalfZ - halfZ * 0.72f),
            new Vector3(halfX, halfY, halfZ),
            Quaternion.Euler(-4f, 0f, 0f),
            12,
            8
        );
    }

    private static void Pistol(MeshBuilder m, Rig r)
    {
        m.Bone = (int)CharacterBone.HandR;
        m.Paint = (int)Paint.Metal;
        Block(m, r, -0.030f, 0.130f, 0.026f, 0.038f);
        m.Paint = (int)Paint.Ink;
        m.AddPrism(r.OnWeapon(-0.010f) - r.WeaponUp * 0.042f, r.WeaponSection, new Vector3(0.018f, 0.034f, 0.024f), 0.009f);
    }

    private static void Carbine(MeshBuilder m, Rig r, float length, float depth)
    {
        m.Bone = (int)CharacterBone.HandR;
        m.Paint = (int)Paint.Metal;
        Block(m, r, -0.080f, length * 0.42f, 0.030f, depth);
        Barrel(m, r, length * 0.42f, length, 0.022f);
        m.Paint = (int)Paint.Ink;
        m.AddPrism(r.OnWeapon(-0.020f) - r.WeaponUp * 0.042f, r.WeaponSection, new Vector3(0.018f, 0.034f, 0.024f), 0.009f);
        m.AddPrism(r.OnWeapon(-0.100f), r.WeaponSection, new Vector3(0.022f, 0.040f, 0.028f), 0.012f);
    }

    // from and to are distances from the grip along the weapon axis.
    private static void Barrel(MeshBuilder m, Rig r, float from, float to, float radius)
    {
        m.AddTube(
            new[] { r.OnWeapon(from), r.OnWeapon(to) },
            new[] { radius, radius },
            roundStart: false,
            roundEnd: false,
            segments: 10
        );
    }

    // from and to are distances from the grip along the weapon axis.
    private static void Block(MeshBuilder m, Rig r, float from, float to, float halfWidth, float halfHeight)
    {
        m.AddPrism(
            r.OnWeapon((from + to) * 0.5f),
            r.WeaponSection,
            new Vector3(halfWidth, (to - from) * 0.5f, halfHeight),
            Mathf.Min(halfWidth, halfHeight) * 0.5f
        );
    }

    // ================================================================= prefab wiring

    private static bool Apply(CharacterSpec spec, Rig rig, Mesh body, Mesh team, IReadOnlyList<int> paints)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(spec.PrefabPath);
        if (root == null)
        {
            Debug.LogError($"[Characters] Missing {spec.PrefabPath}.");
            return false;
        }

        try
        {
            Transform previous = root.transform.Find(ModelRootName);
            if (previous != null)
                Object.DestroyImmediate(previous.gameObject);

            GameObject model = new(ModelRootName);
            model.transform.SetParent(root.transform, false);
            model.transform.localScale = FitUnderRoot(spec.RootScale, spec.Height);
            model.transform.localPosition = new Vector3(0f, GroundLine(root), 0f);

            Transform[] bones = Skeleton(model.transform, rig);

            Material[] materials = new Material[paints.Count];
            for (int i = 0; i < paints.Count; i++)
                materials[i] = LoadPaint(spec.Paints[paints[i]]);

            AddSurface(model.transform, SurfaceName, body, materials, bones);

            GameObject teamProp = AddSurface(model.transform, TeamPropName, team, new[] { LoadPaint("Char_TeamBase") }, bones);
            teamProp.tag = TeamIndicatorTag;

            Animator animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                CharacterAnimationBuilder.ControllerPath(spec.Name)
            );
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            Transform anchors = new GameObject(AnchorsName).transform;
            anchors.SetParent(model.transform, false);
            Anchor(anchors, "Torso", rig.Chest);
            Anchor(anchors, "Head", rig.Head);
            Anchor(anchors, "Pelvis", rig.Pelvis);
            Anchor(anchors, "LeftForearm", Vector3.Lerp(rig.ElbowL, rig.WristL, 0.6f));
            Anchor(anchors, "RightForearm", Vector3.Lerp(rig.ElbowR, rig.WristR, 0.6f));
            Anchor(anchors, "LeftHand", rig.WristL);
            Anchor(anchors, "RightHand", rig.WristR);

            PrefabUtility.SaveAsPrefabAsset(root, spec.PrefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // The node name is load-bearing: Unit.SetTeamIndicators finds the tagged surface and tests read Body/Mesh.
    private static GameObject AddSurface(Transform parent, string name, Mesh mesh, Material[] materials, Transform[] bones)
    {
        GameObject surface = new(name);
        surface.transform.SetParent(parent, false);

        SkinnedMeshRenderer renderer = surface.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = mesh;
        renderer.bones = bones;
        renderer.rootBone = bones[(int)CharacterBone.Hips];
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        renderer.receiveShadows = true;
        renderer.quality = SkinQuality.Bone1;
        renderer.updateWhenOffscreen = false;

        // Culling bounds are left to Unity: a SkinnedMeshRenderer measures localBounds in the root bone's space, so
        // assigning model-space bounds shifts them up by the hip height and can cull small surfaces.
        return surface;
    }

    // Parented under the model root so clips written against CharacterSkeleton.Path bind from its Animator.
    private static Transform[] Skeleton(Transform model, Rig r)
    {
        Transform[] bones = new Transform[CharacterSkeleton.All.Length];

        foreach (CharacterBone bone in CharacterSkeleton.All)
        {
            Transform joint = new GameObject(bone.ToString()).transform;
            joint.SetParent(CharacterSkeleton.IsRoot(bone) ? model : bones[(int)CharacterSkeleton.Parent(bone)], false);

            (Vector3 position, Quaternion rotation) = JointLocal(bone, r);
            joint.localPosition = position;
            joint.localRotation = rotation;
            bones[(int)bone] = joint;
        }

        return bones;
    }

    private static void Anchor(Transform parent, string name, Vector3 position)
    {
        Transform anchor = new GameObject(name).transform;
        anchor.SetParent(parent, false);
        anchor.localPosition = position;
    }

    // NetworkHelper lifts the root by half its collider height, so the board sits at root-local -height/2; the
    // model stands on the top of the base puck, read off the prefab.
    private static float GroundLine(GameObject root)
    {
        Transform puck = root.transform.Find("BasePuck");
        if (puck != null)
            return puck.localPosition.y + puck.localScale.y;

        CapsuleCollider capsule = root.GetComponent<CapsuleCollider>();
        return capsule != null ? capsule.center.y - capsule.height * 0.5f : 0f;
    }

    // Cancels the root's non-uniform scale so a model authored one unit tall stands height tall.
    private static Vector3 FitUnderRoot(Vector3 rootScale, float height)
    {
        float uniform = height / rootScale.y;
        return new Vector3(uniform * rootScale.y / rootScale.x, uniform, uniform * rootScale.y / rootScale.z);
    }

    // ================================================================= asset plumbing

    private static Material LoadPaint(string name)
    {
        string path = MaterialFolder + name + ".mat";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
            return existing;

        foreach ((string paintName, string hex, float metallic, float smoothness, string emissionHex, float gain) in NewPaints)
        {
            if (paintName != name)
                continue;
            return CreatePaint(path, paintName, hex, metallic, smoothness, emissionHex, gain);
        }

        Debug.LogError($"[Characters] No material at {path} and no recipe for it.");
        return null;
    }

    private static Material CreatePaint(
        string path,
        string name,
        string hex,
        float metallic,
        float smoothness,
        string emissionHex,
        float gain
    )
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            Debug.LogError("[Characters] No URP Lit shader.");
            return null;
        }

        Material material = new(shader) { name = name };
        material.SetColor("_BaseColor", Hex(hex));
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", Hex(hex));
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);

        if (emissionHex != null)
        {
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor("_EmissionColor", Hex(emissionHex) * gain);
        }

        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static Color Hex(string hex)
    {
        if (!ColorUtility.TryParseHtmlString(hex, out Color colour))
            Debug.LogError($"[Characters] Bad hex {hex}");
        return colour;
    }

    // Rewrites in place so every prefab already pointing at the asset keeps pointing at it.
    private static Mesh WriteMesh(Mesh mesh, string path)
    {
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        existing.Clear();
        existing.vertices = mesh.vertices;
        existing.normals = mesh.normals;
        existing.uv = mesh.uv;

        // Bind poses before weights, and both before the submeshes are laid back in: a weight
        // naming a bone the mesh has no bind pose for is dropped silently and the vertex collapses
        // to the origin.
        existing.bindposes = mesh.bindposes;
        existing.boneWeights = mesh.boneWeights;

        existing.subMeshCount = mesh.subMeshCount;
        for (int i = 0; i < mesh.subMeshCount; i++)
            existing.SetTriangles(mesh.GetTriangles(i), i);
        existing.RecalculateBounds();
        EditorUtility.SetDirty(existing);
        return existing;
    }

    private static int CountTriangles(Mesh mesh)
    {
        int total = 0;
        for (int i = 0; i < mesh.subMeshCount; i++)
            total += mesh.GetTriangles(i).Length / 3;
        return total;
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

    // Shading is decided only by vertex sharing: faces accumulate area-weighted normals onto their vertices, so
    // stitched rings come out smooth and fresh-vertex quads flat. Winding comes from an outward hint.
    private class MeshBuilder
    {
        private const int CapRings = 3;

        private readonly List<Vector3> vertices = new();
        private readonly List<Vector3> normals = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<int> bones = new();
        private readonly Dictionary<int, List<int>> paints = new();
        private readonly List<int> order = new();

        public int Paint { get; set; }

        // Every vertex emitted from here on is weighted one to this bone.
        public int Bone { get; set; }

        // Parallel to the mesh's vertex list.
        public IReadOnlyList<int> VertexBones => bones;

        // In the order their submeshes are written.
        public IReadOnlyList<int> SubmeshPaints => order;

        private List<int> Triangles
        {
            get
            {
                if (paints.TryGetValue(Paint, out List<int> existing))
                    return existing;

                List<int> created = new();
                paints[Paint] = created;
                order.Add(Paint);
                return created;
            }
        }

        private int Vertex(Vector3 position)
        {
            vertices.Add(position);
            normals.Add(Vector3.zero);
            uvs.Add(Vector2.zero);
            bones.Add(Bone);
            return vertices.Count - 1;
        }

        private void Tri(int a, int b, int c, Vector3 outward)
        {
            if (a == b || b == c || c == a)
                return;

            Vector3 n = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            if (n.sqrMagnitude < 1e-16f)
                return;

            if (Vector3.Dot(n, outward) < 0f)
            {
                (b, c) = (c, b);
                n = -n;
            }

            normals[a] += n;
            normals[b] += n;
            normals[c] += n;

            List<int> triangles = Triangles;
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        private void Patch(int a, int b, int c, int d, Vector3 outward)
        {
            Tri(a, b, c, outward);
            Tri(a, c, d, outward);
        }

        public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 outward) =>
            Tri(Vertex(a), Vertex(b), Vertex(c), outward);

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            int i = Vertex(a);
            int j = Vertex(b);
            int k = Vertex(c);
            int l = Vertex(d);
            Tri(i, j, k, outward);
            Tri(i, k, l, outward);
        }

        private int[] Ring(Vector3 centre, Vector3 u, Vector3 v, float radius, Vector3 squash, int segments)
        {
            int[] ring = new int[segments];
            for (int i = 0; i < segments; i++)
            {
                float around = i / (float)segments * Mathf.PI * 2f;
                Vector3 offset = u * (Mathf.Cos(around) * radius) + v * (Mathf.Sin(around) * radius);
                ring[i] = Vertex(centre + Vector3.Scale(offset, squash));
            }
            return ring;
        }

        // Each ring comes with the point its surface bulges away from, which decides winding.
        private void Stitch(IReadOnlyList<int[]> rings, IReadOnlyList<Vector3> origins)
        {
            for (int i = 0; i < rings.Count - 1; i++)
            {
                int[] lo = rings[i];
                int[] hi = rings[i + 1];
                Vector3 origin = (origins[i] + origins[i + 1]) * 0.5f;

                for (int j = 0; j < lo.Length; j++)
                {
                    int k = (j + 1) % lo.Length;
                    Vector3 mid = (vertices[lo[j]] + vertices[lo[k]] + vertices[hi[j]] + vertices[hi[k]]) * 0.25f;
                    Patch(lo[j], lo[k], hi[k], hi[j], mid - origin);
                }
            }
        }

        // Sections are framed by parallel transport. squash scales each section about its centre, and normals are
        // accumulated from the squashed triangles.
        public void AddTube(
            IReadOnlyList<Vector3> points,
            IReadOnlyList<float> radii,
            bool roundStart = true,
            bool roundEnd = true,
            int segments = 12,
            Vector3 squash = default
        )
        {
            if (points.Count < 2)
                return;
            if (squash == default)
                squash = Vector3.one;

            int count = points.Count;
            Vector3[] tangents = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 into = i > 0 ? points[i] - points[i - 1] : points[1] - points[0];
                Vector3 outOf = i < count - 1 ? points[i + 1] - points[i] : points[count - 1] - points[count - 2];
                Vector3 tangent = into.normalized + outOf.normalized;
                tangents[i] = (tangent.sqrMagnitude < 1e-10f ? outOf : tangent).normalized;
            }

            Vector3[] u = new Vector3[count];
            Vector3[] v = new Vector3[count];
            Vector3 seed = Vector3.ProjectOnPlane(Vector3.forward, tangents[0]);
            if (seed.sqrMagnitude < 1e-8f)
                seed = Vector3.ProjectOnPlane(Vector3.right, tangents[0]);
            u[0] = seed.normalized;
            v[0] = Vector3.Cross(tangents[0], u[0]).normalized;
            for (int i = 1; i < count; i++)
            {
                u[i] = (Quaternion.FromToRotation(tangents[i - 1], tangents[i]) * u[i - 1]).normalized;
                v[i] = Vector3.Cross(tangents[i], u[i]).normalized;
            }

            List<int[]> rings = new();
            List<Vector3> origins = new();

            if (roundStart)
                Cap(rings, origins, points[0], -tangents[0], u[0], v[0], radii[0], squash, segments, toward: true);

            for (int i = 0; i < count; i++)
            {
                rings.Add(Ring(points[i], u[i], v[i], radii[i], squash, segments));
                origins.Add(points[i]);
            }

            if (roundEnd)
            {
                Cap(
                    rings,
                    origins,
                    points[count - 1],
                    tangents[count - 1],
                    u[count - 1],
                    v[count - 1],
                    radii[count - 1],
                    squash,
                    segments,
                    toward: false
                );
            }

            Stitch(rings, origins);

            if (!roundStart)
                FlatCap(points[0], -tangents[0], u[0], v[0], radii[0], squash, segments);
            if (!roundEnd)
                FlatCap(points[count - 1], tangents[count - 1], u[count - 1], v[count - 1], radii[count - 1], squash, segments);
        }

        private void Cap(
            List<int[]> rings,
            List<Vector3> origins,
            Vector3 centre,
            Vector3 outward,
            Vector3 u,
            Vector3 v,
            float radius,
            Vector3 squash,
            int segments,
            bool toward
        )
        {
            List<int[]> made = new(CapRings);
            for (int i = 0; i < CapRings; i++)
            {
                float up = (CapRings - i) / (float)CapRings * (Mathf.PI * 0.5f);
                Vector3 ringCentre = centre + Vector3.Scale(outward * (radius * Mathf.Sin(up)), squash);

                if (i == 0)
                {
                    int pole = Vertex(ringCentre);
                    int[] tip = new int[segments];
                    for (int s = 0; s < segments; s++)
                        tip[s] = pole;
                    made.Add(tip);
                    continue;
                }

                made.Add(Ring(ringCentre, u, v, radius * Mathf.Cos(up), squash, segments));
            }

            if (!toward)
                made.Reverse();

            rings.AddRange(made);
            for (int i = 0; i < CapRings; i++)
                origins.Add(centre);
        }

        // The ring is a second copy of the tube's so the disc keeps its own normal.
        private void FlatCap(Vector3 centre, Vector3 outward, Vector3 u, Vector3 v, float radius, Vector3 squash, int segments)
        {
            int hub = Vertex(centre);
            int[] ring = Ring(centre, u, v, radius, squash, segments);
            for (int i = 0; i < segments; i++)
                Tri(hub, ring[i], ring[(i + 1) % segments], outward);
        }

        public void AddEllipsoid(Vector3 centre, Vector3 radii, Quaternion rotation, int segments = 16, int rings = 10)
        {
            List<int[]> grid = new(rings + 1);
            List<Vector3> origins = new(rings + 1);

            for (int r = 0; r <= rings; r++)
            {
                float down = r / (float)rings * Mathf.PI;
                float height = Mathf.Cos(down);
                float band = Mathf.Sin(down);
                origins.Add(centre);

                if (r == 0 || r == rings)
                {
                    int pole = Vertex(centre + rotation * new Vector3(0f, height * radii.y, 0f));
                    int[] tip = new int[segments];
                    for (int s = 0; s < segments; s++)
                        tip[s] = pole;
                    grid.Add(tip);
                    continue;
                }

                int[] ring = new int[segments];
                for (int s = 0; s < segments; s++)
                {
                    float around = s / (float)segments * Mathf.PI * 2f;
                    Vector3 direction = new(band * Mathf.Sin(around), height, band * Mathf.Cos(around));
                    ring[s] = Vertex(centre + rotation * Vector3.Scale(direction, radii));
                }
                grid.Add(ring);
            }

            Stitch(grid, origins);
        }

        // Ring about the local +Y of rotation.
        public void AddTorus(
            Vector3 centre,
            Quaternion rotation,
            float major,
            float minor,
            int segments = 16,
            int sides = 8
        )
        {
            int[][] rings = new int[segments + 1][];
            Vector3[] hubs = new Vector3[segments + 1];

            for (int s = 0; s < segments; s++)
            {
                float around = s / (float)segments * Mathf.PI * 2f;
                Vector3 direction = new(Mathf.Sin(around), 0f, Mathf.Cos(around));
                hubs[s] = centre + rotation * (direction * major);

                int[] ring = new int[sides];
                for (int t = 0; t < sides; t++)
                {
                    float round = t / (float)sides * Mathf.PI * 2f;
                    Vector3 offset = direction * (Mathf.Cos(round) * minor) + Vector3.up * (Mathf.Sin(round) * minor);
                    ring[t] = Vertex(hubs[s] + rotation * offset);
                }
                rings[s] = ring;
            }

            rings[segments] = rings[0];
            hubs[segments] = hubs[0];
            Stitch(rings, hubs);
        }

        public void AddHelix(Vector3 from, Vector3 to, float coilRadius, float wireRadius, int turns, int stepsPerTurn)
        {
            int steps = Mathf.Max(turns * stepsPerTurn, 3);
            List<Vector3> path = new(steps + 1);
            List<float> radii = new(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                float along = i / (float)steps;
                float angle = along * turns * Mathf.PI * 2f;
                Vector3 centre = Vector3.Lerp(from, to, along);
                path.Add(centre + new Vector3(Mathf.Cos(angle) * coilRadius, 0f, Mathf.Sin(angle) * coilRadius));
                radii.Add(wireRadius);
            }

            AddTube(path, radii, segments: 7);
        }

        // ---------------------------------------------------------- flat-shaded pieces

        // A bevelled rectangle in the local XZ plane of rotation.
        private static Vector3[] Section(Vector3 centre, Quaternion rotation, float halfX, float halfZ, float bevel)
        {
            float bx = Mathf.Clamp(bevel, 0f, halfX * 0.85f);
            float bz = Mathf.Clamp(bevel, 0f, halfZ * 0.85f);
            Vector2[] flat =
            {
                new(halfX, halfZ - bz),
                new(halfX - bx, halfZ),
                new(-halfX + bx, halfZ),
                new(-halfX, halfZ - bz),
                new(-halfX, -halfZ + bz),
                new(-halfX + bx, -halfZ),
                new(halfX - bx, -halfZ),
                new(halfX, -halfZ + bz),
            };

            Vector3[] ring = new Vector3[8];
            for (int i = 0; i < 8; i++)
                ring[i] = centre + rotation * new Vector3(flat[i].x, 0f, flat[i].y);
            return ring;
        }

        private static Vector3 Centroid(Vector3[] ring)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < ring.Length; i++)
                sum += ring[i];
            return sum / ring.Length;
        }

        // spine rows are (height, section half-width, section half-depth, radians either side of centre); thickness
        // is the stand-off from the section; centreTurn is radians from front.
        public void AddPanel(IReadOnlyList<Vector4> spine, float thickness, int segments, float centreTurn = 0f)
        {
            if (spine.Count < 2 || segments < 2)
                return;

            int across = segments + 1;
            int rows = spine.Count;
            int[][] inner = new int[rows][];
            int[][] outer = new int[rows][];
            Vector3[] normalsAcross = new Vector3[across];

            for (int i = 0; i < rows; i++)
            {
                inner[i] = new int[across];
                outer[i] = new int[across];
                for (int s = 0; s < across; s++)
                {
                    float around = Mathf.PI * 0.5f + centreTurn + (s / (float)segments * 2f - 1f) * spine[i].w;
                    float cos = Mathf.Cos(around);
                    float sin = Mathf.Sin(around);
                    Vector3 on = new(cos * spine[i].y, spine[i].x, sin * spine[i].z);
                    Vector3 away = new Vector3(cos * spine[i].z, 0f, sin * spine[i].y).normalized;
                    inner[i][s] = Vertex(on);
                    outer[i][s] = Vertex(on + away * thickness);
                    normalsAcross[s] = away;
                }
            }

            for (int i = 0; i < rows - 1; i++)
            {
                for (int s = 0; s < across - 1; s++)
                {
                    Vector3 face = (normalsAcross[s] + normalsAcross[s + 1]) * 0.5f;
                    Patch(outer[i][s], outer[i][s + 1], outer[i + 1][s + 1], outer[i + 1][s], face);
                    Patch(inner[i][s], inner[i][s + 1], inner[i + 1][s + 1], inner[i + 1][s], -face);
                }

                Vector3 left = Vector3.Cross(Vector3.up, normalsAcross[0]);
                Patch(inner[i][0], outer[i][0], outer[i + 1][0], inner[i + 1][0], left);
                Patch(inner[i][across - 1], outer[i][across - 1], outer[i + 1][across - 1], inner[i + 1][across - 1], -left);
            }

            for (int s = 0; s < across - 1; s++)
            {
                Patch(inner[0][s], outer[0][s], outer[0][s + 1], inner[0][s + 1], Vector3.down);
                Patch(inner[rows - 1][s], outer[rows - 1][s], outer[rows - 1][s + 1], inner[rows - 1][s + 1], Vector3.up);
            }
        }

        // Extruded along the local +Y of rotation.
        public void AddPrism(Vector3 centre, Quaternion rotation, Vector3 halfExtents, float bevel) =>
            AddTaperedPrism(
                centre,
                rotation,
                new Vector2(halfExtents.x, halfExtents.z),
                new Vector2(halfExtents.x, halfExtents.z),
                halfExtents.y,
                bevel
            );

        public void AddTaperedPrism(
            Vector3 centre,
            Quaternion rotation,
            Vector2 lowerHalf,
            Vector2 upperHalf,
            float halfHeight,
            float bevel
        )
        {
            Vector3 up = rotation * Vector3.up;
            Vector3[] lower = Section(centre - up * halfHeight, rotation, lowerHalf.x, lowerHalf.y, bevel);
            Vector3[] upper = Section(centre + up * halfHeight, rotation, upperHalf.x, upperHalf.y, bevel);

            Vector3 axis = Centroid(upper) - Centroid(lower);
            for (int i = 0; i < 8; i++)
            {
                int j = (i + 1) % 8;
                Vector3 mid = (lower[i] + lower[j] + upper[j] + upper[i]) * 0.25f;
                Vector3 outward = Vector3.ProjectOnPlane(mid - (Centroid(lower) + Centroid(upper)) * 0.5f, axis.normalized);
                if (outward.sqrMagnitude < 1e-12f)
                    outward = mid - Centroid(lower);
                AddQuad(lower[i], lower[j], upper[j], upper[i], outward);
            }

            Face(lower, -axis);
            Face(upper, axis);
        }

        private void Face(Vector3[] ring, Vector3 outward)
        {
            Vector3 centre = Centroid(ring);
            for (int i = 0; i < ring.Length; i++)
                AddTriangle(centre, ring[i], ring[(i + 1) % ring.Length], outward);
        }

        // Profile pairs are (distance along axis, radius), revolved around origin.
        public void AddLathe(
            IReadOnlyList<Vector2> profile,
            Vector3 axis,
            Vector3 u,
            Vector3 v,
            Vector3 origin,
            int segments,
            bool capStart = false,
            bool capEnd = false
        )
        {
            if (profile.Count < 2 || segments < 3)
                return;

            int[][] rings = new int[profile.Count][];
            Vector3[] hubs = new Vector3[profile.Count];
            for (int i = 0; i < profile.Count; i++)
            {
                hubs[i] = origin + axis * profile[i].x;
                int[] ring = new int[segments];
                for (int s = 0; s < segments; s++)
                {
                    float around = s / (float)segments * Mathf.PI * 2f;
                    ring[s] = Vertex(hubs[i] + (u * Mathf.Cos(around) + v * Mathf.Sin(around)) * profile[i].y);
                }
                rings[i] = ring;
            }

            Stitch(rings, hubs);

            if (capStart && profile[0].y > 1e-6f)
                LatheCap(0, -axis);
            if (capEnd && profile[profile.Count - 1].y > 1e-6f)
                LatheCap(profile.Count - 1, axis);

            void LatheCap(int at, Vector3 outward)
            {
                int hub = Vertex(hubs[at]);
                for (int s = 0; s < segments; s++)
                {
                    float around = s / (float)segments * Mathf.PI * 2f;
                    float next = (s + 1) % segments / (float)segments * Mathf.PI * 2f;
                    Vector3 a = hubs[at] + (u * Mathf.Cos(around) + v * Mathf.Sin(around)) * profile[at].y;
                    Vector3 b = hubs[at] + (u * Mathf.Cos(next) + v * Mathf.Sin(next)) * profile[at].y;
                    Tri(hub, Vertex(a), Vertex(b), outward);
                }
            }
        }

        public Mesh Build(string name)
        {
            for (int i = 0; i < normals.Count; i++)
            {
                normals[i] = normals[i].sqrMagnitude > 1e-16f ? normals[i].normalized : Vector3.up;
            }

            Mesh mesh = new() { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = order.Count;
            for (int i = 0; i < order.Count; i++)
                mesh.SetTriangles(paints[order[i]], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
