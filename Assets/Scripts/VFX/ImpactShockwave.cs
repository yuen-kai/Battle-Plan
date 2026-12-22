using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Purely local and visual. Call on each peer at the moment of impact.
public class ImpactShockwave : MonoBehaviour
{
    // Above the fog overlay tiles (y 0.05); each layer gets its own slice so transparent sorting is
    // decided by depth rather than spawn order.
    const float ClodHeight = 0.075f;
    const float CollarHeight = 0.085f;
    const float FrontHeight = 0.095f;
    const float RimHeight = 0.105f;
    const float GlowHeight = 0.112f;
    const float CoreHeight = 0.118f;

    // The front's nominal boundary is still driven to exactly maxRadius.
    const float FrontQuadPad = 1.42f;
    const float CollarQuadPad = 1.42f;
    const float ClodQuadPad = 1.34f;
    const float CoreQuadPad = 1.32f;

    const float MaxLifetime = 0.85f;

    static readonly Color DustShadow = new(0.112f, 0.101f, 0.090f);
    static readonly Color DustLit = new(0.660f, 0.632f, 0.590f);
    static readonly Color ClodShadow = new(0.126f, 0.114f, 0.102f);
    static readonly Color ClodLit = new(0.672f, 0.645f, 0.604f);

    const float KeyTintStrength = 0.55f;

    // Linear RGB, unit scaled.
    static readonly Vector4 CoolCrest = new(0.075f, 0.475f, 1f, 1f);
    static readonly Vector4 CoolCrestCore = new(0.105f, 0.600f, 1f, 1f);
    static readonly Vector4 WarmCrest = new(1f, 0.293f, 0.062f, 1f);
    static readonly Vector4 WarmCrestCore = new(1f, 0.420f, 0.115f, 1f);

    // Linear RGB, unit scaled.
    static readonly Vector4 CoreWhite = new(3.6f, 3.6f, 3.6f, 1f);
    static readonly Vector4 CoolCoreHot = new(1.05f, 2.20f, 3.00f, 1f);
    static readonly Vector4 CoolCoreRim = new(1.00f, 2.10f, 2.90f, 1f);
    static readonly Vector4 WarmCoreHot = new(3.00f, 2.15f, 1.00f, 1f);
    static readonly Vector4 WarmCoreRim = new(2.90f, 2.05f, 0.95f, 1f);

    static readonly Color CoolLight = new(0.303f, 0.719f, 1f);
    static readonly Color WarmLight = new(1f, 0.578f, 0.276f);

    // Shared by the dust and the crest so the two agree on where the front is.
    const float OutlineRag = 0.17f;
    const float MassLean = 0.29f;
    const float VentCount = 4f;
    const float VentHalfWidth = 0.038f;
    const float BoundaryCells = 7f;

    // Shared by the dust and the crest so the crest burns along the dust's lumps.
    const float LumpCycles = 26f;
    const float LumpSlope = 0.55f;
    const float LumpShare = 0.40f;
    const float WallCrest = 0f;
    const float WallFoot = 0.92f;
    const float DustAmbient = 0.012f;
    const float DustKey = 0.95f;
    const float DustKeyElevation = 0.314f;
    const float DustKeyGamma = 1f;
    const float DustSky = 0.02f;
    const float DustMicro = 0.05f;

    static readonly int DustDarkId = Shader.PropertyToID("_DustDark");
    static readonly int DustLitId = Shader.PropertyToID("_DustLit");
    static readonly int DustKeyLitId = Shader.PropertyToID("_DustKeyLit");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int RadiusId = Shader.PropertyToID("_Radius");
    static readonly int ThicknessId = Shader.PropertyToID("_Thickness");
    static readonly int InnerRagId = Shader.PropertyToID("_InnerRag");
    static readonly int OuterRagId = Shader.PropertyToID("_OuterRag");
    static readonly int ErodeId = Shader.PropertyToID("_Erode");
    static readonly int ErodeBiasId = Shader.PropertyToID("_ErodeBias");
    static readonly int ErodeDirId = Shader.PropertyToID("_ErodeDir");
    static readonly int BlastDirId = Shader.PropertyToID("_BlastDir");
    static readonly int RagId = Shader.PropertyToID("_Rag");
    static readonly int RagCountId = Shader.PropertyToID("_RagCount");
    static readonly int LeanId = Shader.PropertyToID("_Lean");
    static readonly int BiasDirId = Shader.PropertyToID("_BiasDir");
    static readonly int VentsId = Shader.PropertyToID("_Vents");
    static readonly int VentWidthId = Shader.PropertyToID("_VentWidth");
    static readonly int ErodeScaleId = Shader.PropertyToID("_ErodeScale");
    static readonly int LumpScaleId = Shader.PropertyToID("_LumpScale");
    static readonly int LumpReliefId = Shader.PropertyToID("_LumpRelief");
    static readonly int LumpShareId = Shader.PropertyToID("_LumpShare");
    static readonly int FormInId = Shader.PropertyToID("_FormIn");
    static readonly int FormOutId = Shader.PropertyToID("_FormOut");
    static readonly int DomeReliefId = Shader.PropertyToID("_DomeRelief");
    static readonly int AmbientId = Shader.PropertyToID("_Ambient");
    static readonly int KeyId = Shader.PropertyToID("_Key");
    static readonly int KeyElevId = Shader.PropertyToID("_KeyElev");
    static readonly int KeyGammaId = Shader.PropertyToID("_KeyGamma");
    static readonly int SkyId = Shader.PropertyToID("_Sky");
    static readonly int MicroId = Shader.PropertyToID("_Micro");
    static readonly int TintReachId = Shader.PropertyToID("_TintReach");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int ShapeSeedId = Shader.PropertyToID("_ShapeSeed");
    static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
    static readonly int EmberColorId = Shader.PropertyToID("_EmberColor");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int WidthId = Shader.PropertyToID("_Width");
    static readonly int RimPushId = Shader.PropertyToID("_RimPush");
    static readonly int SlabDepthId = Shader.PropertyToID("_SlabDepth");
    static readonly int SlabHoldId = Shader.PropertyToID("_SlabHold");
    static readonly int SlabCutId = Shader.PropertyToID("_SlabCut");
    static readonly int SlabSoftId = Shader.PropertyToID("_SlabSoft");
    static readonly int SlabOutId = Shader.PropertyToID("_SlabOut");
    static readonly int SlabSwingId = Shader.PropertyToID("_SlabSwing");
    static readonly int StreakId = Shader.PropertyToID("_Streak");
    static readonly int StreakCellsId = Shader.PropertyToID("_StreakCells");
    static readonly int EmberShareId = Shader.PropertyToID("_EmberShare");
    static readonly int TailInId = Shader.PropertyToID("_TailIn");
    static readonly int TailAmpId = Shader.PropertyToID("_TailAmp");
    static readonly int TailPowId = Shader.PropertyToID("_TailPow");
    static readonly int OutReachId = Shader.PropertyToID("_OutReach");
    static readonly int OutAmpId = Shader.PropertyToID("_OutAmp");
    static readonly int OutPowId = Shader.PropertyToID("_OutPow");
    static readonly int GroundAmpId = Shader.PropertyToID("_GroundAmp");
    static readonly int GroundReachId = Shader.PropertyToID("_GroundReach");
    static readonly int GroundPowId = Shader.PropertyToID("_GroundPow");
    static readonly int ReliefBiteId = Shader.PropertyToID("_ReliefBite");
    static readonly int ReliefGammaId = Shader.PropertyToID("_ReliefGamma");
    static readonly int ArcCountId = Shader.PropertyToID("_ArcCount");
    static readonly int ArcSpanId = Shader.PropertyToID("_ArcSpan");
    static readonly int ArcSeedId = Shader.PropertyToID("_ArcSeed");
    static readonly int WhiteColorId = Shader.PropertyToID("_WhiteColor");
    static readonly int HotColorId = Shader.PropertyToID("_HotColor");
    static readonly int RimColorId = Shader.PropertyToID("_RimColor");
    static readonly int PlateauId = Shader.PropertyToID("_Plateau");
    static readonly int MidId = Shader.PropertyToID("_Mid");
    static readonly int WobbleId = Shader.PropertyToID("_Wobble");
    static readonly int BiteId = Shader.PropertyToID("_Bite");
    static readonly int BiteScaleId = Shader.PropertyToID("_BiteScale");
    static readonly int InnerId = Shader.PropertyToID("_Inner");
    static readonly int ReachId = Shader.PropertyToID("_Reach");
    static readonly int FalloffId = Shader.PropertyToID("_Falloff");
    static readonly int UnevenId = Shader.PropertyToID("_Uneven");

    static Mesh sharedQuadMesh;

    struct Clod
    {
        public Transform Transform;
        public Material Material;
        public Vector3 Direction;
        public Vector2 TowardBlast;
        public float Distance;
        public float QuadSize;
        public float Delay;
        public float Lifetime;
        public float Height;
        public float Spin;
        public float SpinRate;
        public float DriftSpeed;
        public float Stretch;
        public float ErodeStart;
        public float ErodeShape;
        public float Seed;
        public float Churn;
        public float ShadeSwing;
        public float ShadePulse;
        public float ShadePhase;
        public float ShadeEnd;
    }

    readonly List<Material> ownedMaterials = new();

    Material frontMaterial;
    Material rimMaterial;
    Material collarMaterial;
    Material coreMaterial;
    Material glowMaterial;
    Clod[] clods;
    Light popLight;

    bool crestIsCool;
    Color dustKeyLit;
    Color clodKeyLit;

    float maxRadius;
    float totalLifetime;
    float dustSeed;
    float shapeSeed;
    float collarSeed;
    float arcSeed;

    // On the board's xz plane.
    Vector2 leanDirection = Vector2.right;

    float frontTravel;
    float frontLife;
    float frontQuadHalf;
    float frontBandWorld;
    float frontOpacity;

    float rimLife;
    float rimHold;
    float rimWidthWorld;

    float collarDelay;
    float collarTravel;
    float collarLife;
    float collarQuadHalf;
    float collarOuterWorld;
    float collarBandWorld;
    float collarOpacity;

    float coreRadiusWorld;
    float coreQuadHalf;
    float glowQuadHalf;
    float glowReachWorld;
    float glowPeak;
    float coreRise;
    float coreHoldStart;
    float coreHoldEnd;
    float coreLife;

    float clodOpacity;
    BlastShadow shadow;
    float lightLifetime;
    float lightPeak;

    public static void Spawn(
        Vector3 position,
        Color color,
        float maxRadius = 2.5f,
        float duration = 0.45f,
        bool withLightPop = true,
        float groundDust = 1f
    )
    {
        GameObject root = new("ImpactShockwave");
        root.transform.position = new Vector3(position.x, 0f, position.z);

        ImpactShockwave shockwave = root.AddComponent<ImpactShockwave>();
        shockwave.Build(
            color,
            Mathf.Max(0.25f, maxRadius),
            Mathf.Max(0.1f, duration),
            withLightPop,
            Mathf.Clamp01(groundDust)
        );
    }

    void Build(Color color, float radius, float life, bool withLightPop, float groundDust)
    {
        maxRadius = radius;
        // Collected before any layer is built so every quad is handed the same wedge, and the
        // thrown clods can have their travel cut short by the slab that stops them.
        shadow = BlastShadow.Collect(transform.position, radius);
        shadow.Strike();
        dustSeed = Random.Range(0f, 20f);
        shapeSeed = Random.Range(2f, 40f);
        collarSeed = Random.Range(48f, 88f);
        arcSeed = Random.Range(96f, 136f);

        float leanAngle = Random.Range(0f, Mathf.PI * 2f);
        leanDirection = new Vector2(Mathf.Cos(leanAngle), Mathf.Sin(leanAngle));

        // The caller's duration only nudges the crossing time.
        frontTravel = Mathf.Clamp(life * 0.26f, 0.105f, 0.155f);
        frontLife = frontTravel + 0.19f;
        rimHold = frontTravel + 0.05f;
        rimLife = frontTravel + 0.15f;

        collarDelay = 0.025f;
        collarTravel = frontTravel * 1.15f;
        collarLife = collarTravel + 0.2f;

        // Tied to the crossing so the flash and the mass peak together whatever the duration.
        coreRise = frontTravel * 0.39f;
        coreHoldStart = frontTravel * 0.60f;
        coreHoldEnd = frontTravel * 1.30f;
        coreLife = frontTravel * 1.86f;

        float massWeight = Mathf.InverseLerp(1.6f, 4f, maxRadius);

        frontQuadHalf = maxRadius * FrontQuadPad;
        frontBandWorld = maxRadius * Mathf.Lerp(0.22f, 0.34f, massWeight);
        frontOpacity = Mathf.Lerp(0.82f, 1f, massWeight) * groundDust;
        rimWidthWorld = Mathf.Min(0.72f, maxRadius * 0.16f);

        collarOuterWorld = maxRadius * 0.48f;
        collarQuadHalf = collarOuterWorld * CollarQuadPad;
        collarBandWorld = collarOuterWorld * 0.42f;
        collarOpacity = frontOpacity * 0.96f;

        clodOpacity = Mathf.Lerp(0.86f, 0.97f, massWeight) * groundDust;

        float cell = GameLoop.cellSize > 0.01f ? GameLoop.cellSize : 2.7f;
        coreRadiusWorld = Mathf.Min(cell * 0.66f, maxRadius * 0.4f);
        coreQuadHalf = coreRadiusWorld * CoreQuadPad;
        glowReachWorld = Mathf.Min(coreRadiusWorld * 0.6f, maxRadius * 0.34f);
        glowQuadHalf = (coreRadiusWorld + glowReachWorld) * 1.12f;
        glowPeak = Mathf.Lerp(0.85f, 1.35f, massWeight);

        crestIsCool = IsCoolHue(color);
        Color blastLight = crestIsCool ? CoolLight : WarmLight;
        dustKeyLit = LitBy(DustLit, blastLight);
        clodKeyLit = LitBy(ClodLit, blastLight);

        BuildRim();
        if (groundDust > 0.01f)
        {
            BuildFront();
            BuildCollar();
            BuildClods(massWeight, groundDust);
        }
        BuildCore();
        if (withLightPop)
            BuildLight(blastLight, massWeight);

        totalLifetime = LongestLayerLifetime();
        StartCoroutine(Animate());
    }

    float LongestLayerLifetime()
    {
        float longest = Mathf.Max(frontLife, collarDelay + collarLife);
        longest = Mathf.Max(longest, Mathf.Max(rimLife, coreLife));
        if (clods != null)
        {
            for (int i = 0; i < clods.Length; i++)
                longest = Mathf.Max(longest, clods[i].Delay + clods[i].Lifetime);
        }
        return Mathf.Min(longest + 0.03f, MaxLifetime);
    }

    void BuildFront()
    {
        MeshRenderer renderer = CreateGroundQuad(
            "DustFront",
            Shader.Find("BattlePlan/ShockwaveDust"),
            FrontHeight,
            out frontMaterial
        );
        if (renderer == null)
            return;

        renderer.transform.localScale = Vector3.one * (frontQuadHalf * 2f);

        ApplyDustSurface(frontMaterial, DustShadow, DustLit, dustKeyLit);
        ApplySilhouette(frontMaterial, shapeSeed);
        frontMaterial.SetFloat(InnerRagId, 0.42f);
        frontMaterial.SetFloat(OpacityId, frontOpacity);
    }

    void BuildRim()
    {
        MeshRenderer renderer = CreateGroundQuad(
            "BlastCrest",
            Shader.Find("BattlePlan/ShockwaveEdge"),
            RimHeight,
            out rimMaterial
        );
        if (renderer == null)
            return;

        renderer.transform.localScale = Vector3.one * (frontQuadHalf * 2f);

        rimMaterial.SetVector(GlowColorId, crestIsCool ? CoolCrest : WarmCrest);
        rimMaterial.SetVector(EmberColorId, crestIsCool ? CoolCrestCore : WarmCrestCore);
        rimMaterial.SetFloat(EmberShareId, 0.22f);
        rimMaterial.SetFloat(RimPushId, -0.30f);
        rimMaterial.SetFloat(SlabDepthId, 1.15f);
        rimMaterial.SetFloat(SlabHoldId, 0.5f);
        rimMaterial.SetFloat(SlabCutId, 0.2f);
        rimMaterial.SetFloat(SlabSoftId, 0.13f);
        rimMaterial.SetFloat(SlabOutId, 0.09f);
        rimMaterial.SetFloat(SlabSwingId, 0.16f);
        rimMaterial.SetFloat(StreakId, 0.45f);
        rimMaterial.SetFloat(StreakCellsId, 34f);
        rimMaterial.SetFloat(TailInId, 1.15f);
        rimMaterial.SetFloat(TailAmpId, 0.42f);
        rimMaterial.SetFloat(TailPowId, 1.5f);
        rimMaterial.SetFloat(OutReachId, 1.45f);
        rimMaterial.SetFloat(OutAmpId, 0.36f);
        rimMaterial.SetFloat(OutPowId, 0.85f);
        rimMaterial.SetFloat(GroundAmpId, 0.52f);
        rimMaterial.SetFloat(GroundReachId, 2f);
        rimMaterial.SetFloat(GroundPowId, 0.65f);
        rimMaterial.SetFloat(ReliefBiteId, 0.42f);
        rimMaterial.SetFloat(ReliefGammaId, 0.75f);
        rimMaterial.SetFloat(LumpScaleId, LumpCycles);
        rimMaterial.SetFloat(LumpReliefId, LumpSlope);
        rimMaterial.SetFloat(ArcCountId, Mathf.Floor(Random.Range(5f, 8f)));
        rimMaterial.SetFloat(ArcSpanId, 0.076f);
        rimMaterial.SetFloat(ArcSeedId, arcSeed);
        // Same fields the dust evaluates, so the arcs ride its boundary.
        ApplySilhouette(rimMaterial, shapeSeed);
        rimMaterial.SetFloat(IntensityId, 0f);
    }

    // Opaque rather than additive, so the written radiance survives verbatim.
    void BuildCore()
    {
        MeshRenderer glowRenderer = CreateGroundQuad(
            "CoreGlow",
            Shader.Find("BattlePlan/ShockwaveGlow"),
            GlowHeight,
            out glowMaterial
        );
        if (glowRenderer != null)
        {
            glowRenderer.transform.localScale = Vector3.one * (glowQuadHalf * 2f);
            glowRenderer.transform.localPosition = CoreOffset(GlowHeight);
            glowMaterial.SetVector(GlowColorId, crestIsCool ? CoolCrest : WarmCrest);
            glowMaterial.SetFloat(ReachId, Mathf.Clamp(glowReachWorld / glowQuadHalf, 0.02f, 1f));
            glowMaterial.SetFloat(FalloffId, 1.8f);
            glowMaterial.SetFloat(UnevenId, 0.45f);
            glowMaterial.SetFloat(RagCountId, 7f);
            glowMaterial.SetFloat(ShapeSeedId, arcSeed);
            glowMaterial.SetFloat(IntensityId, 0f);
        }

        MeshRenderer coreRenderer = CreateGroundQuad(
            "BlastCore",
            Shader.Find("BattlePlan/ShockwaveCore"),
            CoreHeight,
            out coreMaterial
        );
        if (coreRenderer == null)
            return;

        coreRenderer.transform.localScale = Vector3.one * (coreQuadHalf * 2f);
        coreRenderer.transform.localPosition = CoreOffset(CoreHeight);

        coreMaterial.SetVector(WhiteColorId, CoreWhite);
        coreMaterial.SetVector(HotColorId, crestIsCool ? CoolCoreHot : WarmCoreHot);
        coreMaterial.SetVector(RimColorId, crestIsCool ? CoolCoreRim : WarmCoreRim);
        // Where the flat white stops, as a share of the radius.
        coreMaterial.SetFloat(PlateauId, 0.30f);
        coreMaterial.SetFloat(MidId, 0.58f);
        coreMaterial.SetFloat(WobbleId, 0.16f);
        coreMaterial.SetFloat(RagCountId, Mathf.Floor(Random.Range(4f, 7f)));
        coreMaterial.SetFloat(BiteId, 0.20f);
        coreMaterial.SetFloat(BiteScaleId, LumpCycles * 0.66f);
        coreMaterial.SetFloat(SeedId, dustSeed);
        coreMaterial.SetFloat(ShapeSeedId, shapeSeed + 11.9f);
        coreMaterial.SetFloat(RadiusId, 0f);
        coreMaterial.SetFloat(OpacityId, 0f);
    }

    Vector3 CoreOffset(float height) =>
        new(-leanDirection.x * maxRadius * 0.05f, height, -leanDirection.y * maxRadius * 0.05f);

    void BuildCollar()
    {
        MeshRenderer renderer = CreateGroundQuad(
            "DustCollar",
            Shader.Find("BattlePlan/ShockwaveDust"),
            CollarHeight,
            out collarMaterial
        );
        if (renderer == null)
            return;

        renderer.transform.localScale = Vector3.one * (collarQuadHalf * 2f);
        renderer.transform.localPosition = new Vector3(
            leanDirection.x * maxRadius * 0.12f,
            CollarHeight,
            leanDirection.y * maxRadius * 0.12f
        );

        ApplyDustSurface(collarMaterial, DustShadow, DustLit, dustKeyLit);
        ApplySilhouette(collarMaterial, collarSeed);
        collarMaterial.SetFloat(InnerRagId, 0.55f);
        collarMaterial.SetFloat(FormOutId, WallFoot * 0.88f);
        collarMaterial.SetFloat(LumpScaleId, LumpCycles * 1.45f);
        collarMaterial.SetFloat(OpacityId, 0f);
    }

    void BuildClods(float massWeight, float groundDust)
    {
        Shader clodShader = Shader.Find("BattlePlan/ShockwavePuff");
        if (clodShader == null || maxRadius < 2.1f)
            return;

        int count = Mathf.RoundToInt(Mathf.Lerp(2f, 11f, massWeight) * Mathf.Clamp01(groundDust + 0.2f));
        if (count < 1)
            return;

        float sizeReference = Mathf.Min(maxRadius, 5f);
        float startAngle = Random.Range(0f, Mathf.PI * 2f);
        float leanAngle = Mathf.Atan2(leanDirection.y, leanDirection.x);
        clods = new Clod[count];

        for (int i = 0; i < count; i++)
        {
            MeshRenderer renderer = CreateQuad("DustClod", clodShader, out Material material);
            if (renderer == null)
                break;

            float angle = startAngle + i * 2.39996f + Random.Range(-0.4f, 0.4f);
            angle += (Mathf.Repeat(leanAngle - angle + Mathf.PI, Mathf.PI * 2f) - Mathf.PI) * 0.28f;
            float downwind =
                0.5f + 0.5f * (Mathf.Cos(angle) * leanDirection.x + Mathf.Sin(angle) * leanDirection.y);

            float spin = Random.Range(0f, 360f);
            float clodRadius;

            Clod clod = new()
            {
                Transform = renderer.transform,
                Material = material,
                Direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)),
                Height = ClodHeight + i * 0.0025f,
                Spin = spin,
                SpinRate = Random.Range(-22f, 22f),
                Stretch = Random.Range(0.16f, 0.42f),
                ErodeStart = Random.Range(0.16f, 0.4f),
                ErodeShape = Random.Range(0.9f, 1.9f),
                Seed = Random.Range(0f, 20f),
                Churn = Random.Range(0.35f, 1.1f),
                ShadeSwing = Random.Range(0.03f, 0.075f),
                ShadePulse = Random.Range(1.6f, 3.4f),
                ShadePhase = Random.Range(0f, Mathf.PI * 2f),
                ShadeEnd = Random.Range(0.9f, 1.1f),
            };

            if (i == 0)
            {
                clodRadius = sizeReference * 0.5f;
                clod.Distance = maxRadius * Random.Range(0.05f, 0.18f);
                clod.Delay = 0.15f;
                clod.Lifetime = 0.62f;
                clod.DriftSpeed = maxRadius * Random.Range(0.06f, 0.13f);
                clod.Stretch *= 0.45f;
            }
            else if (i < 4)
            {
                clodRadius = sizeReference * Random.Range(0.235f, 0.285f);
                clod.Distance = maxRadius * Random.Range(0.34f, 0.62f);
                clod.Delay = Random.Range(0.17f, 0.22f);
                clod.Lifetime = Random.Range(0.48f, 0.55f);
                clod.DriftSpeed = maxRadius * Random.Range(0.16f, 0.34f);
            }
            else
            {
                clodRadius = sizeReference * Random.Range(0.115f, 0.165f);
                clod.Distance = maxRadius * Random.Range(0.52f, 0.88f);
                clod.Delay = Random.Range(0.2f, 0.28f);
                clod.Lifetime = Random.Range(0.38f, 0.46f);
                clod.DriftSpeed = maxRadius * Random.Range(0.22f, 0.45f);
            }

            clod.Lifetime *= Mathf.Lerp(0.65f, 1f, massWeight) * Mathf.Lerp(0.72f, 1.2f, downwind);
            clodRadius *= Mathf.Lerp(0.74f, 1.22f, downwind);
            clod.Distance *= Mathf.Lerp(0.84f, 1.16f, downwind);
            clod.QuadSize = clodRadius * 2f * ClodQuadPad;

            // Thrown ground banks up against a raised slab's near face; drift is cut by the same share.
            float reach = shadow.Reach(clod.Direction, clod.Distance);
            if (reach < clod.Distance)
            {
                clod.DriftSpeed *= clod.Distance > 0.001f ? reach / clod.Distance : 0f;
                clod.Distance = reach;
            }

            clod.TowardBlast = clod.Distance > 0.01f
                ? new Vector2(-clod.Direction.x, -clod.Direction.z)
                : -leanDirection;

            ApplyDustSurface(material, ClodShadow, ClodLit, clodKeyLit);
            material.SetVector(BlastDirId, InQuadFrame(clod.TowardBlast, spin));
            material.SetVector(ErodeDirId, InQuadFrame(leanDirection, spin));
            material.SetFloat(ErodeBiasId, Random.Range(0.22f, 0.38f));
            material.SetFloat(RadiusId, 1f / ClodQuadPad);
            material.SetFloat(RagId, Random.Range(0.2f, 0.3f));
            material.SetFloat(RagCountId, Random.Range(3f, 6f));
            material.SetFloat(ErodeScaleId, Random.Range(12f, 22f));
            material.SetFloat(LumpScaleId, Random.Range(18f, 28f));
            material.SetFloat(DomeReliefId, Random.Range(0.62f, 0.78f));
            material.SetFloat(KeyElevId, Random.Range(0.30f, 0.40f));
            material.SetFloat(SeedId, clod.Seed);
            material.SetFloat(OpacityId, clodOpacity);

            clod.Transform.localRotation = Quaternion.Euler(90f, 0f, spin);
            clod.Transform.localPosition = clod.Direction * (clod.Distance * 0.82f) + Vector3.up * clod.Height;
            clod.Transform.localScale = Vector3.zero;
            clods[i] = clod;
        }
    }

    void BuildLight(Color blastLight, float massWeight)
    {
        GameObject lightObject = new("ImpactLight");
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.localPosition = Vector3.up * Mathf.Min(1.5f, maxRadius * 0.5f);

        popLight = lightObject.AddComponent<Light>();
        popLight.color = Color.Lerp(Color.white, blastLight, 0.62f);
        popLight.type = LightType.Point;
        popLight.range = maxRadius * 2.2f;
        popLight.shadows = LightShadows.None;

        lightPeak = Mathf.Lerp(3f, 6f, massWeight);
        lightLifetime = 0.13f;
        popLight.intensity = lightPeak;
    }

    IEnumerator Animate()
    {
        float elapsed = 0f;
        while (elapsed < totalLifetime)
        {
            FrontGeometry(elapsed, out float outerWorld, out float bandWorld);
            UpdateFront(elapsed, outerWorld, bandWorld);
            UpdateRim(elapsed, outerWorld);
            UpdateCollar(elapsed);
            UpdateCore(elapsed);
            UpdateClods(elapsed);
            UpdateLight(elapsed);

            elapsed += Time.deltaTime;
            yield return null;
        }

        Destroy(gameObject);
    }

    // In world units; the crest rides the same numbers.
    void FrontGeometry(float elapsed, out float outerWorld, out float bandWorld)
    {
        float travel = Mathf.Clamp01(elapsed / frontTravel);
        float eased = 1f - Mathf.Pow(1f - travel, 3.2f);
        float decay = Mathf.Clamp01((elapsed - frontTravel) / Mathf.Max(0.01f, frontLife - frontTravel));

        outerWorld = Mathf.Lerp(maxRadius * 0.07f, maxRadius, eased) * Mathf.Lerp(1f, 1.03f, decay);
        bandWorld =
            Mathf.Lerp(maxRadius * 0.06f, frontBandWorld, eased) * Mathf.Lerp(1f, 0.45f, decay * decay);
    }

    void UpdateFront(float elapsed, float outerWorld, float bandWorld)
    {
        if (frontMaterial == null)
            return;

        float decay = Mathf.Clamp01((elapsed - frontTravel) / Mathf.Max(0.01f, frontLife - frontTravel));

        frontMaterial.SetFloat(RadiusId, Mathf.Clamp01(outerWorld / frontQuadHalf));
        frontMaterial.SetFloat(ThicknessId, Mathf.Clamp(bandWorld / Mathf.Max(outerWorld, 0.001f), 0.02f, 0.98f));
        frontMaterial.SetFloat(ErodeId, Mathf.Lerp(-0.35f, 1.02f, Mathf.Pow(decay, 1.7f)));
        frontMaterial.SetFloat(SeedId, dustSeed + elapsed * 0.9f);
    }

    void UpdateRim(float elapsed, float outerWorld)
    {
        if (rimMaterial == null)
            return;

        float travel = Mathf.Clamp01(elapsed / frontTravel);
        float eased = 1f - Mathf.Pow(1f - travel, 3.2f);
        float fade = 1f - Mathf.Clamp01((elapsed - rimHold) / Mathf.Max(0.01f, rimLife - rimHold));

        float width = Mathf.Lerp(maxRadius * 0.06f, rimWidthWorld, eased);

        rimMaterial.SetFloat(RadiusId, Mathf.Clamp01(outerWorld / frontQuadHalf));
        rimMaterial.SetFloat(WidthId, Mathf.Clamp(width / frontQuadHalf, 0.002f, 0.5f));
        rimMaterial.SetFloat(IntensityId, Mathf.Lerp(2.7f, 3.05f, eased) * Mathf.Pow(fade, 0.9f));
        // The crest reads the dust's relief, so it has to be handed the dust's drifting seed.
        rimMaterial.SetFloat(SeedId, dustSeed + elapsed * 0.9f);
    }

    void UpdateCollar(float elapsed)
    {
        if (collarMaterial == null)
            return;

        if (elapsed < collarDelay)
        {
            collarMaterial.SetFloat(OpacityId, 0f);
            return;
        }

        float since = elapsed - collarDelay;
        float travel = Mathf.Clamp01(since / collarTravel);
        float eased = 1f - Mathf.Pow(1f - travel, 2.6f);
        float decay = Mathf.Clamp01((since - collarTravel) / Mathf.Max(0.01f, collarLife - collarTravel));

        float outerWorld = Mathf.Lerp(maxRadius * 0.05f, collarOuterWorld, eased);
        float bandWorld =
            Mathf.Lerp(maxRadius * 0.04f, collarBandWorld, eased) * Mathf.Lerp(1f, 0.5f, decay * decay);

        collarMaterial.SetFloat(OpacityId, collarOpacity);
        collarMaterial.SetFloat(RadiusId, Mathf.Clamp01(outerWorld / collarQuadHalf));
        collarMaterial.SetFloat(ThicknessId, Mathf.Clamp(bandWorld / Mathf.Max(outerWorld, 0.001f), 0.02f, 0.98f));
        collarMaterial.SetFloat(ErodeId, Mathf.Lerp(-0.35f, 1.02f, Mathf.Pow(decay, 1.5f)));
        collarMaterial.SetFloat(SeedId, dustSeed * 1.7f - elapsed * 1.1f);
    }

    void UpdateCore(float elapsed)
    {
        if (coreMaterial == null && glowMaterial == null)
            return;

        float radius;
        float envelope;
        float plateau = 0.30f;

        if (elapsed < coreRise || elapsed >= coreLife)
        {
            radius = 0f;
            envelope = 0f;
        }
        else if (elapsed < coreHoldStart)
        {
            float rise = (elapsed - coreRise) / Mathf.Max(0.001f, coreHoldStart - coreRise);
            radius = coreRadiusWorld * Mathf.Lerp(0.42f, 1f, rise);
            envelope = rise;
        }
        else if (elapsed <= coreHoldEnd)
        {
            float drift = (elapsed - coreHoldStart) / Mathf.Max(0.001f, coreHoldEnd - coreHoldStart);
            radius = coreRadiusWorld * Mathf.Lerp(1f, 1.06f, drift);
            envelope = 1f;
            plateau = Mathf.Lerp(0.30f, 0.26f, drift);
        }
        else
        {
            float gone = (elapsed - coreHoldEnd) / Mathf.Max(0.001f, coreLife - coreHoldEnd);
            radius = coreRadiusWorld * 1.06f * (1f - 0.86f * Mathf.Pow(gone, 1.3f));
            envelope = (1f - gone) * (1f - gone);
            plateau = 0.26f;
        }

        if (coreMaterial != null)
        {
            coreMaterial.SetFloat(RadiusId, Mathf.Clamp01(radius / coreQuadHalf));
            coreMaterial.SetFloat(PlateauId, plateau);
            coreMaterial.SetFloat(OpacityId, radius > 0.001f ? 1f : 0f);
        }

        if (glowMaterial != null)
        {
            glowMaterial.SetFloat(InnerId, Mathf.Clamp01(radius / glowQuadHalf));
            glowMaterial.SetFloat(IntensityId, glowPeak * envelope);
        }
    }

    void UpdateClods(float elapsed)
    {
        if (clods == null)
            return;

        for (int i = 0; i < clods.Length; i++)
        {
            Clod clod = clods[i];
            if (clod.Transform == null || clod.Material == null)
                continue;
            if (elapsed < clod.Delay)
            {
                clod.Transform.localScale = Vector3.zero;
                continue;
            }

            float since = elapsed - clod.Delay;
            float progress = Mathf.Clamp01(since / Mathf.Max(0.01f, clod.Lifetime));
            float arrive = Mathf.Clamp01(progress / 0.16f);

            float creep = Mathf.Lerp(0.82f, 1.08f, 1f - Mathf.Pow(1f - progress, 2f));
            float spin = clod.Spin + clod.SpinRate * since;
            clod.Transform.localPosition =
                clod.Direction * (clod.Distance * creep)
                + new Vector3(leanDirection.x, 0f, leanDirection.y) * (clod.DriftSpeed * since)
                + Vector3.up * clod.Height;
            clod.Transform.localRotation = Quaternion.Euler(90f, 0f, spin);

            float stretch = clod.Stretch * Mathf.Pow(progress, 0.8f);
            float size =
                clod.QuadSize
                * Mathf.Lerp(0.42f, 1f, arrive)
                * Mathf.Lerp(1f, 0.66f, Mathf.Pow(progress, 1.4f));
            clod.Transform.localScale = new Vector3(
                size * (1f + stretch),
                size * (1f - stretch * 0.7f),
                size
            );

            float settle = Mathf.InverseLerp(clod.ErodeStart, 1f, progress);
            clod.Material.SetFloat(ErodeId, Mathf.Lerp(-0.15f, 1.2f, Mathf.Pow(settle, clod.ErodeShape)));
            clod.Material.SetFloat(SeedId, clod.Seed + since * clod.Churn);
            clod.Material.SetVector(BlastDirId, InQuadFrame(clod.TowardBlast, spin));
            clod.Material.SetVector(ErodeDirId, InQuadFrame(leanDirection, spin));

            float value =
                Mathf.Lerp(1f, clod.ShadeEnd, progress)
                * (1f + clod.ShadeSwing * Mathf.Sin(since * clod.ShadePulse + clod.ShadePhase));
            clod.Material.SetVector(DustDarkId, LinearRgb(ClodShadow * value));
            clod.Material.SetVector(DustLitId, LinearRgb(ClodLit * value));
            clod.Material.SetVector(DustKeyLitId, LinearRgb(clodKeyLit * value));
        }
    }

    void UpdateLight(float elapsed)
    {
        if (popLight == null)
            return;

        float progress = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, lightLifetime));
        popLight.intensity = lightPeak * Mathf.Pow(1f - progress, 3f);
    }

    // Evaluated by both the dust and the crest.
    void ApplySilhouette(Material material, float seed)
    {
        material.SetFloat(OuterRagId, OutlineRag);
        material.SetFloat(RagCountId, BoundaryCells);
        material.SetFloat(LeanId, MassLean);
        material.SetFloat(VentsId, VentCount);
        material.SetFloat(VentWidthId, VentHalfWidth);
        material.SetFloat(ShapeSeedId, seed);
        material.SetVector(BiasDirId, new Vector4(leanDirection.x, leanDirection.y, 0f, 0f));
    }

    MeshRenderer CreateGroundQuad(string quadName, Shader shader, float height, out Material material)
    {
        MeshRenderer renderer = CreateQuad(quadName, shader, out material);
        if (renderer != null)
        {
            renderer.transform.localPosition = Vector3.up * height;
            renderer.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }
        return renderer;
    }

    MeshRenderer CreateQuad(string quadName, Shader shader, out Material material)
    {
        material = null;
        Mesh mesh = SharedQuadMesh();
        if (shader == null || mesh == null)
        {
            Debug.LogWarning($"[ImpactShockwave] missing shader or quad mesh for '{quadName}', skipping layer");
            return null;
        }

        GameObject quad = new(quadName);
        quad.transform.SetParent(transform, false);

        MeshFilter filter = quad.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;

        material = new Material(shader);
        // Every layer is centred on the blast, so one wedge serves all of them; shaders without it ignore it.
        shadow.Apply(material);
        ownedMaterials.Add(material);

        MeshRenderer renderer = quad.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return renderer;
    }

    static Mesh SharedQuadMesh()
    {
        if (sharedQuadMesh != null)
            return sharedQuadMesh;

        // Borrowed from a throwaway primitive: the built-in quad outlives the GameObject that
        // carried it, and this keeps a dozen clods from each paying for CreatePrimitive.
        // Deactivated before Destroy's end-of-frame sweep so its collider never touches the board.
        GameObject temporary = GameObject.CreatePrimitive(PrimitiveType.Quad);
        temporary.SetActive(false);
        MeshFilter filter = temporary.GetComponent<MeshFilter>();
        if (filter != null)
            sharedQuadMesh = filter.sharedMesh;
        Destroy(temporary);
        return sharedQuadMesh;
    }

    // Snaps any caller colour to one of the two hue bands that stay saturated and bright through the tonemapper.
    static bool IsCoolHue(Color color)
    {
        float peak = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
        Color ldr = peak > 1f ? new Color(color.r / peak, color.g / peak, color.b / peak) : color;

        Color.RGBToHSV(ldr, out float hue, out float saturation, out float value);
        if (saturation < 0.08f || value < 0.02f)
            return false;
        return hue >= 0.42f && hue < 0.83f;
    }

    // Luminance-matched to the untinted colour, so it changes hue but not value.
    static Color LitBy(Color albedo, Color light)
    {
        Color mixed = new(
            albedo.r * Mathf.Lerp(1f, light.r, KeyTintStrength),
            albedo.g * Mathf.Lerp(1f, light.g, KeyTintStrength),
            albedo.b * Mathf.Lerp(1f, light.b, KeyTintStrength)
        );
        float want = Luminance(albedo);
        float got = Mathf.Max(Luminance(mixed), 1e-4f);
        float scale = Mathf.Min(want / got, 1f / Mathf.Max(mixed.maxColorComponent, 1e-4f));
        return mixed * scale;
    }

    static float Luminance(Color color) => 0.2126f * color.r + 0.7152f * color.g + 0.0722f * color.b;

    void ApplyDustSurface(Material material, Color shadow, Color skyLit, Color keyLit)
    {
        material.SetVector(DustDarkId, LinearRgb(shadow));
        material.SetVector(DustLitId, LinearRgb(skyLit));
        material.SetVector(DustKeyLitId, LinearRgb(keyLit));
        material.SetFloat(LumpScaleId, LumpCycles);
        material.SetFloat(LumpReliefId, LumpSlope);
        material.SetFloat(LumpShareId, LumpShare);
        material.SetFloat(FormInId, WallCrest);
        material.SetFloat(FormOutId, WallFoot);
        material.SetFloat(AmbientId, DustAmbient);
        material.SetFloat(KeyId, DustKey);
        material.SetFloat(KeyElevId, DustKeyElevation);
        material.SetFloat(KeyGammaId, DustKeyGamma);
        material.SetFloat(SkyId, DustSky);
        material.SetFloat(MicroId, DustMicro);
        material.SetFloat(TintReachId, 1.05f);
    }

    // Vector properties skip the setter's colour conversion, so linearise here.
    static Vector4 LinearRgb(Color srgb)
    {
        Color linear = srgb.linear;
        return new Vector4(linear.r, linear.g, linear.b, 1f);
    }

    // In the quad's own uv frame, so spinning a clod does not spin its lighting.
    static Vector4 InQuadFrame(Vector2 boardDirection, float spinDegrees)
    {
        float radians = -spinDegrees * Mathf.Deg2Rad;
        float cos = Mathf.Cos(radians);
        float sin = Mathf.Sin(radians);
        return new Vector4(
            boardDirection.x * cos - boardDirection.y * sin,
            boardDirection.x * sin + boardDirection.y * cos,
            0f,
            0f
        );
    }

    void OnDestroy()
    {
        for (int i = 0; i < ownedMaterials.Count; i++)
        {
            if (ownedMaterials[i] != null)
                Destroy(ownedMaterials[i]);
        }
        ownedMaterials.Clear();
    }
}
