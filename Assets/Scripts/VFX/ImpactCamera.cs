using UnityEngine;

// Purely local and visual. Call on every peer.
public static class ImpactCamera
{
    // A fraction of frame height at the impact's depth rather than world units.
    const float KickFrameFraction = 0.0056f;

    const float StrengthExponent = 1.35f;
    const float MaxStrength = 3f;

    const float ShortestSeconds = 0.20f;
    const float LongestSeconds = 0.34f;
    const float DecayRate = 4.2f;

    // Clock-driven rather than per-frame Random so a hit shakes identically at any frame rate; reversals must span several frames or the shake aliases.
    const float PrimaryHertz = 5f;
    const float SecondaryHertz = 7f;

    const float SwayWeight = 0.22f;

    const float DollyWeight = 3f;

    const float RollDegreesAtUnitStrength = 1.92f;
    const float PitchShareOfRoll = 0.1f;
    const float MaxRotationDegrees = 5.5f;

    const float LateralThreshold = 0.2f;

    const float EdgeAttenuation = 0.75f;
    const float OffscreenAttenuation = 0.35f;

    // Distances outside this range are a caller mistake, not a framing choice.
    const float NearestImpact = 4f;
    const float FurthestImpact = 80f;

    const float MaxHitstopSeconds = 0.12f;
    const float TimeScaleEpsilon = 0.0005f;

    // The shake runs on scaled time, so past this much unscaled stall it hands the pose back rather than wait for a stopped clock.
    const float StallGraceSeconds = 0.5f;

    // Bounds a hitch. A stalled frame must not teleport a live oscillation to an arbitrary phase.
    const float LongestFrameStep = 0.05f;

    const int MaxConcurrentShakes = 8;

    const float StackedOffsetLimit = 2.5f;
    const float StackedDollyLimit = 1.6f;

    static Driver driver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        driver = null;
    }

    // strength: 0 is imperceptible, 1 a standard grenade, 2 the biggest hit in the game.
    public static void Punch(Vector3 worldPosition, float strength = 1f)
    {
        if (float.IsNaN(strength) || strength <= 0.01f)
            return;

        float positionCheck = worldPosition.sqrMagnitude;
        if (float.IsNaN(positionCheck) || float.IsInfinity(positionCheck))
            return;

        Camera camera = BoardCamera();
        if (camera == null)
            return;

        Driver active = EnsureDriver();
        if (active == null)
            return;

        Transform view = camera.transform;
        float clampedStrength = Mathf.Min(strength, MaxStrength);
        float scaled = Mathf.Pow(clampedStrength, StrengthExponent);
        float attenuation = ViewAttenuation(camera, worldPosition);

        Vector3 toCamera = view.position - worldPosition;
        float distance = Mathf.Clamp(toCamera.magnitude, NearestImpact, FurthestImpact);
        float frameHeight = 2f * distance * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float amplitude = KickFrameFraction * frameHeight * scaled * attenuation;
        float rollDegrees = RollDegreesAtUnitStrength * scaled * attenuation;

        Vector3 local = view.InverseTransformDirection(toCamera.normalized);
        Vector2 lateral = new(local.x, local.y);
        float lateralLength = lateral.magnitude;
        Vector2 direction = lateralLength > LateralThreshold ? lateral / lateralLength : Vector2.up;

        active.Add(
            camera,
            new Shake
            {
                KickAxis = ToParentSpace(view, view.right * direction.x + view.up * direction.y),
                SwayAxis = ToParentSpace(view, view.right * -direction.y + view.up * direction.x),
                DollyAxis = ToParentSpace(view, -view.forward * Mathf.Clamp01(-local.z)),
                Amplitude = amplitude,
                PitchDegrees = -rollDegrees * PitchShareOfRoll * direction.y,
                RollDegrees = rollDegrees * (direction.x >= 0f ? -1f : 1f),
                SwayPhase = PhaseFor(worldPosition),
                Duration = Mathf.Lerp(
                    ShortestSeconds,
                    LongestSeconds,
                    Mathf.Clamp01((clampedStrength - 0.5f) / 1.5f)
                ),
            }
        );
    }

    // The shake freezes with the world. seconds is unscaled; a timeScale of 0 is a hard stop.
    public static void Hitstop(float seconds = 0.06f, float timeScale = 0.02f)
    {
        if (float.IsNaN(seconds) || float.IsNaN(timeScale))
            return;

        float hold = Mathf.Clamp(seconds, 0f, MaxHitstopSeconds);
        if (hold <= 0f)
            return;

        Driver active = EnsureDriver();
        if (active == null)
            return;

        active.HoldTime(hold, Mathf.Clamp01(timeScale));
    }

    // Live shakes continue from the new pose in LateUpdate, so navigation never bakes an impact offset into the resting pose.
    public static void PrepareForExternalCameraMotion(Camera camera)
    {
        driver?.PrepareForExternalMotion(camera);
    }

    /// <summary>Deterministic per location, so a revision can be compared frame for frame.</summary>
    static float PhaseFor(Vector3 worldPosition)
    {
        return Mathf.Repeat(worldPosition.x * 12.9898f + worldPosition.z * 78.233f, Mathf.PI * 2f);
    }

    static Camera BoardCamera()
    {
        Camera camera = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        return camera != null ? camera : Camera.main;
    }

    // Offsets are written to the local pose so a moving parent rig still composes; the axes are resolved out of world space once.
    static Vector3 ToParentSpace(Transform view, Vector3 worldDirection)
    {
        Transform parent = view.parent;
        return parent != null ? parent.InverseTransformDirection(worldDirection) : worldDirection;
    }

    static float ViewAttenuation(Camera camera, Vector3 worldPosition)
    {
        Vector3 viewport = camera.WorldToViewportPoint(worldPosition);
        if (viewport.z <= 0f || float.IsNaN(viewport.x) || float.IsNaN(viewport.y))
            return OffscreenAttenuation;

        float offCentre =
            Mathf.Max(Mathf.Abs(viewport.x - 0.5f), Mathf.Abs(viewport.y - 0.5f)) * 2f;
        return offCentre <= 1f
            ? Mathf.Lerp(1f, EdgeAttenuation, offCentre)
            : Mathf.Lerp(EdgeAttenuation, OffscreenAttenuation, Mathf.Clamp01(offCentre - 1f));
    }

    // The only clock a hitstop may measure itself on; pinned to Time.captureDeltaTime under the capture rig so filmed freezes match played ones.
    static float UnscaledFrameDelta()
    {
        float delta = Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime;
        return Mathf.Min(delta, LongestFrameStep);
    }

    // Time.deltaTime is fixed at the top of the frame, so a freeze releasing mid-frame releases on the same frame as every other effect.
    static float ScaledFrameDelta()
    {
        float ceiling = UnscaledFrameDelta() * Mathf.Max(Time.timeScale, 0f);
        return Mathf.Clamp(Time.deltaTime, 0f, ceiling);
    }

    static Driver EnsureDriver()
    {
        if (driver != null)
            return driver;
        if (!Application.isPlaying)
            return null;

        GameObject host = new("ImpactCameraDriver") { hideFlags = HideFlags.HideAndDontSave };
        driver = host.AddComponent<Driver>();
        return driver;
    }

    struct Shake
    {
        public Vector3 KickAxis;
        public Vector3 SwayAxis;
        public Vector3 DollyAxis;
        public float Amplitude;
        public float PitchDegrees;
        public float RollDegrees;
        public float SwayPhase;
        public float Duration;
        public float Elapsed;
        public float UnscaledElapsed;
    }

    // The one authoritative base pose; every live shake is summed as an offset so overlapping hits still hand the pose back exactly.
    sealed class Driver : MonoBehaviour
    {
        // A mismatch beyond storage noise means another system repositioned the rig, and its pose outranks ours.
        const float PoseEpsilonSquared = 1e-8f;
        const float RotationEpsilon = 1e-6f;

        readonly Shake[] shakes = new Shake[MaxConcurrentShakes];
        int shakeCount;

        Transform anchor;
        Vector3 basePosition;
        Quaternion baseRotation = Quaternion.identity;
        Vector3 appliedPosition;
        Quaternion appliedRotation = Quaternion.identity;
        bool anchored;
        bool applied;

        Camera boardCamera;

        float holdRemaining;
        float holdElapsed;
        float heldTimeScale;
        float appliedTimeScale;
        float restoreTimeScale = 1f;
        bool holding;

        public void Add(Camera camera, Shake shake)
        {
            boardCamera = camera;

            if (shakeCount < shakes.Length)
            {
                shakes[shakeCount++] = shake;
                return;
            }

            int spent = 0;
            for (int i = 1; i < shakeCount; i++)
            {
                if (
                    shakes[i].Elapsed / shakes[i].Duration
                    > shakes[spent].Elapsed / shakes[spent].Duration
                )
                    spent = i;
            }
            shakes[spent] = shake;
        }

        public void HoldTime(float seconds, float scale)
        {
            if (holding)
            {
                // Overlapping calls extend one freeze, capped, instead of stacking into a permanent one.
                float extended = Mathf.Min(
                    Mathf.Max(holdRemaining, seconds),
                    MaxHitstopSeconds - holdElapsed
                );
                if (extended <= 0f)
                {
                    ReleaseTime();
                    return;
                }
                heldTimeScale = Mathf.Min(heldTimeScale, scale);
                holdRemaining = extended;
            }
            else
            {
                // A world already paused or slower than the freeze gains nothing, and caching its scale would restore the wrong value.
                if (Time.timeScale <= scale + TimeScaleEpsilon)
                    return;

                restoreTimeScale = Time.timeScale;
                heldTimeScale = scale;
                holdRemaining = seconds;
                holdElapsed = 0f;
                holding = true;
            }

            Time.timeScale = heldTimeScale;
            appliedTimeScale = heldTimeScale;
        }

        public void PrepareForExternalMotion(Camera camera)
        {
            if (camera == null || anchor != camera.transform)
                return;

            RestoreAnchor();
        }

        void Update()
        {
            if (!holding)
                return;

            float delta = UnscaledFrameDelta();
            holdElapsed += delta;
            holdRemaining -= delta;
            if (holdRemaining <= 0f)
                ReleaseTime();
        }

        void LateUpdate()
        {
            // Idle leaves the pose alone so other rig owners never fight this driver.
            if (shakeCount == 0 && !applied)
                return;

            Transform target = ResolveTarget();
            if (target != anchor)
            {
                RestoreAnchor();
                anchor = target;
                anchored = false;
            }

            if (anchor == null)
            {
                shakeCount = 0;
                applied = false;
                return;
            }

            if (!anchored || !applied || !PoseIsOurs())
            {
                basePosition = anchor.localPosition;
                baseRotation = anchor.localRotation;
                anchored = true;
                applied = false;
            }

            if (shakeCount == 0)
            {
                RestoreAnchor();
                return;
            }

            Vector3 slide = Vector3.zero;
            Vector3 dolly = Vector3.zero;
            float pitch = 0f;
            float roll = 0f;
            float largest = 0f;
            float delta = ScaledFrameDelta();
            float unscaledDelta = UnscaledFrameDelta();

            for (int i = shakeCount - 1; i >= 0; i--)
            {
                float elapsed = shakes[i].Elapsed;
                float progress = elapsed / shakes[i].Duration;

                // The trailing (1 - progress) term lands the envelope on exactly zero instead of truncating a live oscillation.
                float envelope = Mathf.Exp(-DecayRate * progress) * (1f - progress);
                float kickWave = Mathf.Cos(2f * Mathf.PI * PrimaryHertz * elapsed);
                float swayWave = Mathf.Sin(
                    2f * Mathf.PI * SecondaryHertz * elapsed + shakes[i].SwayPhase
                );

                float amplitude = shakes[i].Amplitude * envelope;
                slide +=
                    shakes[i].KickAxis * (amplitude * kickWave)
                    + shakes[i].SwayAxis * (amplitude * SwayWeight * swayWave);
                dolly += shakes[i].DollyAxis * (amplitude * DollyWeight * kickWave);
                pitch += shakes[i].PitchDegrees * envelope * kickWave;
                roll += shakes[i].RollDegrees * envelope * kickWave;
                largest = Mathf.Max(largest, shakes[i].Amplitude);

                shakes[i].Elapsed = elapsed + delta;
                shakes[i].UnscaledElapsed += unscaledDelta;
                if (
                    shakes[i].Elapsed >= shakes[i].Duration
                    || shakes[i].UnscaledElapsed >= shakes[i].Duration + StallGraceSeconds
                )
                    shakes[i] = shakes[--shakeCount];
            }

            Vector3 offset =
                Limit(slide, largest * StackedOffsetLimit)
                + Limit(dolly, largest * DollyWeight * StackedDollyLimit);

            anchor.localPosition = basePosition + offset;
            anchor.localRotation =
                baseRotation
                * Quaternion.Euler(
                    Mathf.Clamp(pitch, -MaxRotationDegrees, MaxRotationDegrees),
                    0f,
                    Mathf.Clamp(roll, -MaxRotationDegrees, MaxRotationDegrees)
                );
            appliedPosition = anchor.localPosition;
            appliedRotation = anchor.localRotation;
            applied = true;
        }

        void OnDisable()
        {
            RestoreAnchor();
            ReleaseTime();
        }

        static Vector3 Limit(Vector3 offset, float limit)
        {
            float reach = offset.magnitude;
            return reach > limit && reach > 0f ? offset * (limit / reach) : offset;
        }

        Transform ResolveTarget()
        {
            if (boardCamera == null)
                boardCamera = BoardCamera();
            return boardCamera != null ? boardCamera.transform : null;
        }

        bool PoseIsOurs()
        {
            return (anchor.localPosition - appliedPosition).sqrMagnitude <= PoseEpsilonSquared
                && Mathf.Abs(Quaternion.Dot(anchor.localRotation, appliedRotation))
                    >= 1f - RotationEpsilon;
        }

        void RestoreAnchor()
        {
            if (!applied || anchor == null)
            {
                applied = false;
                return;
            }

            anchor.localPosition = basePosition;
            anchor.localRotation = baseRotation;
            appliedPosition = basePosition;
            appliedRotation = baseRotation;
            applied = false;
        }

        void ReleaseTime()
        {
            if (!holding)
                return;

            holding = false;
            holdRemaining = 0f;
            holdElapsed = 0f;

            // The dev speed multiplier, capture rig and match reset all write timeScale; only the value the freeze itself set may be taken back.
            if (Mathf.Abs(Time.timeScale - appliedTimeScale) <= TimeScaleEpsilon)
                Time.timeScale = restoreTimeScale;
        }
    }
}
