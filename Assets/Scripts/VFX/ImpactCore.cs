using System.Collections.Generic;
using UnityEngine;

// Purely local and visual. Call on every peer at the exact instant of impact.
public sealed class ImpactCore : MonoBehaviour
{
    private const string FlashShaderName = "BattlePlan/ImpactCoreBurst";

    // Radii in board cells.
    private const float WhiteRadiusCells = 0.96f;
    private const float BodyRadiusCells = 1.46f;
    private const float ShardBaseCells = 0.35f;
    private const float ShardTipMinCells = 1.6f;
    private const float ShardTipMaxCells = 2.05f;
    private const float WashRadiusCells = 1.95f;

    // Fraction of the wash radius.
    private const float WashSolidFraction = 0.8f;

    private const float BodyWobble = 0.1f;
    private const float WashWobble = 0.05f;

    // The caller passes roughly the hit radius in world units, and a standard hit passes this.
    private const float StandardScale = 2.6f;

    private const float FlashHeight = 0.75f;
    private const float WashHeight = 0.07f;
    private const float BoardPitchDegrees = 73f;

    private const float PeakHold = 0.105f;

    private const float LightLife = 0.185f;
    private const float TotalLife = 0.28f;

    private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
    private static readonly int MidColorId = Shader.PropertyToID("_MidColor");
    private static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
    private static readonly int MidStartId = Shader.PropertyToID("_MidStart");
    private static readonly int MidEndId = Shader.PropertyToID("_MidEnd");
    private static readonly int FadeStartId = Shader.PropertyToID("_FadeStart");
    private static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    private static readonly int ZTestModeId = Shader.PropertyToID("_ZTestMode");

    private struct Layer
    {
        public Transform Transform;
        public Material Material;
        public float Diameter;
        public float ScaleFrom;
        public float ScaleHeld;
        public float ScaleTo;

        /// <summary>Where the white plateau ends, as a fraction of the layer's radius.</summary>
        public float RampFrom;
        public float RampHeld;
        public float RampTo;
        public float RampSpan;

        public float ShapeHold;

        // Exponent on the collapse; above one the layer eases off the plateau.
        public float CollapseShape;

        public float Opacity;
        public float FadeHold;
        public float Life;
    }

    private readonly List<Layer> layers = new();
    private readonly List<Mesh> meshes = new();
    private Transform burstPivot;
    private Light popLight;
    private BlastShadow shadow;
    private float lightPeak;
    private float elapsed;

    // scale is roughly the flash radius in world units; intensity 1 is a standard hit.
    public static void Spawn(Vector3 position, Color color, float scale = 2f, float intensity = 1f)
    {
        intensity = Mathf.Max(0f, intensity);
        if (intensity < 0.01f)
            return;
        scale = Mathf.Max(0.2f, scale);

        GameObject root = new("ImpactCore");
        root.transform.position = new Vector3(position.x, 0f, position.z);
        root.AddComponent<ImpactCore>().Build(position, color, scale, intensity);
    }

    private void Build(Vector3 position, Color color, float scale, float intensity)
    {
        shadow = BlastShadow.Collect(position, scale);
        Shader flashShader = Shader.Find(FlashShaderName);
        if (flashShader == null)
        {
            Debug.LogWarning($"[ImpactCore] {FlashShaderName} not found; no flash will be drawn");
            Destroy(gameObject);
            return;
        }

        float punch = Mathf.Clamp(intensity, 0.3f, 2.2f);
        float cell = GameLoop.cellSize > 0.01f ? GameLoop.cellSize : 2.7f;
        float reach =
            Mathf.Sqrt(Mathf.Clamp(scale / StandardScale, 0.2f, 6f)) * Mathf.Pow(punch, 0.32f);
        float unit = cell * reach;

        Color.RGBToHSV(color, out float hue, out float saturation, out _);
        if (saturation < 0.15f)
            Color.RGBToHSV(AbilityJuice.Alarm, out hue, out _, out _);

        burstPivot = new GameObject("Burst").transform;
        burstPivot.SetParent(transform, false);
        burstPivot.localPosition = new Vector3(0f, Mathf.Max(FlashHeight, position.y + 0.2f), 0f);
        burstPivot.rotation = ViewRotation();

        // Seeded from the hit position rather than the clock so a re-shot capture reproduces the same shape.
        Random.State callerState = Random.state;
        Random.InitState(
            Mathf.RoundToInt(position.x * 64f) * 73856093
                ^ Mathf.RoundToInt(position.z * 64f) * 19349663
        );
        BuildWash(flashShader, hue, unit);
        BuildShards(flashShader, hue, unit);
        BuildBody(flashShader, hue, unit, punch);
        Random.state = callerState;

        BuildLight(color, unit, punch);

        // Spawn runs from a coroutine after this frame's Update, so the peak is posed here to land on the first rendered frame.
        ApplyFrame(0f);
    }

    private void BuildWash(Shader shader, float hue, float unit)
    {
        Material material = NewMaterial(
            shader,
            "Wash",
            Stop(hue, 0.72f, 1f),
            Stop(hue, 0.72f, 1f),
            Stop(hue, 0.9f, 0.85f),
            fadeStart: WashSolidFraction,
            zTest: UnityEngine.Rendering.CompareFunction.LessEqual,
            renderQueue: 3000
        );

        GameObject host = new("Wash");
        host.transform.SetParent(transform, false);
        host.transform.localPosition = new Vector3(0f, WashHeight, 0f);
        host.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        host.AddComponent<MeshFilter>().sharedMesh = BuildDiscMesh("ImpactCoreWash", WashWobble);
        ConfigureRenderer(host.AddComponent<MeshRenderer>(), material);

        layers.Add(
            new Layer
            {
                Transform = host.transform,
                Material = material,
                Diameter = WashRadiusCells * 2f * unit,
                ScaleFrom = 1f,
                ScaleHeld = 1.1f,
                ScaleTo = 1.26f,
                RampFrom = 0.05f,
                RampHeld = 0.05f,
                RampTo = 0.05f,
                RampSpan = 0.35f,
                ShapeHold = PeakHold,
                CollapseShape = 0.7f,

                Opacity = 0.8f,
                FadeHold = PeakHold,
                Life = 0.26f,
            }
        );
    }

    private void BuildShards(Shader shader, float hue, float unit)
    {
        Material material = NewMaterial(
            shader,
            "Shards",
            new Vector4(4f, 4f, 4f, 1f),
            Stop(hue, 0.55f, 1f),
            Stop(hue, 0.94f, 0.62f),
            fadeStart: 1f,
            zTest: UnityEngine.Rendering.CompareFunction.Always,
            renderQueue: 3045
        );

        GameObject host = new("Shards");
        host.transform.SetParent(burstPivot, false);
        host.AddComponent<MeshFilter>().sharedMesh = BuildShardMesh("ImpactCoreShards");
        ConfigureRenderer(host.AddComponent<MeshRenderer>(), material);

        layers.Add(
            new Layer
            {
                Transform = host.transform,
                Material = material,
                Diameter = ShardTipMaxCells * 2f * unit,
                ScaleFrom = 1f,
                ScaleHeld = 1.15f,
                ScaleTo = 1.28f,
                RampFrom = 0.62f,
                RampHeld = 0.58f,
                RampTo = 0.05f,
                RampSpan = 0.15f,
                ShapeHold = PeakHold,
                CollapseShape = 0.8f,
                Opacity = 1f,
                FadeHold = 0.115f,
                Life = 0.2f,
            }
        );
    }

    private void BuildBody(Shader shader, float hue, float unit, float punch)
    {
        Material material = NewMaterial(
            shader,
            "Body",
            new Vector4(6f, 6f, 6f, 1f),
            Stop(hue, 0.6f, 1f),
            Stop(hue, 0.62f, 0.85f),
            fadeStart: 1f,
            zTest: UnityEngine.Rendering.CompareFunction.Always,
            renderQueue: 3050
        );

        GameObject host = new("Body");
        host.transform.SetParent(burstPivot, false);
        host.AddComponent<MeshFilter>().sharedMesh = BuildDiscMesh("ImpactCoreBody", BodyWobble);
        ConfigureRenderer(host.AddComponent<MeshRenderer>(), material);

        float white = Mathf.Min(
            Mathf.Clamp(0.55f + 0.45f * punch, 0.4f, 1.15f) * WhiteRadiusCells / BodyRadiusCells,
            0.86f
        );

        layers.Add(
            new Layer
            {
                Transform = host.transform,
                Material = material,
                Diameter = BodyRadiusCells * 2f * unit,
                ScaleFrom = 1f,
                ScaleHeld = 0.96f,
                ScaleTo = 0.14f,
                RampFrom = white,
                RampHeld = white * 0.978f,
                RampTo = white * 0.955f,
                RampSpan = 0.05f,
                ShapeHold = PeakHold,
                CollapseShape = 1.35f,
                Opacity = 1f,
                FadeHold = 0.165f,
                Life = 0.205f,
            }
        );
    }

    private void BuildLight(Color abilityColor, float unit, float punch)
    {
        GameObject lightObject = new("Pop");
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.localPosition = new Vector3(0f, unit * 0.35f, 0f);

        popLight = lightObject.AddComponent<Light>();
        popLight.type = LightType.Point;
        popLight.color = Color.Lerp(abilityColor, Color.white, 0.3f);
        popLight.range = unit * 4.2f;
        popLight.shadows = LightShadows.None;
        lightPeak = 22f * punch;
        popLight.intensity = lightPeak;
    }

    private Material NewMaterial(
        Shader shader,
        string name,
        Vector4 core,
        Vector4 mid,
        Vector4 edge,
        float fadeStart,
        UnityEngine.Rendering.CompareFunction zTest,
        int renderQueue
    )
    {
        Material material = new(shader) { name = $"ImpactCore {name} (Runtime)" };
        shadow.Apply(material);
        material.SetVector(CoreColorId, core);
        material.SetVector(MidColorId, mid);
        material.SetVector(EdgeColorId, edge);
        material.SetFloat(FadeStartId, fadeStart);
        material.SetFloat(ZTestModeId, (int)zTest);
        material.renderQueue = renderQueue;
        return material;
    }

    private static void ConfigureRenderer(MeshRenderer meshRenderer, Material material)
    {
        if (meshRenderer == null)
            return;
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        meshRenderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }

    private void LateUpdate()
    {
        if (burstPivot != null)
            burstPivot.rotation = ViewRotation();

        ApplyFrame(elapsed);
        elapsed += Time.deltaTime;

        if (elapsed >= TotalLife)
            Destroy(gameObject);
    }

    private void ApplyFrame(float time)
    {
        foreach (Layer layer in layers)
        {
            if (layer.Transform == null || layer.Material == null)
                continue;

            if (time >= layer.Life)
            {
                if (layer.Transform.gameObject.activeSelf)
                    layer.Transform.gameObject.SetActive(false);
                continue;
            }

            float scale = Plateau(time, layer, layer.ScaleFrom, layer.ScaleHeld, layer.ScaleTo);
            layer.Transform.localScale = Vector3.one * (layer.Diameter * scale);

            layer.Material.SetFloat(
                OpacityId,
                layer.Opacity * Falloff(time, layer.Life, layer.FadeHold)
            );

            float rampStart = Plateau(time, layer, layer.RampFrom, layer.RampHeld, layer.RampTo);
            layer.Material.SetFloat(MidStartId, rampStart);
            layer.Material.SetFloat(MidEndId, Mathf.Min(rampStart + layer.RampSpan, 0.97f));
        }

        if (popLight != null)
            popLight.intensity = lightPeak * Falloff(time, LightLife, PeakHold);
    }

    // Drifts from `from` to `held` across the plateau, then on to `to` over the remaining life.
    private static float Plateau(float time, Layer layer, float from, float held, float to)
    {
        float hold = layer.ShapeHold;
        if (time <= hold)
            return Mathf.Lerp(from, held, Mathf.Clamp01(time / Mathf.Max(0.0001f, hold)));

        float progress = Mathf.Clamp01((time - hold) / Mathf.Max(0.0001f, layer.Life - hold));
        return Mathf.Lerp(held, to, Mathf.Pow(progress, Mathf.Max(0.05f, layer.CollapseShape)));
    }

    // Full strength for holdSeconds, then a decaying tail to zero.
    private static float Falloff(float time, float life, float holdSeconds)
    {
        if (time <= holdSeconds)
            return 1f;
        if (time >= life)
            return 0f;
        float progress = (time - holdSeconds) / Mathf.Max(0.0001f, life - holdSeconds);
        return (1f - progress) * (1f - progress);
    }

    // Returned as literal linear radiance.
    private static Vector4 Stop(float hue, float saturation, float value)
    {
        Color linear = Color.HSVToRGB(hue, saturation, value).linear;
        return new Vector4(linear.r, linear.g, linear.b, 1f);
    }

    // uv.x carries the clean normalised radius while positions take the wobble, so the ramp follows the outline. Built at radius 0.5.
    private Mesh BuildDiscMesh(string name, float wobble)
    {
        const int Segments = 96;
        float[] ringRadius = { 0.42f, 0.72f, 0.9f, 1f };
        float[] rim = BuildWobble(Segments, wobble);

        int rings = ringRadius.Length;
        Vector3[] vertices = new Vector3[1 + rings * Segments];
        Vector2[] uvs = new Vector2[vertices.Length];
        vertices[0] = Vector3.zero;
        uvs[0] = Vector2.zero;

        for (int ring = 0; ring < rings; ring++)
        {
            for (int segment = 0; segment < Segments; segment++)
            {
                float angle = segment / (float)Segments * Mathf.PI * 2f;
                Place(
                    vertices,
                    uvs,
                    1 + ring * Segments + segment,
                    angle,
                    ringRadius[ring] * rim[segment],
                    ringRadius[ring]
                );
            }
        }

        List<int> triangles = new(Segments * rings * 6);
        for (int segment = 0; segment < Segments; segment++)
        {
            int next = (segment + 1) % Segments;
            triangles.Add(0);
            triangles.Add(1 + segment);
            triangles.Add(1 + next);

            for (int ring = 0; ring < rings - 1; ring++)
            {
                int inner = 1 + ring * Segments;
                int outer = 1 + (ring + 1) * Segments;
                triangles.Add(inner + segment);
                triangles.Add(outer + segment);
                triangles.Add(inner + next);
                triangles.Add(inner + next);
                triangles.Add(outer + segment);
                triangles.Add(outer + next);
            }
        }

        return Finish(name, vertices, uvs, triangles);
    }

    // Normalised so the rim never strays further than amount off the circle.
    private static float[] BuildWobble(int segments, float amount)
    {
        float[] rim = new float[segments];
        if (amount <= 0.0001f)
        {
            for (int segment = 0; segment < segments; segment++)
                rim[segment] = 1f;
            return rim;
        }

        int slow = Random.Range(2, 4);
        int middle = Random.Range(4, 7);
        int fast = Random.Range(8, 12);
        float slowPhase = Random.Range(0f, Mathf.PI * 2f);
        float middlePhase = Random.Range(0f, Mathf.PI * 2f);
        float fastPhase = Random.Range(0f, Mathf.PI * 2f);

        for (int segment = 0; segment < segments; segment++)
        {
            float angle = segment / (float)segments * Mathf.PI * 2f;
            float shape =
                Mathf.Sin(angle * slow + slowPhase)
                + 0.55f * Mathf.Sin(angle * middle + middlePhase)
                + 0.28f * Mathf.Sin(angle * fast + fastPhase);
            rim[segment] = 1f + amount * shape / 1.83f;
        }
        return rim;
    }

    private Mesh BuildShardMesh(string name)
    {
        int count = Random.Range(5, 8);
        float baseFraction = ShardBaseCells / ShardTipMaxCells;
        float shortFraction = ShardTipMinCells / ShardTipMaxCells;

        float[] angles = new float[count];
        float[] steps = new float[count];
        float total = 0f;
        for (int shard = 0; shard < count; shard++)
        {
            steps[shard] = Random.Range(0.55f, 1.65f);
            total += steps[shard];
        }

        float walk = Random.Range(0f, Mathf.PI * 2f);
        for (int shard = 0; shard < count; shard++)
        {
            angles[shard] = walk;
            walk += steps[shard] / total * Mathf.PI * 2f;
        }

        for (int first = 0; first < count; first++)
        {
            for (int second = first + 1; second < count; second++)
            {
                float apart = Mathf.Abs(
                    Mathf.DeltaAngle(angles[first] * Mathf.Rad2Deg, angles[second] * Mathf.Rad2Deg)
                );
                if (apart > 172f)
                    angles[second] += 15f * Mathf.Deg2Rad;
            }
        }

        float[] reach = new float[count];
        reach[0] = 1f;
        reach[1] = Mathf.Lerp(shortFraction, 1f, Random.Range(0.55f, 0.72f));
        reach[2] = Mathf.Lerp(shortFraction, 1f, Random.Range(0.28f, 0.44f));
        for (int shard = 3; shard < count; shard++)
            reach[shard] = Mathf.Lerp(shortFraction, 1f, Random.Range(0f, 0.1f));

        for (int shard = count - 1; shard > 0; shard--)
        {
            int swap = Random.Range(0, shard + 1);
            (reach[shard], reach[swap]) = (reach[swap], reach[shard]);
        }

        Vector3[] vertices = new Vector3[count * 7];
        Vector2[] uvs = new Vector2[vertices.Length];
        List<int> triangles = new(count * 15);

        for (int shard = 0; shard < count; shard++)
        {
            float angle = angles[shard];
            float tip = reach[shard];
            float span = tip - baseFraction;

            float weight = Mathf.InverseLerp(shortFraction, 1f, tip);
            float leftWidth = Mathf.Lerp(0.085f, 0.24f, weight) * Random.Range(0.8f, 1.25f);
            float rightWidth = leftWidth * Random.Range(0.42f, 0.92f);
            float skew = Random.Range(-0.4f, 0.4f) * Mathf.Min(leftWidth, rightWidth);

            int first = shard * 7;
            Place(vertices, uvs, first, angle - leftWidth, baseFraction);
            Place(vertices, uvs, first + 1, angle + rightWidth, baseFraction);
            Place(vertices, uvs, first + 2, angle - leftWidth * 1.05f, baseFraction + span * 0.42f);
            Place(vertices, uvs, first + 3, angle + rightWidth * 0.8f, baseFraction + span * 0.34f);
            Place(vertices, uvs, first + 4, angle - leftWidth * 0.5f, baseFraction + span * 0.76f);
            Place(vertices, uvs, first + 5, angle + rightWidth * 0.36f, baseFraction + span * 0.68f);
            Place(vertices, uvs, first + 6, angle + skew, tip);

            AddTriangle(triangles, first, first + 1, first + 3);
            AddTriangle(triangles, first, first + 3, first + 2);
            AddTriangle(triangles, first + 2, first + 3, first + 5);
            AddTriangle(triangles, first + 2, first + 5, first + 4);
            AddTriangle(triangles, first + 4, first + 5, first + 6);
        }

        return Finish(name, vertices, uvs, triangles);
    }

    private static void AddTriangle(List<int> triangles, int a, int b, int c)
    {
        triangles.Add(a);
        triangles.Add(b);
        triangles.Add(c);
    }

    private static void Place(
        Vector3[] vertices,
        Vector2[] uvs,
        int index,
        float angle,
        float radius
    )
    {
        Place(vertices, uvs, index, angle, radius, radius);
    }

    // rampCoordinate lets a wobbled outline keep a clean colour ramp.
    private static void Place(
        Vector3[] vertices,
        Vector2[] uvs,
        int index,
        float angle,
        float radius,
        float rampCoordinate
    )
    {
        vertices[index] = new Vector3(
            Mathf.Cos(angle) * radius * 0.5f,
            Mathf.Sin(angle) * radius * 0.5f,
            0f
        );
        uvs[index] = new Vector2(rampCoordinate, 0f);
    }

    private Mesh Finish(string name, Vector3[] vertices, Vector2[] uvs, List<int> triangles)
    {
        Mesh mesh = new() { name = name };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateBounds();
        meshes.Add(mesh);
        return mesh;
    }

    private static Quaternion ViewRotation()
    {
        Camera viewCamera = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : null;
        if (viewCamera == null)
            viewCamera = Camera.main;
        return viewCamera != null
            ? viewCamera.transform.rotation
            : Quaternion.Euler(BoardPitchDegrees, 0f, 0f);
    }

    private void OnDestroy()
    {
        foreach (Layer layer in layers)
        {
            if (layer.Material != null)
                Destroy(layer.Material);
        }
        layers.Clear();

        foreach (Mesh mesh in meshes)
        {
            if (mesh != null)
                Destroy(mesh);
        }
        meshes.Clear();
    }
}
