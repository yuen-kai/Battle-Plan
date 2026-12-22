using System.Collections;
using Unity.Netcode;
using UnityEngine;

public class Health : NetworkBehaviour
{
    public UnitData unitData;

    // NetworkVariables (not ClientRpcs) so health/alive state survives fog NetworkHide/NetworkShow:
    // NGO drops object-scoped RPCs for clients the object is hidden from, but resyncs
    // NetworkVariables on NetworkShow.
    private NetworkVariable<float> currentHealth = new();
    private NetworkVariable<bool> isAlive = new(true);

    private float damageTakenMultiplier = 1f;
    private readonly NetworkVariable<bool> damageReductionActive = new(false);

    private GuardOrbVisual guardOrb;

    // Crits travel by RPC ahead of the health delta; the window expires one that arrives after its own hit.
    private const float CritAnnouncementSeconds = 0.5f;

    private float critAnnouncedUntil = float.NegativeInfinity;

    private Transform unitCanvas;
    private Transform dodgeAlert;
    private Vector3 alertRestScale;
    private Transform healthBar;
    private Transform healthFill;
    private UnityEngine.UI.Image healthFillImage;
    private float unitCanvasHeight;

    private const float TypicalMaxHealth = 100f;

    // World lift per unit of distance from the camera, so the gap holds at any range and field of view.
    private const float MinCanvasScreenGap = 0.07f;

    // For dev tooling and tests.
    public float CurrentHealth => currentHealth.Value;
    public float MaxHealth => unitData != null ? Mathf.Max(0f, unitData.maxHealth) : 0f;
    public bool IsAlive => isAlive.Value;
    public bool HasDamageReduction => damageReductionActive.Value;

    public override void OnNetworkSpawn()
    {
        unitCanvas = transform.Find("UnitCanvas");
        if (unitCanvas != null && dodgeAlert == null)
        {
            dodgeAlert = unitCanvas.Find("Alert");
            if (dodgeAlert != null)
            {
                alertRestScale = dodgeAlert.localScale;
                dodgeAlert.localPosition += Vector3.up * 0.28f;
            }
        }
        healthBar = unitCanvas != null ? unitCanvas.Find("HealthBar") : null;
        healthFill = healthBar != null ? healthBar.Find("HealthFill") : null;
        healthFillImage =
            healthFill != null ? healthFill.GetComponent<UnityEngine.UI.Image>() : null;
        unitCanvasHeight =
            unitCanvas is RectTransform canvasRect
                ? canvasRect.anchoredPosition.y * transform.localScale.y
                : 0f;

        currentHealth.OnValueChanged += OnHealthChanged;
        isAlive.OnValueChanged += OnAliveChanged;
        damageReductionActive.OnValueChanged += OnDamageReductionChanged;

        if (IsServer)
        {
            isAlive.Value = true;
            currentHealth.Value = unitData.maxHealth;
            damageTakenMultiplier = 1f;
            damageReductionActive.Value = false;
        }

        RefreshGuardPresentation(damageReductionActive.Value);

        UpdateMaxHealthScale();
        UpdateHealthFill(currentHealth.Value);

        // A hidden unit that died before NetworkShow must immediately stay absent on this client.
        if (!IsServer && !isAlive.Value)
            gameObject.SetActive(false);
    }

    public override void OnNetworkDespawn()
    {
        currentHealth.OnValueChanged -= OnHealthChanged;
        isAlive.OnValueChanged -= OnAliveChanged;
        damageReductionActive.OnValueChanged -= OnDamageReductionChanged;
        base.OnNetworkDespawn();
    }

    void Update()
    {
        if (!IsClient || unitCanvas == null)
            return;

        Camera view = GameLoop.ViewCamera;
        if (view == null)
            return;

        if (dodgeAlert != null && dodgeAlert.gameObject.activeSelf)
        {
            float pulse = Mathf.Sin(Time.unscaledTime * Mathf.PI * 3f);
            dodgeAlert.localScale = alertRestScale * (1.55f + 0.2f * pulse);
        }

        unitCanvas.forward = view.transform.forward;
        unitCanvas.position = CanvasPosition(transform.position, unitCanvasHeight, view.transform);
    }

    public static float AuthoredCanvasHeight(Transform unit, Transform canvas) =>
        canvas is RectTransform canvasRect ? canvasRect.anchoredPosition.y * unit.localScale.y : 0f;

    // Works on live units and replay copies.
    public static void ShowHealthBar(
        Transform unit,
        Transform canvas,
        float canvasHeight,
        float health,
        float maxHealth
    )
    {
        if (canvas == null)
            return;

        Camera view = GameLoop.ViewCamera;
        if (view != null)
        {
            canvas.forward = view.transform.forward;
            canvas.position = CanvasPosition(unit.position, canvasHeight, view.transform);
        }

        Transform bar = canvas.Find("HealthBar");
        Transform fill = bar != null ? bar.Find("HealthFill") : null;
        if (bar != null)
            bar.localScale = new Vector3(Mathf.Clamp(maxHealth / TypicalMaxHealth, 0f, 1f), 1f, 1f);
        if (fill == null)
            return;

        float fraction = maxHealth > 0f ? Mathf.Clamp01(health / maxHealth) : 0f;
        fill.localScale = new Vector3(fraction, 1f, 1f);
        UnityEngine.UI.Image image = fill.GetComponent<UnityEngine.UI.Image>();
        if (image != null)
            image.color = TeamPalette.ForHealthFraction(fraction);
    }

    // The near rank is seen almost overhead, so world-Y height projects down the screen. The authored
    // height is topped up along the camera's up axis until the bar clears its unit by MinCanvasScreenGap.
    private static Vector3 CanvasPosition(Vector3 unitPosition, float canvasHeight, Transform lens)
    {
        Vector3 canvasPosition = unitPosition + Vector3.up * canvasHeight;

        Vector3 toUnit = unitPosition - lens.position;
        Vector3 toCanvas = canvasPosition - lens.position;
        float unitDepth = Vector3.Dot(toUnit, lens.forward);
        float canvasDepth = Vector3.Dot(toCanvas, lens.forward);
        if (unitDepth <= 0f || canvasDepth <= 0f)
            return canvasPosition;

        float screenGap =
            Vector3.Dot(toCanvas, lens.up) / canvasDepth - Vector3.Dot(toUnit, lens.up) / unitDepth;

        return screenGap >= MinCanvasScreenGap
            ? canvasPosition
            : canvasPosition + lens.up * ((MinCanvasScreenGap - screenGap) * canvasDepth);
    }

    public void ApplyDamageReductionForRound(float multiplier)
    {
        if (!IsServer || !isAlive.Value)
            return;

        damageTakenMultiplier = Mathf.Min(damageTakenMultiplier, Mathf.Clamp01(multiplier));
        damageReductionActive.Value = damageTakenMultiplier < 1f;
    }

    public void ClearDamageReduction()
    {
        damageTakenMultiplier = 1f;
        if (IsServer)
            damageReductionActive.Value = false;
    }

    // Set while a replay branch stands a recorded board up, suppressing hit, death and number effects.
    public static bool SuppressPresentation;

    public void ServerRestoreState(bool alive, float health, Vector3 position, Quaternion rotation)
    {
        if (!IsServer)
            return;

        if (alive)
        {
            if (!isAlive.Value)
                RespawnAt(position, rotation);
            else
                transform.SetPositionAndRotation(position, rotation);
            currentHealth.Value = Mathf.Clamp(health, 1f, MaxHealth);
            return;
        }

        if (!isAlive.Value)
            return;
        currentHealth.Value = 0f;
        isAlive.Value = false;
        gameObject.SetActive(false);
    }

    public void TakeDamage(float damage, bool crit = false)
    {
        if (!IsServer || !isAlive.Value)
            return;

        if (crit)
            AnnounceCrit();

        bool cannotBeKilled =
            TutorialSession.IsActive
            || SandboxSession.IsImmortal(GetComponent<Unit>()?.TeamIndex ?? -1);
        float floor = cannotBeKilled ? 1f : 0f;
        float before = currentHealth.Value;
        currentHealth.Value = Mathf.Max(floor, currentHealth.Value - damage * damageTakenMultiplier);
        if (currentHealth.Value < before)
        {
            GameLoop.Instance?.RecordReplayDamage(
                gameObject,
                before - currentHealth.Value,
                crit,
                currentHealth.Value <= 0f,
                HitOrigin()
            );
        }
        if (currentHealth.Value > 0f)
        {
            GameLoop.Instance?.NotifyUnitCardStatusChanged(gameObject);
            return;
        }

        isAlive.Value = false;
        GameLoop.Instance?.RecordReplayEvent(
            ReplayEventKind.Death,
            gameObject,
            transform.position,
            transform.position
        );
        GetComponent<Movement>()?.ClearTemporaryMoveSpeedBoost();
        ClearDamageReduction();
        GameLoop.Instance?.DisableUnitCard(gameObject);
        GameLoop.Instance?.NotifyUnitCardStatusChanged(gameObject);

        // Leave the NetworkObject active through this frame's network update so the final
        // NetworkVariable values can be sent before round-end arbitration.
        StartCoroutine(DeactivateOnServerNextFrame());
    }

    // The server marks itself because a NetworkVariable write fires OnValueChanged synchronously on
    // the writer, before this RPC could loop back. Remote peers receive the RPC ahead of the delta.
    private void AnnounceCrit()
    {
        critAnnouncedUntil = Time.time + CritAnnouncementSeconds;

        // Edit-mode harnesses damage an unspawned Health, and NGO logs an error for an RPC sent off a
        // session that is not running.
        if (IsSpawned)
            AnnounceCritClientRpc();
    }

    [ClientRpc]
    private void AnnounceCritClientRpc()
    {
        if (IsServer)
            return;

        critAnnouncedUntil = Time.time + CritAnnouncementSeconds;
    }

    // Consumed so it can only colour one number.
    private bool TakeCritAnnouncement()
    {
        bool announced = Time.time <= critAnnouncedUntil;
        critAnnouncedUntil = float.NegativeInfinity;
        return announced;
    }

#if UNITY_EDITOR
    // Otherwise staging a wounded unit throws a damage number and hit reaction.
    private bool devSuppressImpact;

    // Dev-only. Bypasses TakeDamage, since a kill runs round-end arbitration, and clamps above zero.
    public void DevSetHealth(float value)
    {
        if (!IsServer || !isAlive.Value)
            return;
        devSuppressImpact = true;
        currentHealth.Value = Mathf.Clamp(value, 1f, MaxHealth);
    }
#endif

    // Server-only. Keeps the ability cooldown.
    public bool RespawnAt(Vector3 position, Quaternion rotation)
    {
        if (!IsServer || isAlive.Value)
            return false;

        gameObject.SetActive(true);
        transform.SetPositionAndRotation(position, rotation);
        GetComponent<Ability>()?.ResetForRespawn();

        Movement movement = GetComponent<Movement>();
        if (movement != null)
        {
            movement.PauseMovement();
            movement.ClearTemporaryMoveSpeedBoost();
            movement.moving = false;
        }
        ClearDamageReduction();

        Shooting shooting = GetComponent<Shooting>();
        shooting?.PauseShooting();

        if (dodgeAlert != null)
            dodgeAlert.gameObject.SetActive(false);

        currentHealth.Value = unitData.maxHealth;
        isAlive.Value = true;
        GetComponent<AnimationHandler>()?.PlayAnimation("Idle");
        GameLoop.Instance?.NotifyUnitCardStatusChanged(gameObject);
        return true;
    }

    private IEnumerator DeactivateOnServerNextFrame()
    {
        yield return null;
        if (IsServer && !isAlive.Value)
            gameObject.SetActive(false);
    }

    private void OnHealthChanged(float previousValue, float newValue)
    {
        UpdateHealthFill(newValue);
        if (SuppressPresentation)
            return;

#if UNITY_EDITOR
        if (devSuppressImpact)
        {
            devSuppressImpact = false;
            return;
        }
#endif

        // Impact frame on every peer; NetworkVariable callbacks also fire after fog NetworkShow
        // resync, but only react to an actual decrease.
        if (newValue >= previousValue || !gameObject.activeInHierarchy)
            return;

        float damage = previousValue - newValue;
        float severity = damage / Mathf.Max(1f, MaxHealth);

        // A lethal hit's body belongs to OnAliveChanged; running both would stamp the same contact twice.
        if (newValue > 0f)
            HitReaction.Play(gameObject, HitOrigin(), severity);

        DamagePopup.Spawn(
            transform.position,
            damage,
            ToneFor(severity, newValue <= 0f),
            TakeCritAnnouncement()
        );
    }

    // Knockback direction only. Approximated from the replicated facing rather than replicating a hit position.
    private Vector3 HitOrigin() => transform.position + transform.forward * GameLoop.cellSize;

    public static DamageTone ToneFor(float severity, bool lethal)
    {
        if (lethal || severity >= 0.7f)
            return DamageTone.Critical;
        return severity >= 0.4f ? DamageTone.Heavy : DamageTone.Normal;
    }

    private void OnDamageReductionChanged(bool previousValue, bool newValue)
    {
        RefreshGuardPresentation(newValue);
    }

    private void RefreshGuardPresentation(bool active)
    {
        if (active && guardOrb == null)
            guardOrb = GuardOrbVisual.Attach(gameObject);
        if (guardOrb != null)
            guardOrb.SetGuarded(active);
    }

    private void OnAliveChanged(bool previousValue, bool newValue)
    {
        // Spawned as independent objects so they outlive the deactivation below.
        if (previousValue && !newValue && !SuppressPresentation)
        {
            Color teamColor = TeamPalette.BrightForViewer(
                GameLoop.IsTeamFriendlyToLocalPlayer(
                    gameObject.CompareTag("BlueTeam")
                        ? GameLoop.HostTeamIndex
                        : GameLoop.OpponentTeamIndex
                )
            );
            HitReaction.PlayDeath(gameObject, HitOrigin(), teamColor);
            DeathCollapse.Spawn(transform.position);
        }

        // The host/server controls its active state directly. Death hides the remote object;
        // fog-authorized respawn observers are reactivated after visibility is resolved.
        if (!IsServer && !newValue)
            gameObject.SetActive(false);
    }

    private void UpdateHealthFill(float health)
    {
        if (healthFill == null)
            return;

        float fraction = Mathf.Clamp(health / unitData.maxHealth, 0f, 1f);
        healthFill.localScale = new Vector3(fraction, 1f, 1f);

        // Same ramp and thresholds as the HUD card.
        if (healthFillImage != null)
            healthFillImage.color = TeamPalette.ForHealthFraction(fraction);
    }

    private void UpdateMaxHealthScale()
    {
        if (healthBar == null)
            return;

        healthBar.localScale = new Vector3(
            Mathf.Clamp(unitData.maxHealth / TypicalMaxHealth, 0f, 1f),
            1f,
            1f
        );
    }
}

// Purely local and visual; runs on every peer from the alive-state callback.
static class DeathCollapse
{
    // Read by HitReaction's corpse so the hole and the falling body stay in sync.
    internal const float SinkSeconds = 0.17f;

    internal const float SubmergedSeconds = 0.1f;

    internal const float SwallowSeconds = 0.15f;

    internal const float SinkDepth = 0.46f;

    internal const float CrushHeight = 0.42f;

    internal const float CrushSpread = 1.22f;

    // Linear RGB.
    internal static readonly Color VoidLight = new(0.46f, 3.8f, 4.95f, 1f);

    internal static void Spawn(Vector3 position)
    {
        GameObject root = new("DeathCollapse");
        root.transform.position = new Vector3(position.x, 0f, position.z);
        root.AddComponent<DeathCollapseRunner>().Build();
    }
}

sealed class DeathCollapseRunner : MonoBehaviour
{
    const float HoleCells = 1.35f;

    const float HoleQuadPad = 2.15f;
    const float HoleRadiusCap = 0.52f;

    // Fissure reach past the hole, as a fraction of the quad.
    const float CrackLength = 0.9f;

    // Below the fog overlay tiles at y 0.05 and clear of Aftermath's 0.028 to avoid z-fighting.
    const float HoleHeight = 0.034f;

    const float OpenSeconds = DeathCollapse.SinkSeconds;
    const float PeakSeconds = OpenSeconds + DeathCollapse.SubmergedSeconds;
    const float HoldShrink = 0.97f;
    const float HoldGlow = 0.93f;

    const float LightSeconds = 0.075f;
    const float DrainStart = 0.1f;
    const float DrainEnd = 0.185f;

    const float CloseSeconds = 0.74f;
    const float CloseGain = 1.34f;
    const float CloseSpin = 4.2f;
    const float LifeSeconds = PeakSeconds + CloseSeconds;

    // Radians per second on the torn boundary.
    const float PhaseRate = 22f;

    const int ShardCount = 7;
    const float ShardSinkSeconds = 0.1f;

    static readonly int FloorColorId = Shader.PropertyToID("_FloorColor");
    static readonly int RubbleColorId = Shader.PropertyToID("_RubbleColor");
    static readonly int WallColorId = Shader.PropertyToID("_WallColor");
    static readonly int LipColorId = Shader.PropertyToID("_LipColor");
    static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
    static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
    static readonly int GlintColorId = Shader.PropertyToID("_GlintColor");
    static readonly int GlowId = Shader.PropertyToID("_Glow");
    static readonly int FillId = Shader.PropertyToID("_Fill");
    static readonly int ThroatId = Shader.PropertyToID("_Throat");
    static readonly int WallSoftId = Shader.PropertyToID("_WallSoft");
    static readonly int CrestAtId = Shader.PropertyToID("_CrestAt");
    static readonly int LipWidthId = Shader.PropertyToID("_LipWidth");
    static readonly int CreviceScaleId = Shader.PropertyToID("_CreviceScale");
    static readonly int VeinScaleId = Shader.PropertyToID("_VeinScale");
    static readonly int VeinId = Shader.PropertyToID("_Vein");
    static readonly int CrackId = Shader.PropertyToID("_Crack");
    static readonly int CrackGlowId = Shader.PropertyToID("_CrackGlow");
    static readonly int CrackLengthId = Shader.PropertyToID("_CrackLength");
    static readonly int CloseId = Shader.PropertyToID("_Close");
    static readonly int CloseAxisId = Shader.PropertyToID("_CloseAxis");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int RadiusId = Shader.PropertyToID("_Radius");
    static readonly int RagId = Shader.PropertyToID("_Rag");
    static readonly int RagCountId = Shader.PropertyToID("_RagCount");
    static readonly int ErodeId = Shader.PropertyToID("_Erode");
    static readonly int GrainId = Shader.PropertyToID("_Grain");
    static readonly int GrainScaleId = Shader.PropertyToID("_GrainScale");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int PhaseId = Shader.PropertyToID("_Phase");
    static readonly int ShadowToneId = Shader.PropertyToID("_ShadowTone");
    static readonly int LitToneId = Shader.PropertyToID("_LitTone");
    static readonly int SinkId = Shader.PropertyToID("_Sink");
    static readonly int FacetsId = Shader.PropertyToID("_Facets");
    static readonly int LightDirId = Shader.PropertyToID("_LightDir");

    // Linear RGB.
    static readonly Vector4 HoleFloor = new(0.0062f, 0.0082f, 0.0104f, 1f);
    static readonly Vector4 HoleRubble = new(0.0195f, 0.0375f, 0.053f, 1f);
    static readonly Vector4 HoleWall = new(0.0062f, 0.0105f, 0.0148f, 1f);
    static readonly Vector4 HoleLip = new(0.029f, 0.0385f, 0.0455f, 1f);
    static readonly Vector4 ShardShadow = new(0.0075f, 0.0105f, 0.013f, 1f);
    static readonly Vector4 ShardLit = new(0.03f, 0.036f, 0.042f, 1f);

    static readonly Vector4 VoidWall = new(0.46f, 3.8f, 4.95f, 1f);
    static readonly Vector4 VoidThroat = new(0.02f, 0.135f, 0.95f, 1f);
    static readonly Vector4 VoidGlint = new(3.2f, 4.6f, 4.4f, 1f);

    static readonly Vector4 ShardBounce = new(0.02f, 0.62f, 1.3f, 1f);

    // In rim radii and fractions of the rim.
    const float ThroatDepth = 0.88f;
    const float WallSoftness = 0.09f;
    const float CrestStart = 0.3f;
    const float NearLipWidth = 0.16f;

    // Relief pitch, in uv.
    const float ReliefScale = 168f;
    const float CreviceScale = 74f;
    const float VeinScale = 41f;

    static readonly Vector2 KeyLight = new(0.48f, 0.86f);

    static Mesh sharedQuad;

    sealed class Shard
    {
        public Transform Transform;
        public Material Material;
        public Vector3 From;
        public Vector3 To;
        public float Width;
        public float Delay;
        public float FallSeconds;
        public float Roll;
        public float RollRate;
        public bool Retired;
    }

    Transform cameraTransform;
    Material holeMaterial;
    Shard[] shards;

    float cell = 2.7f;
    float holeDiameter;
    float holeQuadSize;
    float holePhase;
    float closeAngle;
    float elapsed;
    float lifetime;

    public void Build()
    {
        Camera boardCamera = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        if (boardCamera == null)
            boardCamera = Camera.main;
        cameraTransform = boardCamera != null ? boardCamera.transform : null;

        cell = Mathf.Max(0.5f, GameLoop.cellSize);

        BuildHole();
        BuildShards();

        lifetime = holeMaterial != null ? LifeSeconds : 0f;
        if (shards != null)
        {
            for (int i = 0; i < shards.Length; i++)
            {
                Shard shard = shards[i];
                if (shard == null)
                    continue;
                lifetime = Mathf.Max(
                    lifetime,
                    shard.Delay + shard.FallSeconds + ShardSinkSeconds
                );
            }
        }

        if (lifetime <= 0.01f)
        {
            Destroy(gameObject);
            return;
        }

        // Posed before the first frame is drawn; an unsized quad is a one-metre white square.
        Step(0f);
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        if (elapsed >= lifetime)
        {
            Destroy(gameObject);
            return;
        }

        Step(elapsed);
    }

    void Step(float time)
    {
        StepHole(time);
        StepShards(time);
    }

    void BuildHole()
    {
        MeshRenderer renderer = CreateQuad(
            "Hole",
            Shader.Find("BattlePlan/DeathMark"),
            out holeMaterial
        );
        if (renderer == null)
            return;

        holeDiameter = HoleCells * cell;
        holeQuadSize = holeDiameter * HoleQuadPad;
        holePhase = Random.Range(0f, 20f);

        // The shader reads +v as away from the camera along the ground, so the quad is yawed to the viewer.
        Vector3 alongView = cameraTransform != null ? cameraTransform.forward : Vector3.forward;
        alongView.y = 0f;
        float yaw =
            alongView.sqrMagnitude > 0.0001f
                ? Mathf.Atan2(alongView.x, alongView.z) * Mathf.Rad2Deg
                : 0f;

        Transform quad = renderer.transform;
        quad.localPosition = Vector3.up * HoleHeight;
        quad.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(90f, 0f, 0f);
        quad.localScale = Vector3.one * holeQuadSize;

        closeAngle = Random.Range(0f, Mathf.PI * 2f);

        holeMaterial.SetVector(FloorColorId, HoleFloor);
        holeMaterial.SetVector(RubbleColorId, HoleRubble);
        holeMaterial.SetVector(WallColorId, HoleWall);
        holeMaterial.SetVector(LipColorId, HoleLip);
        holeMaterial.SetVector(GlowColorId, VoidWall);
        holeMaterial.SetVector(CoreColorId, VoidThroat);
        holeMaterial.SetVector(GlintColorId, VoidGlint);
        holeMaterial.SetFloat(OpacityId, 1f);
        holeMaterial.SetFloat(CrackLengthId, CrackLength);
        holeMaterial.SetFloat(RagId, Random.Range(0.32f, 0.4f));
        holeMaterial.SetFloat(RagCountId, Random.Range(2.6f, 3.6f));
        holeMaterial.SetFloat(ThroatId, ThroatDepth);
        holeMaterial.SetFloat(WallSoftId, WallSoftness);
        holeMaterial.SetFloat(CrestAtId, CrestStart);
        holeMaterial.SetFloat(LipWidthId, NearLipWidth);
        holeMaterial.SetFloat(GrainId, 1f);
        holeMaterial.SetFloat(GrainScaleId, ReliefScale);
        holeMaterial.SetFloat(CreviceScaleId, CreviceScale);
        holeMaterial.SetFloat(VeinScaleId, VeinScale);
        holeMaterial.SetFloat(VeinId, 0.7f);
        holeMaterial.SetFloat(SeedId, Random.Range(0f, 20f));
        holeMaterial.SetFloat(ErodeId, -0.7f);
    }

    void BuildShards()
    {
        Shader shader = Shader.Find("BattlePlan/DeathShard");
        if (shader == null)
            return;

        float holeRadius = holeDiameter * 0.5f;
        float startAngle = Random.Range(0f, Mathf.PI * 2f);
        Shard[] built = new Shard[ShardCount];

        for (int i = 0; i < ShardCount; i++)
        {
            MeshRenderer renderer = CreateQuad("Shard", shader, out Material material);
            if (renderer == null)
                break;

            float angle = startAngle + i * 2.39996f + Random.Range(-0.5f, 0.5f);
            Vector3 outward = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

            float width =
                i == 0 ? 0.6f
                : i < 3 ? Random.Range(0.28f, 0.36f)
                : Random.Range(0.11f, 0.17f);
            width *= cell;

            float lip = Random.Range(0.72f, 0.96f) * holeRadius;

            float delay = i == 0 ? 0f : Random.Range(0.02f, 0.24f);

            Shard shard = new()
            {
                Transform = renderer.transform,
                Material = material,
                From = outward * lip + Vector3.up * Random.Range(0.06f, 0.26f),
                To = outward * (lip * Random.Range(0.62f, 0.86f)) + Vector3.up * (width * 0.12f),
                Width = width,
                Delay = delay,
                FallSeconds = Random.Range(0.14f, 0.26f),
                Roll = Random.Range(0f, 360f),
                RollRate = Random.Range(-300f, 300f),
            };

            material.SetVector(ShadowToneId, ShardShadow);
            material.SetVector(LitToneId, ShardLit);
            material.SetVector(GlowColorId, ShardBounce);
            material.SetFloat(GlowId, 0f);
            material.SetFloat(OpacityId, 1f);
            material.SetFloat(RadiusId, 0.8f);
            material.SetFloat(RagId, Random.Range(0.3f, 0.46f));
            material.SetFloat(RagCountId, Random.Range(2.4f, 3.8f));
            material.SetFloat(FacetsId, Random.Range(0.42f, 0.68f));
            material.SetFloat(SeedId, Random.Range(0f, 20f));
            material.SetFloat(SinkId, -0.05f);

            shard.Transform.localPosition = shard.From;
            shard.Transform.localScale = Vector3.zero;
            built[i] = shard;
        }

        shards = built;
    }

    void StepHole(float time)
    {
        if (holeMaterial == null)
            return;

        float diameter;
        float close = 0f;
        float erode;

        if (time < OpenSeconds)
        {
            diameter = holeDiameter * Mathf.Pow(time / OpenSeconds, 0.85f);
            erode = -0.7f;
        }
        else if (time < PeakSeconds)
        {
            diameter =
                holeDiameter
                * Mathf.Lerp(1f, HoldShrink, Mathf.InverseLerp(OpenSeconds, PeakSeconds, time));
            erode = -0.7f;
        }
        else
        {
            float closing = Mathf.Clamp01((time - PeakSeconds) / CloseSeconds);
            diameter = holeDiameter * HoldShrink;
            close = CloseGain * Mathf.Pow(closing, 0.85f);
            erode = Mathf.Lerp(-0.7f, 1.25f, Mathf.Pow(closing, 0.72f));
        }

        float turn = closeAngle + close * CloseSpin;
        holeMaterial.SetVector(
            CloseAxisId,
            new Vector4(Mathf.Cos(turn), Mathf.Sin(turn), 0f, 0f)
        );
        holeMaterial.SetFloat(RadiusId, Mathf.Clamp(diameter / holeQuadSize, 0f, HoleRadiusCap));
        holeMaterial.SetFloat(CloseId, close);
        holeMaterial.SetFloat(ErodeId, erode);
        holeMaterial.SetFloat(PhaseId, holePhase + time * PhaseRate);
        holeMaterial.SetFloat(GlowId, GlowAt(time));
        holeMaterial.SetFloat(FillId, FillAt(time));
        holeMaterial.SetFloat(CrackId, CrackAt(time));
        holeMaterial.SetFloat(CrackGlowId, CrackGlowAt(time));
    }

    void StepShards(float time)
    {
        if (shards == null)
            return;

        Quaternion facing =
            cameraTransform != null ? cameraTransform.rotation : Quaternion.Euler(73f, 0f, 0f);
        Vector3 forward = facing * Vector3.forward;
        float bounce = GlowAt(time);

        for (int i = 0; i < shards.Length; i++)
        {
            Shard shard = shards[i];
            if (shard == null || shard.Retired || shard.Transform == null || shard.Material == null)
                continue;

            float age = time - shard.Delay;
            if (age <= 0f)
            {
                shard.Transform.localScale = Vector3.zero;
                continue;
            }

            float sinking = Mathf.Clamp01((age - shard.FallSeconds) / ShardSinkSeconds);
            if (sinking >= 1f)
            {
                shard.Retired = true;
                shard.Transform.gameObject.SetActive(false);
                continue;
            }

            float fall = Mathf.Clamp01(age / shard.FallSeconds);
            Vector3 position = Vector3.Lerp(shard.From, shard.To, 1f - Mathf.Pow(1f - fall, 2f));
            position.y = Mathf.Lerp(shard.From.y, shard.To.y, fall * fall);
            position.y -= sinking * shard.Width * 0.9f;

            float roll = shard.Roll + shard.RollRate * Mathf.Min(age, shard.FallSeconds + 0.06f);

            shard.Transform.localPosition = position;
            shard.Transform.localRotation = Quaternion.AngleAxis(roll, forward) * facing;
            shard.Transform.localScale =
                Vector3.one * (shard.Width * Mathf.Lerp(0.72f, 1f, Mathf.Clamp01(age / 0.045f)));

            shard.Material.SetFloat(SinkId, Mathf.Lerp(-0.05f, 1.1f, sinking));
            shard.Material.SetFloat(GlowId, bounce);
            // Counter-rolled so a tumbling piece keeps its lighting direction.
            shard.Material.SetVector(LightDirId, RotatedKeyLight(roll));
        }
    }

    static float GlowAt(float time)
    {
        if (time <= 0.02f)
            return 0f;
        if (time < LightSeconds)
            return Mathf.Pow(Mathf.InverseLerp(0.02f, LightSeconds, time), 0.65f);
        if (time < PeakSeconds)
            return Mathf.Lerp(1f, HoldGlow, Mathf.InverseLerp(LightSeconds, PeakSeconds, time));

        float leaving = Mathf.InverseLerp(PeakSeconds, PeakSeconds + CloseSeconds * 0.72f, time);
        return Mathf.Lerp(HoldGlow, 0f, Mathf.Pow(leaving, 0.85f));
    }

    static float FillAt(float time)
    {
        if (time < DrainStart)
            return 1f;
        return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(DrainStart, DrainEnd, time));
    }

    static float CrackAt(float time)
    {
        if (time < 0.07f)
            return Mathf.Lerp(0.55f, 1f, Mathf.InverseLerp(0f, 0.07f, time));
        if (time < PeakSeconds)
            return 1f;
        return 1f - Mathf.InverseLerp(PeakSeconds, PeakSeconds + CloseSeconds, time);
    }

    static float CrackGlowAt(float time)
    {
        if (time < 0.05f)
            return 0.7f;
        if (time < 0.11f)
            return Mathf.Lerp(0.7f, 0.35f, Mathf.InverseLerp(0.05f, 0.11f, time));
        if (time < OpenSeconds)
            return Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(0.11f, OpenSeconds, time));
        if (time < PeakSeconds)
            return 1f;
        return Mathf.Lerp(1f, 0f, Mathf.InverseLerp(PeakSeconds, PeakSeconds + CloseSeconds * 0.8f, time));
    }

    // In the card's own uv frame, so rolling a shard does not roll its lighting.
    static Vector4 RotatedKeyLight(float rollDegrees)
    {
        float radians = -rollDegrees * Mathf.Deg2Rad;
        float cos = Mathf.Cos(radians);
        float sin = Mathf.Sin(radians);
        return new Vector4(
            KeyLight.x * cos - KeyLight.y * sin,
            KeyLight.x * sin + KeyLight.y * cos,
            0f,
            0f
        );
    }

    MeshRenderer CreateQuad(string quadName, Shader shader, out Material material)
    {
        material = null;
        Mesh mesh = SharedQuad();
        if (shader == null || mesh == null)
        {
            Debug.LogWarning($"[DeathCollapse] missing shader or quad mesh for '{quadName}'");
            return null;
        }

        GameObject quad = new(quadName);
        quad.transform.SetParent(transform, false);
        quad.AddComponent<MeshFilter>().sharedMesh = mesh;

        material = new Material(shader);

        MeshRenderer renderer = quad.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return renderer;
    }

    // Built by hand so a death never creates a collider that could answer a line-of-sight raycast.
    // Unity may unload it between scenes; the null check rebuilds it.
    static Mesh SharedQuad()
    {
        if (sharedQuad != null)
            return sharedQuad;

        sharedQuad = new Mesh { name = "DeathCollapseQuad" };
        sharedQuad.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f),
            new Vector3(0.5f, -0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f),
        };
        sharedQuad.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
        };
        sharedQuad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        // Flat bounds make billboards pop in and out of the frustum as they roll.
        sharedQuad.bounds = new Bounds(Vector3.zero, Vector3.one);
        return sharedQuad;
    }

    void OnDestroy()
    {
        if (holeMaterial != null)
            Destroy(holeMaterial);
        holeMaterial = null;

        if (shards == null)
            return;
        for (int i = 0; i < shards.Length; i++)
        {
            if (shards[i] != null && shards[i].Material != null)
                Destroy(shards[i].Material);
        }
        shards = null;
    }
}
