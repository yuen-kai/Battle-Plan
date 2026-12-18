using System.Collections.Generic;
using UnityEngine;

// Crowd matters as much as Offset: a lane change sits against the busier end of a step.
public readonly struct LanePlacement
{
    public readonly float Offset;
    public readonly int Crowd;

    public LanePlacement(float offset, int crowd)
    {
        Offset = offset;
        Crowd = Mathf.Max(1, crowd);
    }
}

public static class PlanPathStyle
{
    private static readonly Color[] SlotColors =
    {
        new(1f, 0.76f, 0.24f),
        new(0.32f, 0.80f, 1f),
        new(1f, 0.44f, 0.70f),
        new(0.52f, 0.93f, 0.44f),
        new(0.72f, 0.62f, 1f),
    };

    private const float LaneSpacingCells = 0.155f;
    private const float SelectedWidthCells = 0.11f;
    private const float UnselectedWidthCells = 0.07f;
    private const float UnselectedAlpha = 0.72f;

    // Narrower than one lane so two routes ending on the same cell get separate markers.
    private const float DestinationLengthCells = 0.115f;
    private const float DestinationHalfWidthCells = 0.065f;

    // LaneEdgeMargin keeps a lane change clear of cell centres so it never lands on a route vertex.
    private const float LaneTransitionCells = 0.22f;
    private const int LaneTransitionSteps = 6;
    private const float LaneEdgeMargin = 0.03f;

    public const int AxisX = 0;
    public const int AxisZ = 1;

    // Must clear the move-range overlay's opaque outline quad at world y=0.227.
    public const float RouteHeight = 0.35f;

    // Above the target markers (0.26) and below RouteHeight so planned routes draw over ability paths.
    public const float AbilityPathHeight = 0.3f;

    public const float StartWidthScale = 0.72f;

    // After the transparent board overlays, which sit at queue 3000 or below.
    public const int RouteRenderQueue = 3100;

    public static float LaneSpacing => LaneSpacingCells * GameLoop.cellSize;

    public static float DestinationLength => DestinationLengthCells * GameLoop.cellSize;

    public static float DestinationHalfWidth => DestinationHalfWidthCells * GameLoop.cellSize;

    public static Color GetSlotColor(int rosterSlot)
    {
        if (SlotColors.Length == 0)
            return Color.white;

        int index = ((rosterSlot % SlotColors.Length) + SlotColors.Length) % SlotColors.Length;
        return SlotColors[index];
    }

    public static Color GetRouteColor(int rosterSlot, bool selected)
    {
        Color color = GetSlotColor(rosterSlot);
        color.a = selected ? 1f : UnselectedAlpha;
        return color;
    }

    public static float GetRouteWidth(bool selected)
    {
        return (selected ? SelectedWidthCells : UnselectedWidthCells) * GameLoop.cellSize;
    }

    public static Color GetBlockedEndColor(bool selected)
    {
        return TeamPalette.RouteBlocked.WithAlpha(selected ? 1f : UnselectedAlpha);
    }

    // False when the approach has no direction to point along.
    public static bool TryBuildEndChevron(Vector3 tip, Vector3 approach, Vector3[] chevron)
    {
        if (chevron == null || chevron.Length < 3)
            return false;

        approach.y = 0f;
        if (approach.sqrMagnitude <= Mathf.Epsilon)
            return false;

        approach.Normalize();
        Vector3 halfWidth = new Vector3(approach.z, 0f, -approach.x) * DestinationHalfWidth;
        Vector3 back = tip - approach * DestinationLength;

        chevron[0] = back + halfWidth;
        chevron[1] = tip;
        chevron[2] = back - halfWidth;
        return true;
    }

    // Lanes are grouped per axis, so routes that merely cross never make room for each other.
    public static int GetAxis(Vector3 from, Vector3 to)
    {
        Vector3 direction = to - from;
        return Mathf.Abs(direction.x) >= Mathf.Abs(direction.z) ? AxisX : AxisZ;
    }

    // Lane order reverses against the reference direction so head-on routes keep to their own side.
    public static int GetDirectionSign(Vector3 from, Vector3 to)
    {
        Vector3 direction = to - from;
        return direction.x + direction.z >= 0f ? 1 : -1;
    }

    // Side a run turns off to at its end, or zero if it simply stops.
    public static int GetExitBias(IReadOnlyList<Vector3> cells, int stepIndex)
    {
        int axis = GetAxis(cells[stepIndex], cells[stepIndex + 1]);
        for (int step = stepIndex; step < cells.Count - 1; step++)
        {
            if (GetAxis(cells[step], cells[step + 1]) == axis)
                continue;

            return LateralSign(cells[step] - cells[step - 1], cells[step + 1] - cells[step]);
        }
        return 0;
    }

    // Side a run was joined from, or zero if it began there; outranks the exit side when they disagree.
    public static int GetEntryBias(IReadOnlyList<Vector3> cells, int stepIndex)
    {
        int axis = GetAxis(cells[stepIndex], cells[stepIndex + 1]);
        for (int step = stepIndex; step > 0; step--)
        {
            if (GetAxis(cells[step - 1], cells[step]) == axis)
                continue;

            // Negated: the side it came from is opposite its approach.
            return -LateralSign(cells[step + 1] - cells[step], cells[step] - cells[step - 1]);
        }
        return 0;
    }

    // The perpendicular is always right-hand of travel, so lane side survives a turn; this keeps routes
    // rounding the same corner in the order they already held.
    public static int GetPreviousEntryBias(IReadOnlyList<Vector3> cells, int stepIndex)
    {
        int start = GetRunStartIndex(cells, stepIndex);
        return start > 0 ? GetEntryBias(cells, start - 1) : 0;
    }

    public static int GetRunStartIndex(IReadOnlyList<Vector3> cells, int stepIndex)
    {
        int axis = GetAxis(cells[stepIndex], cells[stepIndex + 1]);
        int start = stepIndex;
        while (start > 0 && GetAxis(cells[start - 1], cells[start]) == axis)
            start--;
        return start;
    }

    // Negative when the turn pushes the corner back into the turning cell, letting opposite runs overlap.
    public static float GetRunStartShift(
        IReadOnlyList<Vector3> cells,
        int stepIndex,
        float incomingOffset
    )
    {
        if (stepIndex <= 0 || stepIndex >= cells.Count - 1)
            return 0f;

        Vector3 incomingPerpendicular = Perpendicular(cells[stepIndex - 1], cells[stepIndex]);
        Vector3 travel = (cells[stepIndex + 1] - cells[stepIndex]).normalized;
        return Vector3.Dot(incomingPerpendicular, travel) * incomingOffset;
    }

    // Positive when the turn carries the run past its turning cell.
    public static float GetRunEndShift(
        IReadOnlyList<Vector3> cells,
        int cellIndex,
        float outgoingOffset
    )
    {
        if (cellIndex <= 0 || cellIndex >= cells.Count - 1)
            return 0f;

        Vector3 outgoingPerpendicular = Perpendicular(cells[cellIndex], cells[cellIndex + 1]);
        Vector3 travel = (cells[cellIndex] - cells[cellIndex - 1]).normalized;
        return Vector3.Dot(outgoingPerpendicular, travel) * outgoingOffset;
    }

    public static int GetRunEndIndex(IReadOnlyList<Vector3> cells, int stepIndex)
    {
        int axis = GetAxis(cells[stepIndex], cells[stepIndex + 1]);
        int end = stepIndex + 1;
        while (end < cells.Count - 1 && GetAxis(cells[end], cells[end + 1]) == axis)
            end++;
        return end;
    }

    // Routes that joined further upstream sort first and take the far lane, so late joiners need not cut across.
    public static float GetRunEntryProgress(IReadOnlyList<Vector3> cells, int stepIndex)
    {
        Vector3 travel = (cells[stepIndex + 1] - cells[stepIndex]).normalized;
        return Vector3.Dot(cells[GetRunStartIndex(cells, stepIndex)], travel);
    }

    private static int LateralSign(Vector3 runDirection, Vector3 otherDirection)
    {
        Vector3 perpendicular = new(runDirection.z, 0f, -runDirection.x);
        float side = Vector3.Dot(otherDirection, perpendicular);
        if (Mathf.Abs(side) <= Mathf.Epsilon)
            return 0;
        return side > 0f ? 1 : -1;
    }

    // vertexIndices receives each original route point's index in results, since lane changes add points.
    public static void BuildLanePolyline(
        IReadOnlyList<Vector3> route,
        IReadOnlyList<LanePlacement> arrival,
        IReadOnlyList<LanePlacement> departure,
        float height,
        List<Vector3> results,
        List<int> vertexIndices = null
    )
    {
        results.Clear();
        vertexIndices?.Clear();
        if (route == null || route.Count < 2)
            return;

        for (int i = 0; i < route.Count; i++)
        {
            vertexIndices?.Add(results.Count);
            results.Add(Flatten(GetVertexPoint(route, arrival, departure, i), height));

            if (i >= route.Count - 1)
                continue;

            // Both ends of a step share that step's axis, so their lanes are directly comparable.
            LanePlacement leaving = GetPlacement(departure, i);
            LanePlacement arriving = GetPlacement(arrival, i + 1);
            if (!Mathf.Approximately(leaving.Offset, arriving.Offset))
                AppendLaneChange(route[i], route[i + 1], leaving, arriving, height, results);
        }
    }

    private static Vector3 GetVertexPoint(
        IReadOnlyList<Vector3> route,
        IReadOnlyList<LanePlacement> arrival,
        IReadOnlyList<LanePlacement> departure,
        int index
    )
    {
        Vector3 incoming =
            index > 0 ? Perpendicular(route[index - 1], route[index]) : Vector3.zero;
        Vector3 outgoing =
            index < route.Count - 1 ? Perpendicular(route[index], route[index + 1]) : Vector3.zero;

        if (index == 0)
            return route[index] + outgoing * GetPlacement(departure, index).Offset;
        if (index == route.Count - 1)
            return route[index] + incoming * GetPlacement(arrival, index).Offset;

        // Straight through: lane changes are handled by the S on a neighbouring step.
        if (Vector3.Dot(incoming, outgoing) > 0.99f)
            return route[index] + outgoing * GetPlacement(departure, index).Offset;

        // Satisfying both perpendicular lane offsets lands exactly on the correct mitre.
        return route[index]
            + incoming * GetPlacement(arrival, index).Offset
            + outgoing * GetPlacement(departure, index).Offset;
    }

    private static void AppendLaneChange(
        Vector3 from,
        Vector3 to,
        LanePlacement fromLane,
        LanePlacement toLane,
        float height,
        List<Vector3> results
    )
    {
        Vector3 perpendicular = Perpendicular(from, to);
        float length = Vector3.Distance(from, to);
        if (perpendicular == Vector3.zero || length <= Mathf.Epsilon)
            return;

        float span = Mathf.Min(
            1f - 2f * LaneEdgeMargin,
            LaneTransitionCells * GameLoop.cellSize / length
        );

        // Hold the swap against the busier end of the step, where the route forcing it joins or leaves.
        float start;
        if (toLane.Crowd > fromLane.Crowd)
            start = 1f - LaneEdgeMargin - span;
        else if (fromLane.Crowd > toLane.Crowd)
            start = LaneEdgeMargin;
        else if (Mathf.Abs(toLane.Offset) > Mathf.Abs(fromLane.Offset) + 1e-4f)
            start = 1f - LaneEdgeMargin - span;
        else if (Mathf.Abs(fromLane.Offset) > Mathf.Abs(toLane.Offset) + 1e-4f)
            start = LaneEdgeMargin;
        else
            start = 0.5f - span * 0.5f;

        for (int step = 0; step <= LaneTransitionSteps; step++)
        {
            float blend = step / (float)LaneTransitionSteps;
            float distance = Mathf.Lerp(start, start + span, blend);
            float offset = Mathf.SmoothStep(fromLane.Offset, toLane.Offset, blend);
            results.Add(Flatten(Vector3.Lerp(from, to, distance) + perpendicular * offset, height));
        }
    }

    private static LanePlacement GetPlacement(IReadOnlyList<LanePlacement> lanes, int index)
    {
        return lanes != null && index < lanes.Count ? lanes[index] : new LanePlacement(0f, 1);
    }

    private static Vector3 Flatten(Vector3 point, float height)
    {
        point.y = height;
        return point;
    }

    public static Vector3 GetPerpendicular(Vector3 from, Vector3 to) => Perpendicular(from, to);

    // Relative to travel so routes turning the same corner keep their sides; GetDirectionSign handles head-on.
    private static Vector3 Perpendicular(Vector3 from, Vector3 to)
    {
        Vector3 direction = to - from;
        direction.y = 0f;
        if (direction.sqrMagnitude <= Mathf.Epsilon)
            return Vector3.zero;

        direction.Normalize();
        return new Vector3(direction.z, 0f, -direction.x);
    }
}
