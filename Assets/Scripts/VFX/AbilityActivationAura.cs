using UnityEngine;
using UnityEngine.Rendering;

public sealed class AbilityActivationAura : MonoBehaviour
{
    public const float CastSeconds = 0.5f;
    // Fraction of the unheld duration at which a held aura pauses, just before the shader fades it.
    public const float HoldProgress = 0.7f;
    private const float IgniteSeconds = 0.4f;
    public const float ReleaseSeconds = 0.28f;
    private const float PreviewIntensity = 0.7f;

    private static readonly int Progress = Shader.PropertyToID("_Progress");
    private static readonly int Flow = Shader.PropertyToID("_Flow");
    private static readonly int Intensity = Shader.PropertyToID("_Intensity");
    private static Mesh mantle;
    private Material energy;
    private Transform caster;
    private float elapsed;
    private float? duration;
    private float hold;
    private float? releasedAt;
    // x: width scale, y: height scale, z: intensity.
    private Vector3 previewShape;
    private Vector3 releasedShape;
    public Transform Caster => caster;

    public static void Play(Transform caster, Color color, float seconds, float holdSeconds = 0f)
    {
        if (caster == null || seconds <= 0f)
            return;

        AbilityActivationAura aura = Create(caster, color, seconds, null);
        if (aura != null)
            aura.hold = holdSeconds;
    }

    public static AbilityActivationAura Preview(Transform caster, Color color, Transform parent) =>
        Create(caster, color, null, parent);

    private static AbilityActivationAura Create(Transform caster, Color color, float? seconds, Transform parent)
    {
        Shader shader = Resources.Load<Shader>("AbilityActivationAura");
        if (shader == null)
            return null;

        GameObject host = new("AbilityActivationAura");
        host.transform.SetParent(parent, false);
        var aura = host.AddComponent<AbilityActivationAura>();
        aura.caster = caster;
        aura.duration = seconds;
        aura.energy = new Material(shader);
        aura.energy.SetColor("_TeamColor", color);
        if (mantle == null)
            mantle = BuildMantle();
        host.AddComponent<MeshFilter>().sharedMesh = mantle;
        var renderer = host.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = aura.energy;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        host.transform.localScale = Vector3.one * GameLoop.cellSize;
        aura.Pose();
        return aura;
    }

    // Detaches from the parent so the fade outlives it.
    public void Release()
    {
        if (releasedAt.HasValue)
            return;

        if (!gameObject.activeInHierarchy)
        {
            Destroy(gameObject);
            return;
        }
        transform.SetParent(null, true);
        releasedAt = elapsed;
        releasedShape = previewShape;
    }

    private static Mesh BuildMantle()
    {
        const int sides = 48;
        const int rows = 10;
        Vector3[] vertices = new Vector3[sides * (rows + 1)];
        int[] triangles = new int[sides * rows * 6];
        int index = 0;
        for (int row = 0; row <= rows; row++)
        {
            for (int side = 0; side < sides; side++)
            {
                float angle = side * 2f * Mathf.PI / sides;
                int a = row * sides + side;
                vertices[a] = new Vector3(Mathf.Cos(angle), (float)row / rows, Mathf.Sin(angle));
                if (row == rows)
                    continue;
                int b = row * sides + (side + 1) % sides;
                triangles[index++] = a;
                triangles[index++] = a + sides;
                triangles[index++] = b;
                triangles[index++] = b;
                triangles[index++] = a + sides;
                triangles[index++] = b + sides;
            }
        }

        return new Mesh
        {
            name = "Ability aura",
            vertices = vertices,
            triangles = triangles,
            bounds = new Bounds(Vector3.up * 0.65f, Vector3.one * 1.6f),
        };
    }

    private void LateUpdate()
    {
        elapsed += Time.deltaTime;
        bool finished = duration.HasValue
            ? elapsed >= duration.Value + hold
            : releasedAt.HasValue && elapsed - releasedAt.Value >= ReleaseSeconds;
        if (finished || caster == null || !caster.gameObject.activeInHierarchy)
        {
            Destroy(gameObject);
            return;
        }
        Pose();
    }

    private void Pose()
    {
        Vector3 position = caster.position;
        transform.position = new Vector3(position.x, 0.29f, position.z);
        float progress = duration.HasValue
            ? HeldProgress()
            : 0.17f + 0.025f * Mathf.Sin(elapsed * 3f);
        energy.SetFloat(Progress, progress);
        energy.SetFloat(Flow, duration.HasValue ? elapsed : elapsed * 0.45f);
        if (!duration.HasValue)
            ShapePreview();
    }

    private float HeldProgress()
    {
        float progress = elapsed / duration.Value;
        return progress <= HoldProgress
            ? progress
            : Mathf.Max(HoldProgress, (elapsed - hold) / duration.Value);
    }

    private void ShapePreview()
    {
        if (releasedAt.HasValue)
        {
            float t = Mathf.Clamp01((elapsed - releasedAt.Value) / ReleaseSeconds);
            previewShape = new Vector3(
                Mathf.Lerp(releasedShape.x, 1.3f, t),
                Mathf.Lerp(releasedShape.y, 0f, t * t),
                Mathf.Lerp(releasedShape.z, 0f, t)
            );
        }
        else
        {
            float t = Mathf.Clamp01(elapsed / IgniteSeconds);
            float remaining = 1f - t;
            float surge = Mathf.Sin(t * Mathf.PI);
            previewShape = new Vector3(
                1f + 0.35f * remaining * remaining,
                1f - remaining * remaining * remaining + 0.3f * surge,
                PreviewIntensity * Mathf.SmoothStep(0f, 1f, t * 2f) + 0.3f * surge
            );
        }

        transform.localScale =
            GameLoop.cellSize * new Vector3(previewShape.x, previewShape.y, previewShape.x);
        energy.SetFloat(Intensity, previewShape.z);
    }

    private void OnDestroy()
    {
        if (energy != null)
            Destroy(energy);
    }
}
