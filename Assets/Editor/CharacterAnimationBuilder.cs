using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Contracts: state names must match AnimationHandler; curves bind to CharacterSkeleton.Path; never key bone scale or the model root (HitBody and Helper.heightOffset own those).
public static class CharacterAnimationBuilder
{
    private const string ClipFolder = "Assets/Animation/Characters/";

    private const string Idle = "Idle";

    private const string Moving = "Moving";
    private const string Aiming = "Aiming";
    private const string Shoot = "Shoot";
    private const string Dodge = "Dodge";
    private const string DiveRecovery = "DiveRecovery";

    public static string ControllerPath(string unit) => ClipFolder + unit + ".controller";

    private static string ClipPath(string unit, string state) => $"{ClipFolder}{unit}_{state}.anim";

    private readonly struct Tuning
    {
        public readonly string Unit;
        public readonly float Tempo;
        public readonly float Swing;
        public readonly float Bounce;
        public readonly bool TwoHanded;
        public readonly string Ability;

        public readonly float Recoil;

        public readonly float Spin;

        public readonly bool LeftHanded;

        public bool HasRotor => Spin > 0f;

        public CharacterBone WeaponHand => LeftHanded ? CharacterBone.HandL : CharacterBone.HandR;

        public Tuning(
            string unit,
            float tempo,
            float swing,
            float bounce,
            bool twoHanded,
            string ability = null,
            float recoil = 1f,
            float spin = 0f,
            bool leftHanded = false
        )
        {
            Unit = unit;
            Tempo = tempo;
            Swing = swing;
            Bounce = bounce;
            TwoHanded = twoHanded;
            Ability = ability;
            Recoil = recoil;
            Spin = spin;
            LeftHanded = leftHanded;
        }
    }

    private static readonly Tuning[] Roster =
    {
        new("Blitz", 1.32f, 1.18f, 1.24f, true, "ShatterLeap", recoil: 1.15f),

        new("Breach", 0.84f, 0.82f, 0.78f, true, "BunkerBuster", recoil: 1.35f),
        new("Farsight", 1.12f, 1.06f, 1.02f, true, "TripleVolley", recoil: 0.55f, leftHanded: true),
        new("Outrider", 1.22f, 1.12f, 1.14f, true),
        new("President", 0.92f, 0.76f, 0.70f, false, "PresidentialRecall"),

        new("Salvo", 0.88f, 0.88f, 0.84f, true, "SuppressingFire", recoil: 0.16f, spin: 5.2f),
        new("Sentinel", 0.80f, 0.74f, 0.72f, false, "ShieldStance"),
        new("Voltaic", 1.06f, 1.00f, 0.96f, false, "ArcSurge", recoil: 0.7f),
    };

    [MenuItem("Battle Plan/Art/Build Character Animations", false, 16)]
    public static void BuildAnimations() => BuildAndLog(Roster);

    [MenuItem("Battle Plan/Art/Build Selected Character Animations", true, 17)]
    private static bool ValidateBuildSelected() => Find(Selection.activeObject?.name).Unit != null;

    [MenuItem("Battle Plan/Art/Build Selected Character Animations", false, 17)]
    private static void BuildSelected() => BuildForUnit(Selection.activeObject.name);

    public static bool BuildForUnit(string name)
    {
        Tuning tuning = Find(name);
        if (tuning.Unit == null)
        {
            Debug.LogError($"[Characters] No generated character called {name}.");
            return false;
        }

        return BuildAndLog(new[] { tuning }) == 1;
    }

    private static Tuning Find(string name) =>
        string.IsNullOrEmpty(name) ? default : Roster.FirstOrDefault(tuning => tuning.Unit == name);

    private static int BuildAndLog(IReadOnlyList<Tuning> roster)
    {
        EnsureFolder(ClipFolder);

        int clips = 0;
        foreach (Tuning tuning in roster)
            clips += Build(tuning);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(
            roster.Count == 1
                ? $"[Characters] Animated {roster[0].Unit}, {clips} clips."
                : $"[Characters] Animated {roster.Count} units, {clips} clips total."
        );
        return roster.Count;
    }

    private static int Build(Tuning t)
    {
        Dictionary<CharacterBone, Vector3> rest = RestPose(t.Unit);
        if (rest == null)
            return 0;

        Stance stance = Aim(t);
        Sighted sighted = Sight(t, stance);

        List<(string State, AnimationClip Clip)> states = new()
        {
            (Idle, Write(t, Idle, BuildIdle(t), loop: true, rest)),
            (Moving, Write(t, Moving, BuildMoving(t), loop: true, rest)),
            (Aiming, Write(t, Aiming, BuildAiming(t, stance, sighted), loop: true, rest)),
            (Shoot, Write(t, Shoot, BuildShoot(t, stance, sighted), loop: false, rest)),
            (Dodge, Write(t, Dodge, BuildDodge(t), loop: true, rest)),
            (DiveRecovery, Write(t, DiveRecovery, BuildDiveRecovery(t), loop: false, rest)),
        };

        if (t.Ability != null)
        {
            bool held = t.Ability == "ShieldStance";
            states.Add((t.Ability, Write(t, t.Ability, BuildAbility(t), held, rest)));
        }

        AnimatorController controller = WriteController(t.Unit, states);
        Assign(t.Unit, controller);
        return states.Count;
    }

    // ================================================================= aiming

    // Shared by the firing clips and Sight's solver; both must solve against the same stance.
    private readonly struct Stance
    {
        public readonly float TorsoPitch;
        public readonly float ShoulderPitch;
        public readonly float ForearmPitch;
        public readonly float HeadPitch;

        public readonly float ShoulderDrop;

        public Stance(float torsoPitch, float shoulderPitch, float forearmPitch, float headPitch, float shoulderDrop)
        {
            TorsoPitch = torsoPitch;
            ShoulderPitch = shoulderPitch;
            ForearmPitch = forearmPitch;
            HeadPitch = headPitch;
            ShoulderDrop = shoulderDrop;
        }
    }

    private static Stance Aim(Tuning t) =>
        new(
            torsoPitch: -2.4f * t.Swing,
            shoulderPitch: -11.0f * t.Swing,
            forearmPitch: -7.0f * t.Swing,
            headPitch: -4.0f * t.Swing,
            shoulderDrop: 32.0f
        );

    // Solves chest yaw and wrist rotation so the weapon bore lies on Shooting's line of fire (root position, forward axis).
    private readonly struct Sighted
    {
        public readonly float TorsoYaw;
        public readonly Vector3 Hand;

        public Sighted(float torsoYaw, Vector3 hand)
        {
            TorsoYaw = torsoYaw;
            Hand = hand;
        }
    }

    private static Sighted Sight(Tuning t, Stance stance)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Units/{t.Unit}.prefab");
        GameObject rig = (GameObject)PrefabUtility.InstantiatePrefab(prefab);

        try
        {
            Transform body = rig.transform.Find(CharacterSkeleton.ModelRootName);
            Transform torso = body.Find(CharacterSkeleton.Path(CharacterBone.Torso));
            Transform hand = body.Find(CharacterSkeleton.Path(t.WeaponHand));
            Transform weapon = body.Find(CharacterSkeleton.Path(CharacterBone.Weapon));

            // Read off the weapon pivot but parented to the hand the geometry follows; the two differ on Farsight.
            Transform bore = new GameObject("Bore").transform;
            bore.SetParent(hand, false);
            bore.position = weapon.position;
            bore.rotation = Quaternion.LookRotation(weapon.up, Vector3.up);

            Pose(body, CharacterBone.Torso, new Vector3(stance.TorsoPitch, 0f, 0f));
            Pose(body, CharacterBone.Head, new Vector3(stance.HeadPitch, 0f, 0f));
            foreach (bool left in new[] { true, false })
            {
                CharacterBone[] arm = CharacterSkeleton.Arm(left);
                Pose(body, arm[0], new Vector3(stance.ShoulderPitch + Drop(t, left), 0f, 0f));
                Pose(body, arm[1], new Vector3(stance.ForearmPitch, 0f, 0f));
            }

            // Bore offset is monotonic in chest yaw over this range, so it is bisected.
            float Offset(float yaw)
            {
                torso.localRotation = Quaternion.Euler(stance.TorsoPitch, yaw, 0f);
                hand.localRotation = Quaternion.identity;

                // One FromToRotation; solving per axis hits gimbal lock and drives the wrist into its limits.
                Quaternion onto = Quaternion.FromToRotation(
                    body.InverseTransformDirection(bore.forward).normalized,
                    Vector3.forward
                );
                hand.rotation = body.rotation * onto * Quaternion.Inverse(body.rotation) * hand.rotation;
                return body.InverseTransformPoint(bore.position).x;
            }

            float low = -SweepLimit;
            float high = SweepLimit;
            for (int step = 0; step < 60; step++)
            {
                float mid = (low + high) * 0.5f;
                if (Offset(low) * Offset(mid) <= 0f)
                    high = mid;
                else
                    low = mid;
            }

            float solved = (low + high) * 0.5f;
            Offset(solved);
            return new Sighted(solved, hand.localRotation.eulerAngles);
        }
        finally
        {
            Object.DestroyImmediate(rig);
        }
    }

    private const float SweepLimit = 58f;

    private static float Drop(Tuning t, bool left) =>
        t.TwoHanded || left == t.LeftHanded ? Aim(t).ShoulderDrop : 0f;

    private static void Pose(Transform body, CharacterBone bone, Vector3 euler) =>
        body.Find(CharacterSkeleton.Path(bone)).localRotation = Quaternion.Euler(euler);

    // ================================================================= the shared motions

    private static Take BuildIdle(Tuning t)
    {
        Take take = new(3.2f / t.Tempo);

        take.Ride(CharacterBone.Hips, 0.009f * t.Bounce, cycles: 1f);
        take.Cycle(CharacterBone.Torso, Axis.X, -1.4f * t.Swing, phase: 0.18f);
        take.Cycle(CharacterBone.Head, Axis.Y, 3.2f * t.Swing, phase: 0.42f);
        take.Cycle(CharacterBone.Head, Axis.X, -1.1f * t.Swing, phase: 0.10f);

        float arms = (t.TwoHanded ? 1.1f : 2.4f) * t.Swing;
        take.Cycle(CharacterBone.ShoulderL, Axis.X, -arms, phase: 0.26f);
        take.Cycle(CharacterBone.ShoulderR, Axis.X, -arms, phase: t.TwoHanded ? 0.26f : 0.34f);

        return take;
    }

    private static Take BuildMoving(Tuning t)
    {
        Take take = new(0.92f / t.Tempo);

        foreach (bool left in new[] { true, false })
        {
            float phase = left ? 0f : 0.5f;
            CharacterBone[] leg = CharacterSkeleton.Leg(left);

            take.Cycle(leg[0], Axis.X, -24f * t.Swing, phase);
            take.Cycle(leg[1], Axis.X, 13f * t.Swing, phase + 0.22f);
        }

        take.Ride(CharacterBone.Hips, 0.016f * t.Bounce, cycles: 2f, phase: 0.25f);
        take.Sway(CharacterBone.Hips, Axis.X, 0.010f * t.Swing, cycles: 1f);

        take.Lean(CharacterBone.Torso, Axis.X, -6.5f * t.Swing);
        take.Cycle(CharacterBone.Torso, Axis.Y, 4.0f * t.Swing, phase: 0.5f);
        take.Cycle(CharacterBone.Head, Axis.Y, -2.6f * t.Swing, phase: 0.5f);

        if (t.TwoHanded)
        {
            take.Lean(CharacterBone.ShoulderL, Axis.X, -9f * t.Swing);
            take.Lean(CharacterBone.ShoulderR, Axis.X, -9f * t.Swing);
            take.Cycle(CharacterBone.ShoulderL, Axis.X, 4.5f * t.Swing, phase: 0.5f);
            take.Cycle(CharacterBone.ShoulderR, Axis.X, 4.5f * t.Swing, phase: 0.5f);
        }
        else
        {
            take.Cycle(CharacterBone.ShoulderL, Axis.X, 26f * t.Swing, phase: 0.5f);
            take.Cycle(CharacterBone.ShoulderR, Axis.X, 26f * t.Swing, phase: 0f);
            take.Cycle(CharacterBone.ForearmL, Axis.X, -9f * t.Swing, phase: 0.62f);
            take.Cycle(CharacterBone.ForearmR, Axis.X, -9f * t.Swing, phase: 0.12f);
        }

        return take;
    }

    private static Take BuildAiming(Tuning t, Stance stance, Sighted sighted)
    {
        Take take = new(2.6f / t.Tempo);

        Present(take, t, stance, sighted);

        // Sway stays off the chest and wrist, which the aim owns.
        take.Ride(CharacterBone.Hips, 0.004f * t.Bounce, cycles: 1f);
        take.Cycle(CharacterBone.Head, Axis.Y, 1.2f * t.Swing, phase: 0.55f);

        return take;
    }

    private static void Present(Take take, Tuning t, Stance stance, Sighted sighted)
    {
        take.Lean(CharacterBone.Torso, Axis.X, stance.TorsoPitch);
        take.Lean(CharacterBone.Head, Axis.X, stance.HeadPitch);

        foreach (bool left in new[] { true, false })
        {
            CharacterBone[] arm = CharacterSkeleton.Arm(left);
            take.Lean(arm[0], Axis.X, stance.ShoulderPitch + Drop(t, left));
            take.Lean(arm[1], Axis.X, stance.ForearmPitch);
        }

        take.Lean(CharacterBone.Torso, Axis.Y, sighted.TorsoYaw);

        take.Lean(CharacterBone.Head, Axis.Y, -sighted.TorsoYaw * 0.85f);

        take.Lean(t.WeaponHand, Axis.X, sighted.Hand.x);
        take.Lean(t.WeaponHand, Axis.Y, sighted.Hand.y);
        take.Lean(t.WeaponHand, Axis.Z, sighted.Hand.z);
    }

    // Whole turns so the next clip does not counter-spin the rotor back to square.
    private static float Turns(float perSecond, float seconds) => Mathf.Max(1f, Mathf.Round(perSecond * seconds)) * 360f;

    private static Take BuildShoot(Tuning t, Stance stance, Sighted sighted)
    {
        Take take = new(0.46f);
        float kick = Mathf.Lerp(1.15f, 0.80f, Mathf.InverseLerp(0.74f, 1.24f, t.Bounce)) * t.Recoil;

        // Layered on the aiming pose so the first frame does not snap the gun off its line.
        Present(take, t, stance, sighted);

        take.Punch(CharacterBone.ShoulderR, Axis.X, 17f * kick, hit: 0.05f, over: -4f * t.Recoil, settle: 0.34f);
        take.Punch(CharacterBone.ForearmR, Axis.X, 12f * kick, hit: 0.05f, over: -3f * t.Recoil, settle: 0.30f);
        take.Punch(CharacterBone.Torso, Axis.X, 6.5f * kick, hit: 0.06f, over: -2f * t.Recoil, settle: 0.38f);
        take.Punch(CharacterBone.Head, Axis.X, 4.0f * kick, hit: 0.07f, over: -1.5f * t.Recoil, settle: 0.34f);

        if (t.TwoHanded)
        {
            take.Punch(CharacterBone.ShoulderL, Axis.X, 14f * kick, hit: 0.05f, over: -3f * t.Recoil, settle: 0.34f);
            take.Punch(CharacterBone.ForearmL, Axis.X, 9f * kick, hit: 0.05f, over: -2f * t.Recoil, settle: 0.30f);
        }

        if (!t.HasRotor)
            return take;

        take.Spin(CharacterBone.Rotor, Axis.Y, (0f, 0f), (take.Length, Turns(t.Spin, take.Length)));

        for (int beat = 0; beat <= 12; beat++)
        {
            float at = take.Length * beat / 12f;
            float away = beat % 2 == 0 ? 1.6f : -1.1f;
            take.Key(CharacterBone.ShoulderR, Axis.X, false, (at, away));
            take.Key(CharacterBone.Torso, Axis.X, false, (at, away * 0.45f));
            take.Key(CharacterBone.Head, Axis.X, false, (at, away * 0.3f));
        }

        return take;
    }

    // No crouch: legs have no knee, so lowering the hips would lift the boots off the board.
    private static Take BuildDodge(Tuning t)
    {
        Take take = new(1.15f / t.Tempo);

        take.Sway(CharacterBone.Hips, Axis.X, 0.034f * t.Swing, cycles: 1f);
        take.Lean(CharacterBone.Torso, Axis.X, -11f * t.Swing);
        take.Cycle(CharacterBone.Torso, Axis.Y, -13f * t.Swing, phase: 0.25f);
        take.Cycle(CharacterBone.Torso, Axis.Z, 5f * t.Swing, phase: 0.5f);

        take.Lean(CharacterBone.Head, Axis.X, -6f * t.Swing);
        take.Cycle(CharacterBone.Head, Axis.Y, 9f * t.Swing, phase: 0.35f);

        take.Lean(CharacterBone.ShoulderL, Axis.X, -19f * t.Swing);
        take.Lean(CharacterBone.ShoulderR, Axis.X, -19f * t.Swing);
        take.Cycle(CharacterBone.ShoulderL, Axis.X, -7f * t.Swing, phase: 0.5f);
        take.Cycle(CharacterBone.ShoulderR, Axis.X, -7f * t.Swing, phase: 0f);

        take.Cycle(CharacterBone.ThighL, Axis.X, -8f * t.Swing, phase: 0.5f);
        take.Cycle(CharacterBone.ThighR, Axis.X, -8f * t.Swing, phase: 0f);

        return take;
    }

    private static Take BuildDiveRecovery(Tuning t)
    {
        Take take = new(0.78f / Mathf.Lerp(1f, t.Tempo, 0.5f));

        take.Rise(CharacterBone.Torso, Axis.X, -52f, over: 7f);
        take.Rise(CharacterBone.Head, Axis.X, 22f, over: -5f);
        take.Rise(CharacterBone.ShoulderL, Axis.X, -46f, over: 6f);
        take.Rise(CharacterBone.ShoulderR, Axis.X, -46f, over: 6f);
        take.Rise(CharacterBone.ForearmL, Axis.X, -20f, over: 4f);
        take.Rise(CharacterBone.ForearmR, Axis.X, -20f, over: 4f);
        take.Rise(CharacterBone.ThighL, Axis.X, 15f, over: -4f);
        take.Rise(CharacterBone.ThighR, Axis.X, 21f, over: -4f);
        take.Rise(CharacterBone.Hips, Axis.Y, -0.07f * t.Bounce, over: 0.012f, position: true);

        return take;
    }

    // ================================================================= the abilities

    private static Take BuildAbility(Tuning t) =>
        t.Ability switch
        {
            "ShatterLeap" => Leap(t),

            "BunkerBuster" => Brace(t),

            "TripleVolley" => Volley(t),

            "PresidentialRecall" => Beckon(t),

            "SuppressingFire" => Rattle(t),

            "ShieldStance" => Plant(t),

            _ => Surge(t),
        };

    private static Take Leap(Tuning t)
    {
        Take take = new(0.92f);

        take.Key(CharacterBone.Hips, Axis.Y, position: true, (0f, 0f), (0.30f, -0.030f * t.Bounce), (0.44f, 0.115f * t.Bounce), (0.66f, 0.020f), (0.92f, 0f));
        take.Key(CharacterBone.Torso, Axis.X, position: false, (0f, 0f), (0.30f, 16f), (0.44f, -20f), (0.62f, 5f), (0.92f, 0f));
        take.Key(CharacterBone.ThighL, Axis.X, position: false, (0f, 0f), (0.30f, -18f), (0.46f, 30f), (0.70f, -6f), (0.92f, 0f));
        take.Key(CharacterBone.ThighR, Axis.X, position: false, (0f, 0f), (0.30f, -18f), (0.46f, 26f), (0.70f, -6f), (0.92f, 0f));
        take.Key(CharacterBone.ShoulderL, Axis.X, position: false, (0f, 0f), (0.30f, 20f), (0.46f, -44f), (0.70f, 8f), (0.92f, 0f));
        take.Key(CharacterBone.ShoulderR, Axis.X, position: false, (0f, 0f), (0.30f, 20f), (0.46f, -40f), (0.70f, 8f), (0.92f, 0f));
        take.Key(CharacterBone.Head, Axis.X, position: false, (0f, 0f), (0.30f, 10f), (0.46f, -14f), (0.92f, 0f));

        return take;
    }

    private static Take Brace(Tuning t)
    {
        Take take = new(1.10f);

        take.Key(CharacterBone.Torso, Axis.X, position: false, (0f, 0f), (0.26f, -9f), (0.36f, 19f), (0.58f, -4f), (1.10f, 0f));
        take.Key(CharacterBone.ShoulderR, Axis.X, position: false, (0f, 0f), (0.26f, -14f), (0.36f, 26f), (0.60f, -5f), (1.10f, 0f));
        take.Key(CharacterBone.ShoulderL, Axis.X, position: false, (0f, 0f), (0.26f, -14f), (0.36f, 22f), (0.60f, -4f), (1.10f, 0f));
        take.Key(CharacterBone.ForearmR, Axis.X, position: false, (0f, 0f), (0.36f, 17f), (0.62f, -4f), (1.10f, 0f));
        take.Key(CharacterBone.Head, Axis.X, position: false, (0f, 0f), (0.26f, -5f), (0.36f, 12f), (1.10f, 0f));
        take.Key(CharacterBone.Hips, Axis.Y, position: true, (0f, 0f), (0.26f, -0.014f), (0.40f, 0.008f), (1.10f, 0f));
        take.Key(CharacterBone.ThighR, Axis.X, position: false, (0f, 0f), (0.26f, 12f), (1.10f, 0f));

        return take;
    }

    private static Take Volley(Tuning t)
    {
        Take take = new(1.05f);

        List<(float, float)> chest = new() { (0f, 0f) };
        List<(float, float)> shoulder = new() { (0f, 0f) };
        List<(float, float)> head = new() { (0f, 0f) };

        for (int shot = 0; shot < 3; shot++)
        {
            float at = 0.18f + shot * 0.28f;
            chest.Add((at, 8f));
            chest.Add((at + 0.14f, -1.5f));
            shoulder.Add((at, 12f));
            shoulder.Add((at + 0.14f, -2f));
            head.Add((at, 4f));
            head.Add((at + 0.14f, -1f));
        }

        chest.Add((1.05f, 0f));
        shoulder.Add((1.05f, 0f));
        head.Add((1.05f, 0f));

        take.Key(CharacterBone.Torso, Axis.Y, position: false, chest.ToArray());
        take.Key(CharacterBone.ShoulderR, Axis.X, position: false, shoulder.ToArray());
        take.Key(CharacterBone.Head, Axis.X, position: false, head.ToArray());

        return take;
    }

    private static Take Beckon(Tuning t)
    {
        Take take = new(1.00f);

        take.Key(CharacterBone.ShoulderL, Axis.X, position: false, (0f, 0f), (0.24f, -18f), (0.48f, -62f), (0.76f, -30f), (1.00f, 0f));
        take.Key(CharacterBone.ShoulderL, Axis.Y, position: false, (0f, 0f), (0.48f, -26f), (0.76f, 14f), (1.00f, 0f));
        take.Key(CharacterBone.ForearmL, Axis.X, position: false, (0f, 0f), (0.48f, -34f), (0.76f, -12f), (1.00f, 0f));
        take.Key(CharacterBone.Torso, Axis.Y, position: false, (0f, 0f), (0.48f, -12f), (0.80f, 4f), (1.00f, 0f));
        take.Key(CharacterBone.Head, Axis.Y, position: false, (0f, 0f), (0.44f, -16f), (0.84f, 3f), (1.00f, 0f));
        take.Key(CharacterBone.Torso, Axis.X, position: false, (0f, 0f), (0.48f, -5f), (1.00f, 0f));

        return take;
    }

    private static Take Rattle(Tuning t)
    {
        Take take = new(1.20f);

        take.Key(CharacterBone.Torso, Axis.X, position: false, (0f, 0f), (0.18f, -12f), (1.00f, -10f), (1.20f, 0f));
        take.Key(CharacterBone.ThighL, Axis.X, position: false, (0f, 0f), (0.18f, 9f), (1.00f, 9f), (1.20f, 0f));
        take.Key(CharacterBone.ThighR, Axis.X, position: false, (0f, 0f), (0.18f, -11f), (1.00f, -11f), (1.20f, 0f));

        List<(float, float)> shoulder = new() { (0f, 0f), (0.18f, -8f) };
        List<(float, float)> hips = new() { (0f, 0f), (0.18f, 0f) };
        for (int beat = 0; beat < 8; beat++)
        {
            float at = 0.22f + beat * 0.095f;
            shoulder.Add((at, -8f + (beat % 2 == 0 ? 7f : 0f)));
            hips.Add((at, beat % 2 == 0 ? -0.006f : 0.002f));
        }

        shoulder.Add((1.20f, 0f));
        hips.Add((1.20f, 0f));
        take.Key(CharacterBone.ShoulderR, Axis.X, position: false, shoulder.ToArray());
        take.Key(CharacterBone.Hips, Axis.Y, position: true, hips.ToArray());

        // Ramps average half the rate; the total is scaled to whole turns so the rotor finishes square.
        float up = t.Spin * 0.18f * 0.5f * 360f;
        float through = up + t.Spin * (1.00f - 0.18f) * 360f;
        float down = through + t.Spin * (1.20f - 1.00f) * 0.5f * 360f;
        float onto = Turns(down / 360f, 1f) / down;
        take.Spin(CharacterBone.Rotor, Axis.Y, (0f, 0f), (0.18f, up * onto), (1.00f, through * onto), (1.20f, down * onto));

        return take;
    }

    private static Take Plant(Tuning t)
    {
        Take take = new(2.00f);

        take.Key(CharacterBone.Torso, Axis.Y, position: false, (0f, 0f), (0.34f, -22f), (2.00f, -22f));
        take.Key(CharacterBone.Torso, Axis.X, position: false, (0f, 0f), (0.34f, -7f), (1.10f, -5.5f), (2.00f, -7f));
        take.Key(CharacterBone.ShoulderL, Axis.X, position: false, (0f, 0f), (0.34f, -26f), (2.00f, -26f));
        take.Key(CharacterBone.ShoulderL, Axis.Y, position: false, (0f, 0f), (0.34f, 20f), (2.00f, 20f));
        take.Key(CharacterBone.ForearmL, Axis.X, position: false, (0f, 0f), (0.34f, -18f), (2.00f, -18f));
        take.Key(CharacterBone.Head, Axis.Y, position: false, (0f, 0f), (0.34f, 14f), (1.10f, 11f), (2.00f, 14f));
        take.Key(CharacterBone.ThighL, Axis.X, position: false, (0f, 0f), (0.34f, -13f), (2.00f, -13f));
        take.Key(CharacterBone.ThighR, Axis.X, position: false, (0f, 0f), (0.34f, 11f), (2.00f, 11f));
        take.Key(CharacterBone.Hips, Axis.Y, position: true, (0f, 0f), (0.34f, -0.016f), (1.10f, -0.013f), (2.00f, -0.016f));

        return take;
    }

    private static Take Surge(Tuning t)
    {
        Take take = new(0.96f);

        take.Key(CharacterBone.Torso, Axis.X, position: false, (0f, 0f), (0.22f, 12f), (0.40f, -17f), (0.70f, 4f), (0.96f, 0f));
        take.Key(CharacterBone.ShoulderL, Axis.X, position: false, (0f, 0f), (0.22f, 14f), (0.40f, -54f), (0.72f, -20f), (0.96f, 0f));
        take.Key(CharacterBone.ShoulderR, Axis.X, position: false, (0f, 0f), (0.22f, 14f), (0.40f, -50f), (0.72f, -18f), (0.96f, 0f));
        take.Key(CharacterBone.ForearmL, Axis.X, position: false, (0f, 0f), (0.40f, -24f), (0.72f, -8f), (0.96f, 0f));
        take.Key(CharacterBone.ForearmR, Axis.X, position: false, (0f, 0f), (0.40f, -22f), (0.72f, -8f), (0.96f, 0f));
        take.Key(CharacterBone.Head, Axis.X, position: false, (0f, 0f), (0.22f, 8f), (0.40f, -13f), (0.96f, 0f));
        take.Key(CharacterBone.Hips, Axis.Y, position: true, (0f, 0f), (0.22f, -0.018f), (0.42f, 0.016f), (0.96f, 0f));

        return take;
    }

    // ================================================================= authoring

    private enum Axis
    {
        X,
        Y,
        Z,
    }

    // Degrees and model units on a body authored one unit tall; the model root carries real height as scale.
    private sealed class Take
    {
        private readonly Dictionary<(CharacterBone Bone, Axis Axis, bool Position), AnimationCurve> curves = new();
        private readonly float length;

        public Take(float length) => this.length = length;

        public float Length => length;

        private static string Property(Axis axis, bool position) =>
            (position ? "m_LocalPosition." : "localEulerAnglesRaw.") + char.ToLowerInvariant(axis.ToString()[0]);

        private AnimationCurve Curve(CharacterBone bone, Axis axis, bool position)
        {
            (CharacterBone, Axis, bool) key = (bone, axis, position);
            if (!curves.TryGetValue(key, out AnimationCurve curve))
            {
                curve = new AnimationCurve();
                curves[key] = curve;
            }
            return curve;
        }

        // Baselines for every key are sampled before any are written; sampling per key would compound a motion onto itself.
        private void Layer(CharacterBone bone, Axis axis, bool position, IReadOnlyList<(float Time, float Value)> motion)
        {
            AnimationCurve curve = Curve(bone, axis, position);

            float[] under = new float[motion.Count];
            for (int i = 0; i < motion.Count; i++)
                under[i] = curve.length > 0 ? curve.Evaluate(motion[i].Time) : 0f;

            for (int i = 0; i < motion.Count; i++)
            {
                (float time, float value) = motion[i];

                int at = -1;
                for (int k = 0; k < curve.length; k++)
                {
                    if (Mathf.Approximately(curve[k].time, time))
                    {
                        at = k;
                        break;
                    }
                }

                if (at >= 0)
                {
                    Keyframe existing = curve[at];
                    existing.value += value;
                    curve.MoveKey(at, existing);
                }
                else
                {
                    curve.AddKey(new Keyframe(time, under[i] + value));
                }
            }
        }

        public void Key(CharacterBone bone, Axis axis, bool position, params (float Time, float Value)[] keys) =>
            Layer(bone, axis, position, keys);

        public void Lean(CharacterBone bone, Axis axis, float degrees) =>
            Layer(bone, axis, false, new[] { (0f, degrees), (length * 0.5f, degrees), (length, degrees) });

        // Quarter-phase keys so value and slope match at the loop point.
        public void Cycle(CharacterBone bone, Axis axis, float degrees, float phase = 0f, float cycles = 1f) =>
            Wave(bone, axis, false, degrees, phase, cycles);

        public void Sway(CharacterBone bone, Axis axis, float distance, float cycles = 1f, float phase = 0f) =>
            Wave(bone, axis, true, distance, phase, cycles);

        // Offset so the wave sits wholly above zero.
        public void Ride(CharacterBone bone, float distance, float cycles, float phase = 0f) =>
            Wave(bone, Axis.Y, true, distance * 0.5f, phase, cycles, lift: distance * 0.5f);

        // lift is folded into the wave so it reaches every key, not only the shared ones.
        private void Wave(
            CharacterBone bone,
            Axis axis,
            bool position,
            float amplitude,
            float phase,
            float cycles,
            float lift = 0f
        )
        {
            int steps = Mathf.Max(4, Mathf.RoundToInt(cycles * 4f));
            List<(float, float)> motion = new(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                float at = i / (float)steps;
                motion.Add((at * length, Mathf.Sin((at * cycles + phase) * Mathf.PI * 2f) * amplitude + lift));
            }
            Layer(bone, axis, position, motion);
        }

        // Subdivided so no segment spans more than half a turn, or the curve may take the short way round.
        public void Spin(CharacterBone bone, Axis axis, params (float Time, float Degrees)[] milestones)
        {
            List<(float, float)> motion = new() { (milestones[0].Time, milestones[0].Degrees) };

            for (int i = 1; i < milestones.Length; i++)
            {
                (float wasAt, float was) = milestones[i - 1];
                (float nowAt, float now) = milestones[i];

                int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(now - was) / 180f));
                for (int step = 1; step <= steps; step++)
                {
                    float at = step / (float)steps;
                    motion.Add((Mathf.Lerp(wasAt, nowAt, at), Mathf.Lerp(was, now, at)));
                }
            }

            Layer(bone, axis, false, motion);
        }

        // hit: peak time; over: overshoot past rest; settle: time back at rest.
        public void Punch(CharacterBone bone, Axis axis, float degrees, float hit, float over, float settle) =>
            Layer(bone, axis, false, new[] { (0f, 0f), (hit, degrees), (settle, over), (length, 0f) });

        public void Rise(CharacterBone bone, Axis axis, float from, float over, bool position = false) =>
            Layer(
                bone,
                axis,
                position,
                new[] { (0f, from), (length * 0.34f, from * 0.28f), (length * 0.74f, over), (length, 0f) }
            );

        // Position curves are absolute local positions, so motions are offset by the rig's rest pose.
        public AnimationClip Bake(AnimationClip clip, string name, bool loop, IReadOnlyDictionary<CharacterBone, Vector3> rest)
        {
            clip.name = name;
            clip.ClearCurves();
            clip.frameRate = 30f;

            Complete(rest);

            foreach (KeyValuePair<(CharacterBone Bone, Axis Axis, bool Position), AnimationCurve> track in curves)
            {
                AnimationCurve curve = track.Value;
                if (track.Key.Position)
                    Offset(curve, Rest(rest, track.Key.Bone, track.Key.Axis));

                Smooth(curve);
                clip.SetCurve(
                    CharacterSkeleton.Path(track.Key.Bone),
                    typeof(Transform),
                    Property(track.Key.Axis, track.Key.Position),
                    curve
                );
            }

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            settings.stopTime = length;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            EditorUtility.SetDirty(clip);
            return clip;
        }

        // Unity animates local position as a whole Vector3: keying one axis zeroes the others, so all three are keyed.
        private void Complete(IReadOnlyDictionary<CharacterBone, Vector3> rest)
        {
            List<CharacterBone> moved = new();
            foreach (KeyValuePair<(CharacterBone Bone, Axis Axis, bool Position), AnimationCurve> track in curves)
            {
                if (track.Key.Position && !moved.Contains(track.Key.Bone))
                    moved.Add(track.Key.Bone);
            }

            foreach (CharacterBone bone in moved)
            {
                foreach (Axis axis in new[] { Axis.X, Axis.Y, Axis.Z })
                {
                    if (curves.ContainsKey((bone, axis, true)))
                        continue;

                    Layer(bone, axis, true, new[] { (0f, 0f), (length, 0f) });
                }
            }
        }

        private static float Rest(IReadOnlyDictionary<CharacterBone, Vector3> rest, CharacterBone bone, Axis axis)
        {
            if (!rest.TryGetValue(bone, out Vector3 at))
                return 0f;

            return axis switch
            {
                Axis.X => at.x,
                Axis.Y => at.y,
                _ => at.z,
            };
        }

        private static void Offset(AnimationCurve curve, float by)
        {
            if (Mathf.Approximately(by, 0f))
                return;

            for (int i = 0; i < curve.length; i++)
            {
                Keyframe key = curve[i];
                key.value += by;
                curve.MoveKey(i, key);
            }
        }

        // Keys default to flat tangents, which would stall the curve at every key.
        private static void Smooth(AnimationCurve curve)
        {
            for (int i = 0; i < curve.length; i++)
                curve.SmoothTangents(i, 0f);
        }
    }

    // ================================================================= asset plumbing

    // Rewrites an existing clip in place so references to it survive a rebuild.
    private static AnimationClip Write(
        Tuning t,
        string state,
        Take take,
        bool loop,
        IReadOnlyDictionary<CharacterBone, Vector3> rest
    )
    {
        string path = ClipPath(t.Unit, state);
        AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null)
            return take.Bake(existing, state, loop, rest);

        AnimationClip created = take.Bake(new AnimationClip(), state, loop, rest);
        AssetDatabase.CreateAsset(created, path);
        return created;
    }

    private static Dictionary<CharacterBone, Vector3> RestPose(string unit)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Units/{unit}.prefab");
        Transform model = prefab != null ? prefab.transform.Find(CharacterSkeleton.ModelRootName) : null;
        if (model == null)
        {
            Debug.LogError($"[Characters] {unit} has no {CharacterSkeleton.ModelRootName}; build the character before animating it.");
            return null;
        }

        Dictionary<CharacterBone, Vector3> rest = new();
        foreach (CharacterBone bone in CharacterSkeleton.All)
        {
            Transform joint = model.Find(CharacterSkeleton.Path(bone));
            if (joint == null)
            {
                Debug.LogError($"[Characters] {unit} has no joint at {CharacterSkeleton.Path(bone)}; rebuild the character.");
                return null;
            }
            rest[bone] = joint.localPosition;
        }

        return rest;
    }

    // No transitions: AnimationHandler cross-fades by state name.
    private static AnimatorController WriteController(string unit, IReadOnlyList<(string State, AnimationClip Clip)> states)
    {
        string path = ControllerPath(unit);
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (controller == null)
            controller = AnimatorController.CreateAnimatorControllerAtPath(path);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        foreach (ChildAnimatorState child in machine.states.ToArray())
            machine.RemoveState(child.state);

        for (int i = 0; i < states.Count; i++)
        {
            AnimatorState state = machine.AddState(states[i].State, new Vector3(260f, 60f + i * 70f, 0f));
            state.motion = states[i].Clip;
            state.writeDefaultValues = true;
            if (i == 0)
                machine.defaultState = state;
        }

        EditorUtility.SetDirty(controller);
        return controller;
    }

    // Reuses an existing Animator so this and CharacterBuilder can run in either order.
    private static void Assign(string unit, AnimatorController controller)
    {
        string path = $"Assets/Prefabs/Units/{unit}.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        if (root == null)
        {
            Debug.LogError($"[Characters] Missing {path}.");
            return;
        }

        try
        {
            Transform model = root.transform.Find(CharacterSkeleton.ModelRootName);
            if (model == null)
            {
                Debug.LogError($"[Characters] {unit} has no {CharacterSkeleton.ModelRootName} to animate; build the character first.");
                return;
            }

            Animator animator = model.GetComponent<Animator>();
            if (animator == null)
                animator = model.gameObject.AddComponent<Animator>();

            if (animator.runtimeAnimatorController == controller)
                return;

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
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
}
