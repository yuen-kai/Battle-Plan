using UnityEngine;

// Additive overlay on a copy of the slab's mesh; the shield material writes no depth, so it needs no offset.
public sealed class ShieldBlockPulse : MonoBehaviour
{
    public const string ShieldChildName = "Shield";

    private const string OverlayName = "ShieldBlockWave";
    private const int Slots = 3;

    private const float TravelSeconds = 1.3f;
    private const float FadeSeconds = 0.26f;

    private const float ReachOvershoot = 1.05f;

    // An explosion reports one block from several layers and over the wire on the same frame; merge them into one wave.
    private const float MergeSeconds = 0.06f;
    private const float MergeMetres = 0.9f;

    private static readonly Color FallbackHue = new(0.34f, 0.76f, 0.94f);

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int PulseColorId = Shader.PropertyToID("_PulseColor");
    private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
    private static readonly int FaceScaleId = Shader.PropertyToID("_FaceScale");
    private static readonly int CellId = Shader.PropertyToID("_Cell");
    private static readonly int BandId = Shader.PropertyToID("_Band");
    private static readonly int WakeId = Shader.PropertyToID("_Wake");
    private static readonly int BloomReachId = Shader.PropertyToID("_BloomReach");
    private static readonly int SeedId = Shader.PropertyToID("_Seed");
    private static readonly int[] PulseIds =
    {
        Shader.PropertyToID("_Pulse0"),
        Shader.PropertyToID("_Pulse1"),
        Shader.PropertyToID("_Pulse2"),
    };

    private readonly Vector2[] contacts = new Vector2[Slots];
    private readonly float[] startedAt = new float[Slots];

    private MeshRenderer overlayRenderer;
    private Material overlayMaterial;
    private Vector2 faceScale;
    private float reach;

    public static void Play(GameObject shieldOwner, Vector3 impactPoint)
    {
        Transform shield = ResolveRaisedShield(shieldOwner);
        if (shield == null)
            return;

        if (!shield.TryGetComponent(out ShieldBlockPulse blockPulse))
            blockPulse = shield.gameObject.AddComponent<ShieldBlockPulse>();
        blockPulse.Begin(impactPoint);
    }

    public static Transform ResolveRaisedShield(GameObject shieldOwner)
    {
        if (shieldOwner == null)
            return null;

        Transform shield = shieldOwner.transform.Find(ShieldChildName);
        return shield != null && shield.gameObject.activeInHierarchy ? shield : null;
    }

    private void Awake()
    {
        for (int slot = 0; slot < Slots; slot++)
            startedAt[slot] = float.NegativeInfinity;
    }

    private void Begin(Vector3 impactPoint)
    {
        if (!isActiveAndEnabled || !EnsureOverlay())
            return;

        Vector2 contact = ToFace(impactPoint);

        // Reuse the oldest slot unless one already holds this same hit.
        int oldest = 0;
        for (int slot = 0; slot < Slots; slot++)
        {
            if (
                Time.time - startedAt[slot] <= MergeSeconds
                && (contacts[slot] - contact).sqrMagnitude <= MergeMetres * MergeMetres
            )
            {
                return;
            }
            if (startedAt[slot] < startedAt[oldest])
                oldest = slot;
        }

        contacts[oldest] = contact;
        startedAt[oldest] = Time.time;

        overlayRenderer.enabled = true;
        WriteWaves();
    }

    // World contact point to metres across the slab face from its centre, clamped onto the slab.
    private Vector2 ToFace(Vector3 impactPoint)
    {
        Vector3 local = transform.InverseTransformPoint(impactPoint);
        return new Vector2(
            Mathf.Clamp(local.x, -0.5f, 0.5f) * faceScale.x,
            Mathf.Clamp(local.y, -0.5f, 0.5f) * faceScale.y
        );
    }

    private bool EnsureOverlay()
    {
        Vector3 scale = transform.lossyScale;
        Vector2 face = new(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
        if (face.x <= 0.0001f || face.y <= 0.0001f)
            return false;

        if (overlayRenderer != null && faceScale == face)
            return true;

        if (overlayRenderer == null && !BuildOverlay())
            return false;

        faceScale = face;
        reach = Mathf.Sqrt(face.x * face.x + face.y * face.y) * ReachOvershoot;

        overlayMaterial.SetVector(FaceScaleId, new Vector4(face.x, face.y, 0f, 0f));
        overlayMaterial.SetFloat(CellId, face.y * 0.105f);
        overlayMaterial.SetFloat(BandId, face.y * 0.24f);
        overlayMaterial.SetFloat(BloomReachId, face.y * 0.13f);
        // A fraction of the crossing distance, not of the slab's height.
        overlayMaterial.SetFloat(WakeId, reach * 0.2f);
        return true;
    }

    private bool BuildOverlay()
    {
        Shader shader = Shader.Find("BattlePlan/ShieldBlockPulse");
        Mesh mesh = TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        if (shader == null || mesh == null)
        {
            Debug.LogWarning(
                $"[ShieldBlockPulse] {name} has no slab mesh or the pulse shader is missing; "
                    + "blocks will not show a wave."
            );
            return false;
        }

        overlayMaterial = new Material(shader)
        {
            name = "Shield Block Wave (Runtime)",
            hideFlags = HideFlags.DontSave,
        };

        Color hue = ShieldHue();
        overlayMaterial.SetVector(PulseColorId, (Vector4)hue.linear);
        overlayMaterial.SetVector(CoreColorId, (Vector4)Color.Lerp(hue, Color.white, 0.42f).linear);
        overlayMaterial.SetFloat(SeedId, Random.Range(0f, 40f));

        GameObject overlay = new(OverlayName);
        overlay.transform.SetParent(transform, worldPositionStays: false);
        overlay.AddComponent<MeshFilter>().sharedMesh = mesh;

        overlayRenderer = overlay.AddComponent<MeshRenderer>();
        overlayRenderer.sharedMaterial = overlayMaterial;
        overlayRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        overlayRenderer.receiveShadows = false;
        overlayRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        overlayRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        overlayRenderer.enabled = false;
        return true;
    }

    // Full value: the slab colour is authored at its seen-through alpha, and additive light has none.
    private Color ShieldHue()
    {
        Material slab = TryGetComponent(out MeshRenderer slabRenderer)
            ? slabRenderer.sharedMaterial
            : null;
        if (slab == null || !slab.HasProperty(BaseColorId))
            return FallbackHue;

        Color authored = slab.GetColor(BaseColorId);
        float peak = Mathf.Max(authored.r, Mathf.Max(authored.g, authored.b));
        return peak <= 0.01f ? FallbackHue : new Color(
            authored.r / peak,
            authored.g / peak,
            authored.b / peak
        );
    }

    private void Update()
    {
        if (overlayRenderer == null || !overlayRenderer.enabled)
            return;

        if (!WriteWaves())
            overlayRenderer.enabled = false;
    }

    // Returns false once every wave is spent.
    private bool WriteWaves()
    {
        float life = TravelSeconds + FadeSeconds;
        bool anyLive = false;

        for (int slot = 0; slot < Slots; slot++)
        {
            float age = Time.time - startedAt[slot];
            if (age < 0f || age >= life)
            {
                overlayMaterial.SetVector(PulseIds[slot], Vector4.zero);
                continue;
            }

            float front = reach * Mathf.Pow(Mathf.Clamp01(age / TravelSeconds), 0.78f);
            float envelope =
                age <= TravelSeconds
                    ? 1f
                    : 1f - Mathf.SmoothStep(0f, 1f, (age - TravelSeconds) / FadeSeconds);

            overlayMaterial.SetVector(
                PulseIds[slot],
                new Vector4(contacts[slot].x, contacts[slot].y, front, envelope)
            );
            anyLive = true;
        }

        return anyLive;
    }

    private void OnDisable()
    {
        for (int slot = 0; slot < Slots; slot++)
            startedAt[slot] = float.NegativeInfinity;
        if (overlayRenderer != null)
            overlayRenderer.enabled = false;
    }

    private void OnDestroy()
    {
        if (overlayMaterial != null)
            Destroy(overlayMaterial);
    }
}
