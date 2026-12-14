using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The look a unit's bought level adds on top of its model: a coloured trim at level 1, a shimmer
/// sweeping up the body at level 2, and rising sparkles at level 3. Purely presentation. Each body
/// renderer gets an overlay copy rather than an extra material, so hit flashes, team paint and
/// corpses never see it, and the overlays follow fog and replay hiding through their source.
/// </summary>
public sealed class UnitCosmetics : MonoBehaviour
{
    public const string RimShaderName = "BattlePlan/CosmeticRim";
    public const string SparkShaderName = "BattlePlan/CosmeticSpark";

    private readonly struct Look
    {
        public readonly string Name;
        public readonly Color Color;
        public readonly float RimPower;
        public readonly float RimIntensity;
        public readonly float PulseAmount;
        public readonly float SweepIntensity;
        public readonly bool Sparkles;

        public Look(
            string name,
            Color color,
            float rimPower,
            float rimIntensity,
            float pulseAmount,
            float sweepIntensity,
            bool sparkles
        )
        {
            Name = name;
            Color = color;
            RimPower = rimPower;
            RimIntensity = rimIntensity;
            PulseAmount = pulseAmount;
            SweepIntensity = sweepIntensity;
            Sparkles = sparkles;
        }
    }

    private static readonly Look[] Looks =
    {
        new("Steel Trim", new Color(0.659f, 0.902f, 1f), 3f, 1.1f, 0f, 0f, false),
        new("Violet Shimmer", new Color(0.725f, 0.549f, 1f), 2.6f, 1.4f, 0.25f, 1.3f, false),
        new("Gilded Aura", new Color(1f, 0.827f, 0.42f), 2.4f, 1.7f, 0.3f, 1.7f, true),
    };

    private static readonly Dictionary<int, Material> RimMaterials = new();
    private static readonly Dictionary<int, Material> SparkMaterials = new();

    private static readonly int RimColorId = Shader.PropertyToID("_RimColor");
    private static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
    private static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
    private static readonly int PulseSpeedId = Shader.PropertyToID("_PulseSpeed");
    private static readonly int PulseAmountId = Shader.PropertyToID("_PulseAmount");
    private static readonly int SweepIntensityId = Shader.PropertyToID("_SweepIntensity");
    private static readonly int SweepSpeedId = Shader.PropertyToID("_SweepSpeed");
    private static readonly int BaseYId = Shader.PropertyToID("_BaseY");
    private static readonly int HeightId = Shader.PropertyToID("_Height");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly List<(Renderer Source, Renderer Overlay)> overlays = new();
    private ParticleSystemRenderer auraRenderer;
    private GameObject aura;
    private MaterialPropertyBlock block;
    private int level;
    private float localBase;
    private float localHeight = 1f;
    private float appliedBaseY = float.NaN;
    private float appliedHeight = float.NaN;

    public int Level => level;

    public static string LookName(int level)
    {
        return level >= 1 && level <= Looks.Length ? Looks[level - 1].Name : "Standard issue";
    }

    public static Color LookColor(int level)
    {
        return level >= 1 && level <= Looks.Length ? Looks[level - 1].Color : Color.white;
    }

    public static void Apply(GameObject body, int level, bool celebrate = false)
    {
        if (body == null)
            return;
        if (!body.TryGetComponent(out UnitCosmetics cosmetics))
        {
            if (level <= 0)
                return;
            cosmetics = body.AddComponent<UnitCosmetics>();
        }
        cosmetics.SetLevel(level, celebrate);
    }

    public void SetLevel(int newLevel, bool celebrate = false)
    {
        newLevel = Mathf.Clamp(newLevel, 0, Looks.Length);
        if (newLevel != level)
        {
            Clear();
            level = newLevel;
            if (level > 0)
                Build(Looks[level - 1]);
        }
        if (celebrate && level > 0)
            Burst(level);
    }

    private void Build(Look look)
    {
        List<Transform> parts = new();
        List<Renderer> sources = new();
        HitBody.Collect(transform, parts, sources);
        if (sources.Count == 0)
            return;

        MeasureBody(sources);
        Material rim = RimMaterial(level, look);
        if (rim != null)
        {
            foreach (Renderer source in sources)
            {
                Renderer overlay = BuildOverlay(source, rim);
                if (overlay != null)
                    overlays.Add((source, overlay));
            }
        }

        if (look.Sparkles)
            BuildAura(look);
        appliedBaseY = float.NaN;
        LateUpdate();
    }

    private void MeasureBody(List<Renderer> sources)
    {
        if (!HitBody.TryBounds(sources, out Bounds bounds))
            return;
        float scale = Mathf.Max(transform.lossyScale.y, 0.0001f);
        localBase = (bounds.min.y - transform.position.y) / scale;
        localHeight = Mathf.Max(bounds.size.y / scale, 0.01f);
    }

    private static Renderer BuildOverlay(Renderer source, Material material)
    {
        GameObject holder = new("CosmeticRim") { layer = source.gameObject.layer };
        holder.transform.SetParent(source.transform, false);

        Renderer overlay;
        int subMeshes;
        if (source is SkinnedMeshRenderer skinned)
        {
            if (skinned.sharedMesh == null)
            {
                Destroy(holder);
                return null;
            }
            SkinnedMeshRenderer copy = holder.AddComponent<SkinnedMeshRenderer>();
            copy.sharedMesh = skinned.sharedMesh;
            copy.bones = skinned.bones;
            copy.rootBone = skinned.rootBone;
            copy.localBounds = skinned.localBounds;
            copy.quality = skinned.quality;
            copy.updateWhenOffscreen = skinned.updateWhenOffscreen;
            subMeshes = skinned.sharedMesh.subMeshCount;
            overlay = copy;
        }
        else
        {
            MeshFilter filter = source.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
            {
                Destroy(holder);
                return null;
            }
            holder.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            overlay = holder.AddComponent<MeshRenderer>();
            subMeshes = filter.sharedMesh.subMeshCount;
        }

        Material[] materials = new Material[Mathf.Max(1, subMeshes)];
        for (int index = 0; index < materials.Length; index++)
            materials[index] = material;
        overlay.sharedMaterials = materials;
        overlay.shadowCastingMode = ShadowCastingMode.Off;
        overlay.receiveShadows = false;
        overlay.lightProbeUsage = LightProbeUsage.Off;
        overlay.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return overlay;
    }

    private void BuildAura(Look look)
    {
        Material spark = SparkMaterial(level, look);
        if (spark == null)
            return;

        float scale = Mathf.Max(transform.lossyScale.y, 0.0001f);
        float height = localHeight * scale;
        aura = new GameObject("CosmeticAura") { layer = gameObject.layer };
        aura.transform.SetParent(transform, false);
        aura.transform.localPosition = new Vector3(0f, localBase + localHeight * 0.05f, 0f);
        aura.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem system = aura.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = true;
        main.duration = 2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.3f, 2f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(height * 0.07f, height * 0.12f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 0.25f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.maxParticles = 40;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = 9f;

        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = height * 0.32f;
        shape.radiusThickness = 0.35f;

        ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.y = new ParticleSystem.MinMaxCurve(height * 0.35f, height * 0.6f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        ParticleSystem.ColorOverLifetimeModule colour = system.colorOverLifetime;
        colour.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.2f),
                new GradientAlphaKey(0.8f, 0.6f),
                new GradientAlphaKey(0f, 1f),
            }
        );
        colour.color = fade;

        ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0f))
        );

        auraRenderer = aura.GetComponent<ParticleSystemRenderer>();
        auraRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        auraRenderer.sharedMaterial = spark;
        auraRenderer.shadowCastingMode = ShadowCastingMode.Off;
        auraRenderer.receiveShadows = false;

        system.Play();
    }

    private void Burst(int burstLevel)
    {
        Material spark = SparkMaterial(burstLevel, Looks[burstLevel - 1]);
        if (spark == null)
            return;

        float scale = Mathf.Max(transform.lossyScale.y, 0.0001f);
        float height = localHeight * scale;
        GameObject burst = new("CosmeticBurst") { layer = gameObject.layer };
        burst.transform.SetParent(transform, false);
        burst.transform.localPosition = new Vector3(0f, localBase + localHeight * 0.45f, 0f);

        ParticleSystem system = burst.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = system.main;
        main.loop = false;
        main.duration = 0.2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(height * 0.8f, height * 1.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(height * 0.08f, height * 0.16f);
        main.gravityModifier = 0.25f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.stopAction = ParticleSystemStopAction.Destroy;
        main.useUnscaledTime = true;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 28) });

        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = height * 0.2f;

        ParticleSystem.ColorOverLifetimeModule colour = system.colorOverLifetime;
        colour.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }
        );
        colour.color = fade;

        ParticleSystemRenderer burstRenderer = burst.GetComponent<ParticleSystemRenderer>();
        burstRenderer.sharedMaterial = spark;
        burstRenderer.shadowCastingMode = ShadowCastingMode.Off;
        burstRenderer.receiveShadows = false;

        system.Play();
    }

    private void LateUpdate()
    {
        if (level == 0)
            return;

        bool hidden = true;
        foreach ((Renderer source, Renderer overlay) in overlays)
        {
            if (overlay == null)
                continue;
            bool sourceHidden = source == null || !source.enabled || source.forceRenderingOff;
            overlay.forceRenderingOff = sourceHidden;
            hidden &= sourceHidden;
        }
        if (auraRenderer != null)
            auraRenderer.forceRenderingOff = hidden && overlays.Count > 0;

        float scale = Mathf.Max(transform.lossyScale.y, 0.0001f);
        float baseY = transform.position.y + localBase * scale;
        float height = localHeight * scale;
        if (Mathf.Abs(baseY - appliedBaseY) < 0.001f && Mathf.Abs(height - appliedHeight) < 0.001f)
            return;

        appliedBaseY = baseY;
        appliedHeight = height;
        block ??= new MaterialPropertyBlock();
        block.SetFloat(BaseYId, baseY);
        block.SetFloat(HeightId, height);
        foreach ((Renderer _, Renderer overlay) in overlays)
        {
            if (overlay != null)
                overlay.SetPropertyBlock(block);
        }
    }

    private void Clear()
    {
        foreach ((Renderer _, Renderer overlay) in overlays)
        {
            if (overlay != null)
                Destroy(overlay.gameObject);
        }
        overlays.Clear();
        if (aura != null)
            Destroy(aura);
        aura = null;
        auraRenderer = null;
    }

    private void OnDestroy()
    {
        Clear();
    }

    private static Material RimMaterial(int level, Look look)
    {
        if (RimMaterials.TryGetValue(level, out Material cached) && cached != null)
            return cached;
        Shader shader = Shader.Find(RimShaderName);
        if (shader == null)
            return null;

        Material material = new(shader) { name = $"CosmeticRim_L{level}" };
        material.SetColor(RimColorId, look.Color.linear.WithAlpha(1f));
        material.SetFloat(RimPowerId, look.RimPower);
        material.SetFloat(RimIntensityId, look.RimIntensity);
        material.SetFloat(PulseSpeedId, 2.4f);
        material.SetFloat(PulseAmountId, look.PulseAmount);
        material.SetFloat(SweepIntensityId, look.SweepIntensity);
        material.SetFloat(SweepSpeedId, 0.5f);
        RimMaterials[level] = material;
        return material;
    }

    private static Material SparkMaterial(int level, Look look)
    {
        if (SparkMaterials.TryGetValue(level, out Material cached) && cached != null)
            return cached;
        Shader shader = Shader.Find(SparkShaderName);
        if (shader == null)
            return null;

        Material material = new(shader) { name = $"CosmeticSpark_L{level}" };
        material.SetColor(ColorId, (look.Color.linear * 2.2f).WithAlpha(1f));
        SparkMaterials[level] = material;
        return material;
    }
}
