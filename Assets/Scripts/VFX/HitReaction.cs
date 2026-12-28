using System.Collections.Generic;
using UnityEngine;

public static class HitReaction
{
    // severity is damage as a fraction of max health (clamped); 1 is a hit that nearly kills.
    public static void Play(GameObject victim, Vector3 sourcePosition, float severity = 0.4f)
    {
        if (victim == null)
            return;

        float force = HitBody.Force(severity);
        HitFlash.FlashDamage(victim, force);

        HitReactionDriver driver = HitBody.DriverFor(victim);
        if (driver != null)
            driver.Strike(sourcePosition, force);
    }

    public static void PlayDeath(GameObject victim, Vector3 sourcePosition, Color teamColor)
    {
        if (victim == null)
            return;

        HitReactionDriver driver = HitBody.DriverFor(victim);
        if (driver != null)
        {
            driver.Fall(sourcePosition, teamColor);
            return;
        }

        // The unit may already be inactive when the death callback runs.
        HitDeathPuppet.SpawnFor(victim.transform, sourcePosition, teamColor);
    }
}

// Only deform model children. The root transform is replicated.
static class HitBody
{
    static readonly string[] NonBodyNames =
    {
        "canvas", "bar", "alert", "vision", "cone", "puck", "overlay", "indicator",
        "laser", "path", "glow", "ring", "shadow", "marker", "range", "fog",
    };

    internal static float Force(float severity) => Mathf.Clamp(severity, 0.05f, 1.15f);

    internal static bool IsBodyPart(Transform child)
    {
        if (child == null)
            return false;
        // Search descendants for UI, but keep models with nested muzzle flashes.
        if (child.GetComponentInChildren<Canvas>(true) != null)
            return false;
        if (child.GetComponent<ParticleSystem>() != null || child.GetComponent<LineRenderer>() != null)
            return false;
        if (child.gameObject.tag == "TeamIndicatorProp" || child.name == ShieldBlockPulse.ShieldChildName)
            return false;

        string childName = child.name.ToLowerInvariant();
        for (int i = 0; i < NonBodyNames.Length; i++)
        {
            if (childName.Contains(NonBodyNames[i]))
                return false;
        }

        return child.GetComponentInChildren<MeshRenderer>(true) != null
            || child.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
    }

    // Effect renderers are left out: they drive their own property blocks on BattlePlan/* shaders and a tint would clobber them.
    internal static void Collect(Transform root, List<Transform> parts, List<Renderer> renderers)
    {
        parts.Clear();
        renderers.Clear();
        if (root == null)
            return;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (!IsBodyPart(child))
                continue;

            parts.Add(child);
            foreach (Renderer candidate in child.GetComponentsInChildren<Renderer>(true))
            {
                if (
                    (candidate is MeshRenderer || candidate is SkinnedMeshRenderer)
                    && DiveRecoveryPulse.IsCharacterRenderer(candidate)
                )
                {
                    renderers.Add(candidate);
                }
            }
        }
    }

    internal static bool TryBounds(IReadOnlyList<Renderer> renderers, out Bounds bounds)
    {
        bounds = default;
        if (renderers == null)
            return false;

        bool any = false;
        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer bodyRenderer = renderers[i];
            if (bodyRenderer == null)
                continue;
            if (any)
            {
                bounds.Encapsulate(bodyRenderer.bounds);
            }
            else
            {
                bounds = bodyRenderer.bounds;
                any = true;
            }
        }

        return any && bounds.extents.sqrMagnitude > 0.0001f;
    }

    // Both heights are offsets from the networked root, which sits mid-capsule, usually above the head; falls back to a typical unit.
    internal static void Measure(
        Transform root,
        IReadOnlyList<Renderer> renderers,
        out float centreHeight,
        out float footHeight
    )
    {
        centreHeight = 0.85f;
        footHeight = -0.2f;
        if (root == null || !TryBounds(renderers, out Bounds bounds))
            return;

        centreHeight = Mathf.Clamp(bounds.center.y - root.position.y, -2f, 3f);
        footHeight = Mathf.Clamp(bounds.min.y - root.position.y, -3f, 2f);
    }

    internal static Vector3 AwayFrom(Transform victim, Vector3 sourcePosition)
    {
        if (victim == null)
            return Vector3.right;

        Vector3 away = victim.position - sourcePosition;
        away.y = 0f;
        if (away.sqrMagnitude > 0.0004f)
            return away.normalized;

        Vector3 behind = -victim.forward;
        behind.y = 0f;
        return behind.sqrMagnitude > 0.0004f ? behind.normalized : Vector3.right;
    }

    internal static HitReactionDriver DriverFor(GameObject victim)
    {
        if (victim == null || !victim.activeInHierarchy)
            return null;
        if (!victim.TryGetComponent(out HitReactionDriver driver))
            driver = victim.AddComponent<HitReactionDriver>();
        return driver;
    }

    internal static Camera BoardCamera()
    {
        Camera board = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        return board != null ? board : Camera.main;
    }
}

[DisallowMultipleComponent]
class HitReactionDriver : MonoBehaviour
{
    const float ShoveSnap = 0.04f;
    const float ShoveHold = 0.018f;
    const float ShoveSettle = 0.12f;
    const float ShoveShape = 0.85f;

    const float CrushSnap = 0.028f;
    const float CrushHold = 0.016f;
    const float CrushSettle = 0.095f;
    const float CrushShape = 1.7f;

    const float LeanSnap = 0.05f;
    const float LeanHold = 0.014f;
    const float LeanSettle = 0.14f;
    const float LeanShape = 1f;

    const float TurnSnap = 0.06f;
    const float TurnSettle = 0.28f;
    const float TurnShape = 1.15f;

    const float LiftSnap = 0.04f;
    const float LiftHold = 0.01f;
    const float LiftSettle = 0.1f;
    const float LiftShape = 2.4f;

    // World units at force 1.
    const float ShoveBase = 0.022f;
    const float ShoveGain = 0.34f;
    const float LiftBase = 0.006f;
    const float LiftGain = 0.07f;
    const float LeanBase = 0.7f;
    const float LeanGain = 3.4f;
    const float TurnBase = 1.1f;
    const float TurnGain = 6.5f;

    const float CompressBase = 0.008f;
    const float CompressGain = 0.055f;
    const float SpreadBase = 0.013f;
    const float SpreadGain = 0.092f;
    const float SinkBase = 0.004f;
    const float SinkGain = 0.028f;

    // Fraction of the body's travel the health canvas inherits.
    const float CanvasFollow = 0.68f;

    const float CollapseHoldSeconds = 0.62f;

    struct BodyPart
    {
        public bool IsGun;
        public Transform Part;
        public Vector3 BasePosition;
        public Quaternion BaseRotation;
        public Vector3 BaseScale;
    }

    BodyPart[] parts;
    Renderer[] bodyRenderers;
    Transform canvas;
    Vector3 canvasBase;
    bool posed;
    float centreHeight = 0.85f;
    float footHeight = -0.2f;
    float turnSign = 1f;

    // Root-local. The networked root sits mid-capsule above the head, so lean and squash pivot from here instead.
    Vector3 bodyPivotLocal = new(0f, -1f, 0f);
    Vector3 bodyCentreLocal;

    Vector3 shoveDirection = Vector3.forward;
    Vector3 visualOffset;
    HitStampFlash contact;
    float contactInset;
    float force;
    float elapsed;
    float lifetime;
    bool collapsing;
    bool running;

    private bool diving;
    private bool landing;
    private float diveStart;
    private float landingArc;
    private float recoveryProgress;
    private static readonly int RecoveryState = Animator.StringToHash("DiveRecovery");
    private float? replayTime;
    private Vector3 lastPosition;
    private Vector3 diveDirection;

    const float PeekSidestep = 0.4f;
    const float PeekGunReach = 0.35f;
    // Rigid arm segments part from the torso beyond this.
    const float PeekShoulderReach = 0.12f;
    const float PeekTorsoLeanDegrees = 16f;
    const float PeekSeconds = 0.2f;

    static readonly string[] GunModelSuffixes = { "rifle", "pistol", "shotgun" };
    static readonly HashSet<string> ShoulderBoneNames = new()
    {
        "ShoulderL",
        "ShoulderR",
        "shoulder.L",
        "shoulder.R",
    };

    // A bone moved after animation. Clips may leave it alone or stop writing while culled, so the unposed value is kept.
    class PeekBone
    {
        public Transform Bone;
        public float Reach;
        public bool Leans => Reach <= 0f;
        private bool posed;
        private Vector3 restPosition;
        private Vector3 posedPosition;
        private Quaternion restRotation;
        private Quaternion posedRotation;

        public void Release()
        {
            if (!posed || Bone == null)
                return;
            if (Bone.localPosition == posedPosition)
                Bone.localPosition = restPosition;
            if (Bone.localRotation == posedRotation)
                Bone.localRotation = restRotation;
            posed = false;
        }

        public void Pose(Vector3 swing, Quaternion lean)
        {
            if (Bone == null)
                return;
            restPosition = Bone.localPosition;
            restRotation = Bone.localRotation;
            if (Leans)
                Bone.rotation = lean * Bone.rotation;
            else
                Bone.position += swing * Reach;
            posedPosition = Bone.localPosition;
            posedRotation = Bone.localRotation;
            posed = true;
        }
    }

    private PeekBone[] peekBones;

    private Vector3 peekTarget;
    private Vector3 peekPose;

    internal void SetPeek(Vector2Int direction)
    {
        peekTarget = new Vector3(direction.x, 0f, direction.y);
        if (peekTarget != Vector3.zero && EnsureBody())
            enabled = true;
    }

    internal void SetDiveState(string state, float? sampleTime = null)
    {
        bool flight = state == "Dive";
        bool recovery = state == "DiveRecovery";
        if (!flight && !recovery)
        {
            diving = landing = false;
            return;
        }
        if (!EnsureBody())
            return;

        if (!diving && !landing)
        {
            lastPosition = transform.position;
            diveDirection = transform.forward;
        }
        if (recovery && !landing)
        {
            landingArc = diving ? FlightArc(DiveTime) : 0f;
            recoveryProgress = 0f;
        }
        diving = flight;
        landing = recovery;
        diveStart = Time.time;
        replayTime = sampleTime;
        enabled = true;
    }

    internal void SampleRecovery(Animator rig, float progress)
    {
        recoveryProgress = Mathf.Clamp01(progress);
        if (rig != null && rig.isActiveAndEnabled && rig.runtimeAnimatorController != null
            && rig.HasState(0, RecoveryState))
            rig.Play(RecoveryState, 0, recoveryProgress);
    }

    internal void Strike(Vector3 sourcePosition, float hitForce)
    {
        if (!EnsureBody())
            return;

        shoveDirection = HitBody.AwayFrom(transform, sourcePosition);

        // A weaker follow-up hit must preserve the remaining recoil.
        if (running && !collapsing)
        {
            float left = 1f - Mathf.Clamp01(elapsed / Mathf.Max(0.01f, lifetime));
            hitForce = Mathf.Max(hitForce, force * left);
        }

        force = HitBody.Force(hitForce);
        lifetime = TurnSnap + TurnSettle;

        collapsing = false;
        visualOffset = Vector3.zero;
        elapsed = 0f;
        running = true;
        enabled = true;

        contactInset = HitStampFlash.ContactInset(force);
        contact = HitStampFlash.SpawnContact(
            ContactPoint(),
            -shoveDirection,
            force,
            0.12f + 0.6f * force
        );
    }

    internal void Fall(Vector3 sourcePosition, Color teamColor)
    {
        if (!EnsureBody())
            return;

        shoveDirection = HitBody.AwayFrom(transform, sourcePosition);
        force = 1.15f;
        visualOffset = Vector3.zero;

        HitDeathPuppet.Spawn(
            transform,
            bodyRenderers,
            shoveDirection,
            teamColor,
            centreHeight,
            footHeight,
            turnSign
        );

        // Hide the server model during the frame it overlaps the corpse.
        collapsing = true;
        elapsed = 0f;
        lifetime = CollapseHoldSeconds;
        running = true;
        enabled = true;
        ApplyPose(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);

        contact = null;
    }

    void LateUpdate()
    {
        // Apply after animation so root motion cannot overwrite the pose.
        if (diving || landing)
        {
            Vector3 travel = Vector3.ProjectOnPlane(transform.position - lastPosition, Vector3.up);
            lastPosition = transform.position;
            if (travel.sqrMagnitude > 0.0001f)
                diveDirection = travel.normalized;
            if (landing && recoveryProgress >= 1f)
                landing = false;
        }

        peekPose = Vector3.MoveTowards(peekPose, peekTarget, Time.deltaTime / PeekSeconds);

        elapsed += Time.deltaTime;
        if (running && elapsed >= lifetime)
        {
            running = false;
            collapsing = false;
            contact = null;
        }
        if (!running)
        {
            if (diving || landing || peekPose != Vector3.zero || peekTarget != Vector3.zero)
                ApplyPose(0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f);
            else
                Restore();
            return;
        }

        if (collapsing)
        {
            ApplyPose(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            return;
        }

        float shove = Envelope(elapsed, ShoveSnap, ShoveHold, ShoveSettle, ShoveShape);
        float crush = Envelope(elapsed, CrushSnap, CrushHold, CrushSettle, CrushShape);
        float lean = Envelope(elapsed, LeanSnap, LeanHold, LeanSettle, LeanShape);
        float turn = Envelope(elapsed, TurnSnap, 0f, TurnSettle, TurnShape);
        float lift = Envelope(elapsed, LiftSnap, LiftHold, LiftSettle, LiftShape);

        ApplyPose(
            (ShoveBase + ShoveGain * force) * shove,
            (LiftBase + LiftGain * force) * lift,
            (LeanBase + LeanGain * force) * lean,
            (TurnBase + TurnGain * force) * turn * turnSign,
            (CompressBase + CompressGain * force) * crush,
            (SpreadBase + SpreadGain * force) * crush,
            (SinkBase + SinkGain * force) * crush,
            1f
        );

        // Update the mark with the body to avoid a one-frame lag.
        if (contact != null)
            contact.Track(ContactPoint());
    }

    void OnDisable() => Restore();

    // Snap, hold, then a cosine spring that overshoots and is exactly zero at the end; shape flattens the rebound without changing the duration.
    static float Envelope(float time, float snap, float hold, float settle, float shape)
    {
        if (time <= 0f)
            return 0f;
        if (time < snap)
            return 1f - Mathf.Pow(1f - Mathf.Clamp01(time / Mathf.Max(0.0001f, snap)), 4f);

        float held = time - snap;
        if (held < hold)
            return 1f;

        float progress = Mathf.Clamp01((held - hold) / Mathf.Max(0.0001f, settle));
        if (progress >= 1f)
            return 0f;
        return Mathf.Pow(1f - progress, shape) * Mathf.Cos(Mathf.PI * progress);
    }

    private float DiveTime => replayTime ?? (Time.time - diveStart);

    private static float FlightArc(float t) => Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.48f));

    private void ApplyDive(ref Quaternion turn, ref Vector3 offset)
    {
        float t = DiveTime;
        float launch = landing ? 1f : Mathf.SmoothStep(0f, 1f, t / 0.21f);
        float rise = landing ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 1f, recoveryProgress)) : 0f;
        float prone = launch * (1f - rise);
        float arc = diving ? FlightArc(t) : landingArc * Mathf.Clamp01(1f - t / 0.09f);
        float brace = landing ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.19f)) : 0f;
        float halfHeight = bodyCentreLocal.y - bodyPivotLocal.y;
        float yaw = Vector3.SignedAngle(transform.forward, diveDirection, Vector3.up);
        Quaternion pose = Quaternion.AngleAxis(yaw * (1f - rise), Vector3.up)
            * Quaternion.Euler(73f * prone, 0f, turnSign * (18f * prone + 15f * brace));

        Vector3 centre = bodyCentreLocal - bodyPivotLocal;
        offset += centre - pose * centre;
        offset.y += halfHeight * (0.61f * arc - 0.43f * prone - 0.1f * brace);
        turn *= pose;
    }

    private Vector3 PeekSwing => peekPose.normalized * Mathf.SmoothStep(0f, 1f, peekPose.magnitude);

    private void ReleasePeekBones()
    {
        if (peekBones == null)
            return;
        // Children first, so each parent returns to rest under settled children.
        for (int i = peekBones.Length - 1; i >= 0; i--)
            peekBones[i].Release();
    }

    private void PosePeekBones(Vector3 swing)
    {
        peekBones ??= FindPeekBones();
        Quaternion lean = Quaternion.AngleAxis(
            PeekTorsoLeanDegrees * swing.magnitude,
            Vector3.Cross(Vector3.up, swing)
        );
        foreach (PeekBone bone in peekBones)
            bone.Pose(swing, lean);
    }

    private PeekBone[] FindPeekBones()
    {
        List<PeekBone> found = new();
        foreach (BodyPart part in parts)
        {
            if (part.Part == null)
                continue;
            foreach (Transform bone in part.Part.GetComponentsInChildren<Transform>(true))
            {
                string parent = bone.parent != null ? bone.parent.name : "";
                bool leans = (bone.name == "Torso" && parent == "Hips") || bone.name == "spine.002";
                bool holdsGun =
                    bone.name == "Gun"
                    || (parent == "Person" && bone.name is ("Bone" or "Bone.002"));
                float reach =
                    ShoulderBoneNames.Contains(bone.name) ? PeekShoulderReach
                    : holdsGun ? PeekGunReach
                    : 0f;
                if (leans || reach > 0f)
                    found.Add(new PeekBone { Bone = bone, Reach = reach });
            }
        }
        return found.ToArray();
    }

    private static bool IsGunModel(string partName)
    {
        foreach (string suffix in GunModelSuffixes)
        {
            if (partName.EndsWith(suffix, System.StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    void ApplyPose(
        float shove,
        float lift,
        float leanDegrees,
        float turnDegrees,
        float compress,
        float spread,
        float sink,
        float uniform
    )
    {
        if (parts == null || parts.Length == 0)
            return;

        // Compute the horizontal push in world space before converting to local space.
        Vector3 localUp = transform.InverseTransformDirection(Vector3.up);
        Vector3 localAim = transform.InverseTransformDirection(shoveDirection);
        Vector3 leanAxis = transform.InverseTransformDirection(
            Vector3.Cross(Vector3.up, shoveDirection)
        );

        Quaternion turn =
            Quaternion.AngleAxis(leanDegrees, leanAxis)
            * Quaternion.AngleAxis(turnDegrees, localUp);

        visualOffset = shoveDirection * shove + Vector3.up * lift;

        Vector3 rootSquash = Squash(localAim, localUp, compress, spread, sink, uniform);
        Vector3 localOffset = transform.InverseTransformVector(visualOffset);
        Quaternion hitTurn = turn;
        Vector3 hitOffset = localOffset;
        if ((diving || landing) && !collapsing)
            ApplyDive(ref turn, ref localOffset);

        ReleasePeekBones();
        Vector3 gunOffset = Vector3.zero;
        if (peekPose != Vector3.zero && !diving && !landing && !collapsing)
        {
            Vector3 swing = PeekSwing;
            localOffset += transform.InverseTransformVector(swing * PeekSidestep);
            gunOffset = transform.InverseTransformVector(swing * PeekGunReach);
        }

        for (int i = 0; i < parts.Length; i++)
        {
            Transform part = parts[i].Part;
            if (part == null)
                continue;

            // Offsets use root axes. Scale uses the imported model’s axes, which may be rotated.
            Quaternion intoPart = Quaternion.Inverse(parts[i].BaseRotation);
            Vector3 crushed = Vector3.Scale(parts[i].BasePosition - bodyPivotLocal, rootSquash);

            part.localPosition = bodyPivotLocal + turn * crushed + localOffset;
            if (parts[i].IsGun)
                part.localPosition += gunOffset;
            part.localRotation = turn * parts[i].BaseRotation;
            part.localScale = Vector3.Scale(
                parts[i].BaseScale,
                Squash(intoPart * localAim, intoPart * localUp, compress, spread, sink, uniform)
            );
        }

        if (gunOffset != Vector3.zero)
            PosePeekBones(PeekSwing);

        if (canvas != null)
        {
            Vector3 lead = bodyCentreLocal - bodyPivotLocal;
            Vector3 carried = hitTurn * Vector3.Scale(lead, rootSquash) - lead + hitOffset;
            canvas.localPosition = canvasBase + carried * CanvasFollow;
        }

        posed = true;
    }

    // Projected onto the Transform's scale axes; the directions are orthonormal so a diagonal hit blends between axes.
    static Vector3 Squash(
        Vector3 aim,
        Vector3 up,
        float compress,
        float spread,
        float sink,
        float uniform
    )
    {
        Vector3 scale = Vector3.zero;
        for (int axis = 0; axis < 3; axis++)
        {
            float along = aim[axis] * aim[axis];
            float vertical = up[axis] * up[axis];
            float across = Mathf.Max(0f, 1f - along - vertical);
            scale[axis] =
                (along * (1f - compress) + vertical * (1f - sink) + across * (1f + spread))
                * uniform;
        }
        return scale;
    }

    void Restore()
    {
        ReleasePeekBones();
        diving = landing = false;
        peekPose = peekTarget = Vector3.zero;
        running = false;
        collapsing = false;
        visualOffset = Vector3.zero;
        contact = null;

        if (posed)
        {
            if (parts != null)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    Transform part = parts[i].Part;
                    if (part == null)
                        continue;
                    part.localPosition = parts[i].BasePosition;
                    part.localRotation = parts[i].BaseRotation;
                    part.localScale = parts[i].BaseScale;
                }
            }
            if (canvas != null)
                canvas.localPosition = canvasBase;
        }

        posed = false;
        enabled = false;
    }

    // The rest pose is read once, on the first hit, so a mid-reaction hit or another system posing the children cannot overwrite it.
    bool EnsureBody()
    {
        if (parts != null)
            return parts.Length > 0;

        List<Transform> found = new();
        List<Renderer> renderers = new();
        HitBody.Collect(transform, found, renderers);

        parts = new BodyPart[found.Count];
        for (int i = 0; i < found.Count; i++)
        {
            parts[i] = new BodyPart
            {
                Part = found[i],
                IsGun = IsGunModel(found[i].name),
                BasePosition = found[i].localPosition,
                BaseRotation = found[i].localRotation,
                BaseScale = found[i].localScale,
            };
        }

        bodyRenderers = renderers.ToArray();
        turnSign = (GetEntityId().GetHashCode() & 1) == 0 ? 1f : -1f;
        HitBody.Measure(transform, bodyRenderers, out centreHeight, out footHeight);

        float centreLocal = 0f;
        float footLocal = -1f;
        if (HitBody.TryBounds(bodyRenderers, out Bounds bounds))
        {
            Vector3 column = transform.position;
            centreLocal = transform
                .InverseTransformPoint(new Vector3(column.x, bounds.center.y, column.z))
                .y;
            footLocal = transform
                .InverseTransformPoint(new Vector3(column.x, bounds.min.y, column.z))
                .y;
        }
        bodyCentreLocal = new Vector3(0f, centreLocal, 0f);
        bodyPivotLocal = new Vector3(0f, Mathf.Min(footLocal, centreLocal - 0.05f), 0f);

        canvas = FindCanvas();
        canvasBase = canvas != null ? canvas.localPosition : Vector3.zero;

        return parts.Length > 0;
    }

    Transform FindCanvas()
    {
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if (child.GetComponent<Canvas>() != null)
                return child;
        }
        return null;
    }

    Vector3 ContactPoint()
    {
        return transform.position
            + visualOffset
            + Vector3.up * centreHeight
            - shoveDirection * contactInset;
    }
}

class HitStampFlash : MonoBehaviour
{
    static readonly int MassLitId = Shader.PropertyToID("_MassLit");
    static readonly int MassShadeId = Shader.PropertyToID("_MassShade");
    static readonly int HotColorId = Shader.PropertyToID("_HotColor");
    static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
    static readonly int GlintColorId = Shader.PropertyToID("_GlintColor");
    static readonly int FacingId = Shader.PropertyToID("_Facing");
    static readonly int ReachId = Shader.PropertyToID("_Reach");
    static readonly int SolidId = Shader.PropertyToID("_Solid");
    static readonly int HotId = Shader.PropertyToID("_Hot");
    static readonly int BreakId = Shader.PropertyToID("_Break");
    static readonly int SeedId = Shader.PropertyToID("_Seed");

    // Scene-linear values out of an unlit pass; the ember stays under the 1.8 bloom threshold except its red core.
    static readonly Vector4 MassLit = new(0.07f, 0.058f, 0.055f, 1f);
    static readonly Vector4 MassShade = new(0.016f, 0.012f, 0.013f, 1f);
    static readonly Vector4 HotColor = new(1.55f, 0.32f, 0.045f, 1f);
    static readonly Vector4 CoreColor = new(3.2f, 0.34f, 0.05f, 1f);
    static readonly Vector4 GlintColor = new(4.4f, 2.2f, 0.7f, 1f);

    const float HoldSeconds = 0.06f;
    const float FadeSeconds = 0.12f;
    const float DriftDistance = 0.1f;

    Camera board;
    Material material;
    Vector3 anchor;
    Vector3 facing = Vector3.right;
    float size;
    float hotScale;
    float elapsed;

    internal static float ContactInset(float force) => ContactSize(force) * 0.3f;

    static float ContactSize(float force) => 0.9f + 0.85f * Mathf.Clamp01(force);

    internal static HitStampFlash SpawnContact(
        Vector3 position,
        Vector3 towardSource,
        float force,
        float hotScale
    )
    {
        Shader stampShader = Shader.Find("BattlePlan/HitStamp");
        Camera camera = HitBody.BoardCamera();
        if (stampShader == null || camera == null)
            return null;

        GameObject card = GameObject.CreatePrimitive(PrimitiveType.Quad);
        card.name = "HitStamp";
        Collider cardCollider = card.GetComponent<Collider>();
        if (cardCollider != null)
        {
            // Disable immediately so line-of-sight rays cannot hit the collider before Destroy runs.
            cardCollider.enabled = false;
            Destroy(cardCollider);
        }

        Material material = new(stampShader);
        material.SetVector(MassLitId, MassLit);
        material.SetVector(MassShadeId, MassShade);
        material.SetVector(HotColorId, HotColor);
        material.SetVector(CoreColorId, CoreColor);
        material.SetVector(GlintColorId, GlintColor);
        material.SetFloat(SeedId, Random.Range(0f, 40f));
        material.SetFloat(ReachId, 1f);
        material.SetFloat(SolidId, 1f);
        material.SetFloat(BreakId, 0f);
        material.SetFloat(HotId, Mathf.Clamp01(hotScale));

        Renderer cardRenderer = card.GetComponent<Renderer>();
        cardRenderer.material = material;
        cardRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cardRenderer.receiveShadows = false;
        cardRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;

        HitStampFlash flash = card.AddComponent<HitStampFlash>();
        flash.board = camera;
        flash.material = material;
        flash.anchor = position;
        flash.facing =
            towardSource.sqrMagnitude > 0.0001f ? towardSource.normalized : camera.transform.right;
        flash.size = ContactSize(force);
        flash.hotScale = Mathf.Clamp01(hotScale);
        flash.Place();
        return flash;
    }

    internal void Track(Vector3 position)
    {
        anchor = position;
        Place();
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float total = HoldSeconds + FadeSeconds;
        if (elapsed >= total)
        {
            Destroy(gameObject);
            return;
        }

        if (material == null)
            return;

        if (elapsed < HoldSeconds)
        {
            material.SetFloat(ReachId, 1f + 0.06f * (elapsed / HoldSeconds));
            material.SetFloat(HotId, hotScale);
            material.SetFloat(BreakId, 0f);
            material.SetFloat(SolidId, 1f);
        }
        else
        {
            float fading = (elapsed - HoldSeconds) / FadeSeconds;
            material.SetFloat(ReachId, 1.06f + 0.16f * fading);
            material.SetFloat(HotId, hotScale * Mathf.Clamp01(1f - fading * 1.9f));
            material.SetFloat(BreakId, Mathf.Clamp01((fading - 0.12f) * 1.15f));
            material.SetFloat(SolidId, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, fading)));
        }

        Place();
    }

    void Place()
    {
        if (board == null || material == null)
            return;

        Transform view = board.transform;
        float drift = DriftDistance * (1f - Mathf.Pow(1f - Mathf.Clamp01(elapsed / (HoldSeconds + FadeSeconds)), 2f));

        // Bias toward the camera while preserving wall occlusion.
        transform.SetPositionAndRotation(anchor + facing * drift - view.forward * 0.3f, view.rotation);
        transform.localScale = Vector3.one * size;
        material.SetVector(
            FacingId,
            new Vector4(Vector3.Dot(facing, view.right), Vector3.Dot(facing, view.up), 0f, 0f)
        );
    }

    void OnDestroy()
    {
        if (material == null)
            return;
        Destroy(material);
        material = null;
    }
}

// The copy survives unit deactivation and shares timing with DeathCollapse.
class HitDeathPuppet : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    const float SinkSeconds = DeathCollapse.SinkSeconds;
    const float SubmergedSeconds = DeathCollapse.SubmergedSeconds;
    const float SwallowSeconds = DeathCollapse.SwallowSeconds;

    const float SwallowDepth = 1.05f;

    const float SwallowHeight = 0.42f;

    const float TiltDegrees = 7f;
    const float YawDegrees = 13f;

    static readonly Color CharColor = new(0.03f, 0.038f, 0.046f, 1f);

    const float TeamInChar = 0.22f;

    const float CharDelay = 0.12f;

    const float CharSeconds = 0.26f;

    const float RimStrength = 0.016f;

    readonly List<Mesh> bakedMeshes = new();
    Renderer[] pieces;
    Color[] albedo;
    MaterialPropertyBlock properties;

    Vector3 origin;
    Vector3 tiltAxis = Vector3.forward;
    Vector3 baseScale = Vector3.one;
    Quaternion baseRotation = Quaternion.identity;
    Color charTone = CharColor;
    float footHeight = -0.2f;
    float spinSign = 1f;
    float elapsed;

    internal static void SpawnFor(Transform root, Vector3 sourcePosition, Color teamColor)
    {
        if (root == null)
            return;

        List<Transform> parts = new();
        List<Renderer> renderers = new();
        HitBody.Collect(root, parts, renderers);
        if (renderers.Count == 0)
            return;

        HitBody.Measure(root, renderers, out float centreHeight, out float footHeight);
        float spinSign = (root.GetEntityId().GetHashCode() & 1) == 0 ? 1f : -1f;
        Vector3 direction = HitBody.AwayFrom(root, sourcePosition);
        Spawn(root, renderers.ToArray(), direction, teamColor, centreHeight, footHeight, spinSign);
    }

    internal static void Spawn(
        Transform root,
        Renderer[] sources,
        Vector3 direction,
        Color teamColor,
        float centreHeight,
        float footHeight,
        float spinSign
    )
    {
        if (root == null || sources == null || sources.Length == 0)
            return;

        GameObject host = new("HitDeathPuppet");
        host.transform.SetPositionAndRotation(root.position, root.rotation);
        host.transform.localScale = root.lossyScale;

        HitDeathPuppet puppet = host.AddComponent<HitDeathPuppet>();
        puppet.Build(root, sources);
        if (puppet.pieces == null || puppet.pieces.Length == 0)
        {
            Destroy(host);
            return;
        }

        Vector3 axis = Vector3.Cross(Vector3.up, direction);
        puppet.origin = root.position;
        puppet.baseScale = host.transform.localScale;
        puppet.baseRotation = root.rotation;
        puppet.tiltAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.right;
        puppet.charTone = Color.Lerp(CharColor, teamColor * 0.22f, TeamInChar);
        // Clamp the pivot below the root so compression keeps the feet on the floor.
        puppet.footHeight = Mathf.Min(footHeight, centreHeight - 0.1f);
        puppet.spinSign = spinSign;
        puppet.Pose();
    }

    void Build(Transform root, Renderer[] sources)
    {
        List<Renderer> built = new();
        List<Color> tints = new();

        for (int i = 0; i < sources.Length; i++)
        {
            // Use activeSelf because the unit may already be inactive.
            Renderer source = sources[i];
            if (source == null || !source.enabled || !source.gameObject.activeSelf)
                continue;

            Mesh mesh = null;
            if (source is SkinnedMeshRenderer skinned)
            {
                mesh = new Mesh { name = "HitDeathBake" };
                // useScale: a skinned mesh's own transform scale is never read, so the default bake leaves it in the vertices and posing the copy applies it twice.
                skinned.BakeMesh(mesh, true);
                bakedMeshes.Add(mesh);
            }
            else if (source.TryGetComponent(out MeshFilter filter))
            {
                mesh = filter.sharedMesh;
            }

            if (mesh == null)
                continue;

            Matrix4x4 relative = root.worldToLocalMatrix * source.transform.localToWorldMatrix;
            GameObject piece = new(source.name) { layer = source.gameObject.layer };
            piece.transform.SetParent(transform, false);
            piece.transform.localPosition = (Vector3)relative.GetColumn(3);
            piece.transform.localRotation = relative.rotation;
            piece.transform.localScale = relative.lossyScale;

            piece.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer pieceRenderer = piece.AddComponent<MeshRenderer>();
            // Tint via a property block to preserve shared crew materials.
            pieceRenderer.sharedMaterials = source.sharedMaterials;
            pieceRenderer.shadowCastingMode = source.shadowCastingMode;
            pieceRenderer.receiveShadows = false;

            Material shared = source.sharedMaterial;
            built.Add(pieceRenderer);
            tints.Add(
                shared != null && shared.HasProperty(BaseColorId)
                    ? shared.GetColor(BaseColorId)
                    : Color.white
            );
        }

        pieces = built.ToArray();
        albedo = tints.ToArray();
        properties = new MaterialPropertyBlock();
    }

    void Update()
    {
        if (pieces == null || pieces.Length == 0)
            return;

        elapsed += Time.deltaTime;
        if (elapsed >= SinkSeconds + SubmergedSeconds + SwallowSeconds)
        {
            Destroy(gameObject);
            return;
        }

        Pose();
    }

    void Pose()
    {
        float sink = Mathf.Pow(Mathf.Clamp01(elapsed / SinkSeconds), 1.35f);
        float swallow = Mathf.Clamp01(
            (elapsed - SinkSeconds - SubmergedSeconds) / SwallowSeconds
        );
        float gone = swallow * swallow;

        float squat = Mathf.Lerp(1f, DeathCollapse.CrushHeight, sink) * Mathf.Lerp(1f, SwallowHeight, gone);
        float spread = Mathf.Lerp(1f, DeathCollapse.CrushSpread, sink) * Mathf.Lerp(1f, 0.86f, gone);
        float depth = DeathCollapse.SinkDepth * sink + SwallowDepth * gone;

        Quaternion turn =
            Quaternion.AngleAxis(TiltDegrees * sink * spinSign, tiltAxis)
            * Quaternion.AngleAxis(YawDegrees * sink * spinSign, Vector3.up);

        Vector3 pivot = origin + Vector3.up * (footHeight - depth);

        transform.rotation = turn * baseRotation;
        transform.position = pivot + turn * (Vector3.up * (-footHeight * squat));
        transform.localScale = Vector3.Scale(baseScale, new Vector3(spread, squat, spread));

        Tint(
            Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(CharDelay, CharDelay + CharSeconds, elapsed)
            )
        );
    }

    void Tint(float progress)
    {
        if (pieces == null || properties == null)
            return;

        float gain = Mathf.Lerp(0.95f, 0.28f, progress);
        float blend = Mathf.Lerp(0.12f, 0.94f, progress);

        // Emission may be disabled on a crew material; nothing here depends on it.
        Color rim =
            DeathCollapse.VoidLight
            * (RimStrength * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, progress)));

        for (int i = 0; i < pieces.Length; i++)
        {
            Renderer piece = pieces[i];
            if (piece == null)
                continue;
            Color tint = Color.Lerp(albedo[i], charTone, blend) * gain;
            tint.a = albedo[i].a;
            piece.GetPropertyBlock(properties);
            properties.SetColor(BaseColorId, tint);
            properties.SetColor(EmissionColorId, rim);
            piece.SetPropertyBlock(properties);
        }
    }

    void OnDestroy()
    {
        for (int i = 0; i < bakedMeshes.Count; i++)
        {
            if (bakedMeshes[i] != null)
                Destroy(bakedMeshes[i]);
        }
        bakedMeshes.Clear();
    }
}
