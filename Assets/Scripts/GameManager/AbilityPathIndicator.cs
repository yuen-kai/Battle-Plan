using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class AbilityPathIndicator : MonoBehaviour
{
    private const float PathWidthCells = 0.085f;
    private const float GroundTrackWidthCells = 0.035f;
    private const float GroundTrackAlphaScale = 0.4f;
    private const float ChevronWidthScale = 0.8f;

    private LineRenderer path;
    private LineRenderer chevronLine;
    private LineRenderer groundTrack;
    private Material material;
    private readonly Vector3[] chevron = new Vector3[3];

    public static AbilityPathIndicator Create(Transform parent, string name)
    {
        GameObject host = new(name);
        host.transform.SetParent(parent, false);
        // Line positions are world space; this rotation only lays the flat-aligned lines against the board.
        host.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));

        AbilityPathIndicator indicator = host.AddComponent<AbilityPathIndicator>();
        indicator.Initialize();
        return indicator;
    }

    private void Initialize()
    {
        material = new Material(Shader.Find("Sprites/Default"))
        {
            name = "Ability Path (Runtime)",
            // The move-range tile is transparent at queue 3000 with depth test off, so routes must queue after it.
            renderQueue = PlanPathStyle.RouteRenderQueue,
        };

        path = CreateLine("Path");
        path.widthCurve = AnimationCurve.Linear(0f, PlanPathStyle.StartWidthScale, 1f, 1f);
        path.numCornerVertices = 4;
        path.numCapVertices = 4;

        chevronLine = CreateLine("Chevron");
        chevronLine.numCornerVertices = 2;
        chevronLine.numCapVertices = 2;

        groundTrack = CreateLine("GroundTrack");

        Clear();
    }

    private LineRenderer CreateLine(string name)
    {
        GameObject host = new(name);
        host.transform.SetParent(transform, false);

        LineRenderer line = host.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.alignment = LineAlignment.TransformZ;
        line.textureMode = LineTextureMode.Stretch;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = material;
        line.positionCount = 0;
        return line;
    }

    // Ground runs are lifted onto the preview plane; lobs keep the heights they were sampled at.
    public void Show(IReadOnlyList<Vector3> sampled, AbilityPathKind kind, Color color)
    {
        Clear();
        int count = sampled?.Count ?? 0;
        if (kind == AbilityPathKind.None || count < 2)
            return;

        bool grounded = kind != AbilityPathKind.Lob;
        // A lob must face the camera or its arc collapses as the view turns.
        path.alignment = grounded ? LineAlignment.TransformZ : LineAlignment.View;
        path.startColor = path.endColor = color;
        path.widthMultiplier = PathWidthCells * GameLoop.cellSize;
        path.positionCount = count;
        for (int i = 0; i < count; i++)
            path.SetPosition(i, grounded ? OnPreviewPlane(sampled[i]) : sampled[i]);

        if (grounded)
            ShowChevron(sampled[count - 1], sampled[count - 1] - sampled[count - 2], color);
        else
            ShowGroundTrack(sampled[0], sampled[count - 1], color);
    }

    public void Reveal(float duration)
    {
        if (path.positionCount >= 2)
            StartCoroutine(TracePath(duration));
    }

    private IEnumerator TracePath(float duration)
    {
        Vector3[] points = new Vector3[path.positionCount];
        path.GetPositions(points);
        chevronLine.enabled = false;
        groundTrack.enabled = false;
        int completed = 0;
        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            float position = (points.Length - 1) * elapsed / duration;
            int segment = Mathf.Min(Mathf.FloorToInt(position), points.Length - 2);
            path.positionCount = segment + 2;
            while (completed < segment)
            {
                completed++;
                path.SetPosition(completed, points[completed]);
            }
            Vector3 tip = Vector3.Lerp(points[segment], points[segment + 1], position - segment);
            path.SetPosition(segment + 1, tip);
            yield return null;
        }

        path.positionCount = points.Length;
        path.SetPositions(points);
        chevronLine.enabled = true;
        groundTrack.enabled = true;
    }

    private void ShowChevron(Vector3 tip, Vector3 approach, Color color)
    {
        if (!PlanPathStyle.TryBuildEndChevron(OnPreviewPlane(tip), approach, chevron))
            return;

        chevronLine.startColor = chevronLine.endColor = color;
        chevronLine.widthMultiplier = PathWidthCells * GameLoop.cellSize * ChevronWidthScale;
        chevronLine.positionCount = chevron.Length;
        chevronLine.SetPositions(chevron);
    }

    private void ShowGroundTrack(Vector3 from, Vector3 to, Color color)
    {
        color.a *= GroundTrackAlphaScale;
        groundTrack.startColor = groundTrack.endColor = color;
        groundTrack.widthMultiplier = GroundTrackWidthCells * GameLoop.cellSize;
        groundTrack.positionCount = 2;
        groundTrack.SetPosition(0, OnPreviewPlane(from));
        groundTrack.SetPosition(1, OnPreviewPlane(to));
    }

    private static Vector3 OnPreviewPlane(Vector3 point)
    {
        point.y = PlanPathStyle.AbilityPathHeight;
        return point;
    }

    public void Clear()
    {
        path.positionCount = 0;
        chevronLine.positionCount = 0;
        groundTrack.positionCount = 0;
    }

    private void OnDestroy()
    {
        if (material != null)
            Destroy(material);
    }
}
