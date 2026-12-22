using UnityEngine;
using UnityEngine.Rendering;

public sealed class AbilityStatusRing : MonoBehaviour
{
    public const string GameObjectName = "AbilityStatusRing";
    public const string ShaderName = "BattlePlan/AbilityRing";

    // Keep the band inside the speed boost's 2.15 ring, the only other draw at this radius.
    private const float QuadSize = 2f;
    private const float Radius = 0.8f;
    private const float Thickness = 0.15f;
    private const float SlotGap = 0.085f;

    // Just above the plate so the dial wins the depth test against the puck it darkens.
    private const float GroundOffset = 0.035f;

    // Must clear the range overlay (opaque, depth-writing plane at y 0.2, highlight at 0.227), which
    // every base plate sits under; otherwise the dial is depth-rejected whenever a range is shown.
    private const float RangeOverlayClearance = 0.245f;

    private const float RechargeSlotsPerSecond = 1.6f;
    private const float ReadyBlendPerSecond = 2.5f;
    private const float FlashDecayPerSecond = 1.7f;
    private const float Settled = 0.001f;

    private static readonly Quaternion FlatRotation = Quaternion.Euler(90f, 0f, 0f);

    // Converted to linear: Material.SetColor passes raw floats and the palette is display sRGB.
    private static readonly Color ChargeColor = (
        TeamPalette.AbilityBright.linear * 1.5f
    ).WithAlpha(1f);
    private static readonly Color HeadColor = (
        Color.Lerp(TeamPalette.AbilityBright, Color.white, 0.5f).linear * 2.4f
    ).WithAlpha(1f);

    private static readonly int QuadSizeId = Shader.PropertyToID("_QuadSize");
    private static readonly int RadiusId = Shader.PropertyToID("_Radius");
    private static readonly int ThicknessId = Shader.PropertyToID("_Thickness");
    private static readonly int SlotsId = Shader.PropertyToID("_Slots");
    private static readonly int ChargeId = Shader.PropertyToID("_Charge");
    private static readonly int GapId = Shader.PropertyToID("_Gap");
    private static readonly int ChargeColorId = Shader.PropertyToID("_ChargeColor");
    private static readonly int HeadColorId = Shader.PropertyToID("_HeadColor");
    private static readonly int ReadyId = Shader.PropertyToID("_Ready");
    private static readonly int FlashId = Shader.PropertyToID("_Flash");

    private Material dialMaterial;
    private Mesh dialMesh;
    private Transform dial;
    private Renderer dialRenderer;

    private int slots = 1;
    private float targetCharge;
    private float displayedCharge;
    private float readyBlend;
    private float flash;

    public int Slots => slots;

    public float DisplayedCharge => displayedCharge;

    public bool IsReady => readyBlend >= 1f - Settled;

    // Cooldown counts down while the dial counts up, so lit slots are the complement of rounds remaining.
    public static int ChargedSlots(int remainingRounds, int configuredRounds)
    {
        int total = Mathf.Max(0, configuredRounds);
        return total - Mathf.Clamp(remainingRounds, 0, total);
    }

    // Returns null when the shader is missing.
    public static AbilityStatusRing Create(Transform unitTransform)
    {
        if (unitTransform == null)
            return null;

        Transform existing = unitTransform.Find(GameObjectName);
        if (existing != null && existing.TryGetComponent(out AbilityStatusRing existingRing))
            return existingRing;

        Shader dialShader = Shader.Find(ShaderName);
        if (dialShader == null)
        {
            Debug.LogWarning(
                $"[AbilityStatusRing] {ShaderName} shader not found; ability charge dial disabled."
            );
            return null;
        }

        // Host fog cannot NetworkHide server-owned objects, so GameLoop suppresses their renderers
        // locally; inherit that state so a dial built for a hidden unit stays hidden.
        bool forceRenderingOff = false;
        foreach (Renderer unitRenderer in unitTransform.GetComponentsInChildren<Renderer>(true))
        {
            if (unitRenderer.forceRenderingOff)
            {
                forceRenderingOff = true;
                break;
            }
        }

        GameObject ringObject = new(GameObjectName) { layer = unitTransform.gameObject.layer };
        ringObject.transform.SetParent(unitTransform, worldPositionStays: false);

        AbilityStatusRing ring = ringObject.AddComponent<AbilityStatusRing>();
        ring.Build(unitTransform, dialShader);
        ring.SetForceRenderingOff(forceRenderingOff);
        return ring;
    }

    // animate is false for state that predates this client's view (a spawn, or leaving fog).
    public void SetCharge(int remainingRounds, int configuredRounds, bool animate)
    {
        slots = Mathf.Max(1, configuredRounds);
        targetCharge = ChargedSlots(remainingRounds, configuredRounds);

        if (!animate)
        {
            displayedCharge = targetCharge;
            readyBlend = targetCharge >= slots ? 1f : 0f;
            flash = 0f;
        }

        Push();
    }

    public void SetForceRenderingOff(bool forceRenderingOff)
    {
        if (dialRenderer != null)
            dialRenderer.forceRenderingOff = forceRenderingOff;
    }

    private void LateUpdate()
    {
        // Locked to the board while the unit under it turns.
        if (dial != null)
            dial.rotation = FlatRotation;

        float step = Time.deltaTime;
        bool wasFull = displayedCharge >= slots - Settled;

        displayedCharge =
            targetCharge < displayedCharge
                ? targetCharge
                : Mathf.MoveTowards(displayedCharge, targetCharge, RechargeSlotsPerSecond * step);

        bool full = displayedCharge >= slots - Settled;
        if (full && !wasFull)
            flash = 1f;

        readyBlend = Mathf.MoveTowards(readyBlend, full ? 1f : 0f, ReadyBlendPerSecond * step);
        flash = Mathf.MoveTowards(flash, 0f, FlashDecayPerSecond * step);
        Push();
    }

    private void OnDestroy()
    {
        DestroyRuntimeObject(dialMaterial);
        DestroyRuntimeObject(dialMesh);
    }

    private void Build(Transform unitTransform, Shader dialShader)
    {
        PlaceOnBasePlate(unitTransform);

        dialMesh = CreateQuadMesh();
        dialMaterial = new Material(dialShader)
        {
            name = "Ability Charge Dial (Runtime)",
            hideFlags = HideFlags.DontSave,
        };
        dialMaterial.SetFloat(QuadSizeId, QuadSize);
        dialMaterial.SetFloat(RadiusId, Radius);
        dialMaterial.SetFloat(ThicknessId, Thickness);
        dialMaterial.SetFloat(GapId, SlotGap);
        dialMaterial.SetColor(ChargeColorId, ChargeColor);
        dialMaterial.SetColor(HeadColorId, HeadColor);

        GameObject dialObject = new("Dial") { layer = gameObject.layer };
        dialObject.transform.SetParent(transform, worldPositionStays: false);
        dialObject.transform.localScale = new Vector3(QuadSize, QuadSize, 1f);
        dial = dialObject.transform;
        dial.rotation = FlatRotation;

        MeshFilter meshFilter = dialObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = dialMesh;
        dialRenderer = dialObject.AddComponent<MeshRenderer>();
        dialRenderer.sharedMaterial = dialMaterial;
        dialRenderer.shadowCastingMode = ShadowCastingMode.Off;
        dialRenderer.receiveShadows = false;
        dialRenderer.lightProbeUsage = LightProbeUsage.Off;
        dialRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        Push();
    }

    // Cancels the unit's scale for a fixed world size and lifts the dial above the base plate and the range overlay.
    private void PlaceOnBasePlate(Transform unitTransform)
    {
        Vector3 unitScale = unitTransform.lossyScale;
        float scaleX = Mathf.Max(Mathf.Abs(unitScale.x), 0.001f);
        float scaleY = Mathf.Max(Mathf.Abs(unitScale.y), 0.001f);
        float scaleZ = Mathf.Max(Mathf.Abs(unitScale.z), 0.001f);

        float abovePlate = UnitBasePlate.ClearanceAboveOrigin(unitTransform, GroundOffset);
        float aboveOverlay = UnitBasePlate.BoardClearanceAboveOrigin(
            unitTransform,
            RangeOverlayClearance
        );

        transform.localPosition = new Vector3(
            0f,
            Mathf.Max(abovePlate, aboveOverlay) / scaleY,
            0f
        );
        transform.localRotation = Quaternion.identity;
        transform.localScale = new Vector3(1f / scaleX, 1f / scaleY, 1f / scaleZ);
    }

    private void Push()
    {
        if (dialMaterial == null)
            return;

        dialMaterial.SetFloat(SlotsId, slots);
        dialMaterial.SetFloat(ChargeId, displayedCharge);
        dialMaterial.SetFloat(ReadyId, readyBlend);
        dialMaterial.SetFloat(FlashId, flash);
    }

    private static Mesh CreateQuadMesh()
    {
        Mesh mesh = new()
        {
            name = "Ability Charge Dial Quad (Runtime)",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            },
            triangles = new[] { 0, 2, 1, 2, 3, 1 },
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void DestroyRuntimeObject(Object runtimeObject)
    {
        if (runtimeObject == null)
            return;

        if (Application.isPlaying)
            Destroy(runtimeObject);
        else
            DestroyImmediate(runtimeObject);
    }
}
