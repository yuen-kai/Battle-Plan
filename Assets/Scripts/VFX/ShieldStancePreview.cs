using UnityEngine;

// Carries no collider, so line of fire, vision and dodge-alert checks never resolve against an unraised shield.
// Dropping it on a dive reads the local plan only; the opponent must not see which alerted units were answered.
public sealed class ShieldStancePreview : MonoBehaviour
{
    public const string GameObjectName = "ShieldWallPreview";

    private const float SlabAlpha = 0.34f;
    private const float FadeSeconds = 0.18f;

    private GameObject caster;
    private Renderer casterRenderer;
    private Renderer slabRenderer;
    private Material slabMaterial;
    private Color slabColor;
    private float visibility = 1f;

    // parent takes the preview when its lifetime belongs to something else; the dodge window leaves it off and tracks its telegraphs itself.
    public static GameObject Create(
        GameObject caster,
        Vector3 abilitySquare,
        Color color,
        Transform parent = null
    )
    {
        ShieldStance stance = caster != null ? caster.GetComponent<ShieldStance>() : null;
        if (
            stance == null
            || !stance.TryGetRaisedSlab(abilitySquare, out ShieldStance.RaisedSlab slab)
        )
        {
            return null;
        }

        GameObject previewObject = new(GameObjectName);
        previewObject.transform.SetParent(parent, worldPositionStays: false);
        previewObject.transform.SetPositionAndRotation(slab.Position, slab.Rotation);
        previewObject.transform.localScale = slab.Scale;
        previewObject.AddComponent<MeshFilter>().sharedMesh = slab.Mesh;
        previewObject.AddComponent<ShieldStancePreview>().Build(caster, color);
        return previewObject;
    }

    private void Build(GameObject previewCaster, Color color)
    {
        caster = previewCaster;
        casterRenderer = previewCaster.GetComponentInChildren<Renderer>(includeInactive: true);
        slabColor = color;
        slabMaterial = new Material(Shader.Find("Sprites/Default"))
        {
            name = "Shield Wall Telegraph (Runtime)",
            hideFlags = HideFlags.DontSave,
        };

        slabRenderer = gameObject.AddComponent<MeshRenderer>();
        slabRenderer.sharedMaterial = slabMaterial;
        slabRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        slabRenderer.receiveShadows = false;
        // Inherited here as well as in Update so a slab raised behind host fog never draws for the
        // frame between being built and first following the body it belongs to.
        if (casterRenderer != null)
            slabRenderer.forceRenderingOff = casterRenderer.forceRenderingOff;
        ApplyVisibility();
    }

    private void Update()
    {
        if (caster == null || casterRenderer == null)
        {
            // Fog despawns a hidden caster outright on every peer but the host, taking its own
            // renderers with it. A telegraph for a body this screen no longer has goes with it.
            Destroy(gameObject);
            return;
        }

        // The host cannot NetworkHide its own units, so fog suppresses their renderers locally
        // instead. Follow the body: a slab left drawing would show where a hidden enemy stands.
        slabRenderer.forceRenderingOff = casterRenderer.forceRenderingOff;

        float target =
            PlanMovement.Instance != null && PlanMovement.Instance.HasMovementOrderFor(caster)
                ? 0f
                : 1f;
        if (visibility == target)
            return;

        visibility = Mathf.MoveTowards(visibility, target, Time.deltaTime / FadeSeconds);
        ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        // Scales the colour's own alpha rather than replacing it: a planning preview arrives
        // already dimmed when its unit is not the one being given orders.
        slabMaterial.color = slabColor.WithAlpha(slabColor.a * SlabAlpha * visibility);
    }

    private void OnDestroy()
    {
        if (slabMaterial != null)
            Destroy(slabMaterial);
    }
}
