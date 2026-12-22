using System.Collections.Generic;
using UnityEngine;

public enum AbilityPathKind
{
    None,
    Ground,
    Lob,
}

public static class AbilityTrajectory
{
    public const int LobSegments = 24;

    public static Vector3 SampleLob(Vector3 start, Vector3 end, float apexHeight, float progress)
    {
        Vector3 point = Vector3.Lerp(start, end, progress);
        point.y += apexHeight * 4f * progress * (1f - progress);
        return point;
    }

    public static bool BuildLob(Vector3 start, Vector3 end, float apexHeight, List<Vector3> points)
    {
        points.Clear();
        if (!CoversGround(start, end))
            return false;

        for (int step = 0; step <= LobSegments; step++)
            points.Add(SampleLob(start, end, apexHeight, step / (float)LobSegments));
        return true;
    }

    public static bool BuildGroundRun(Vector3 start, Vector3 end, List<Vector3> points)
    {
        points.Clear();
        if (!CoversGround(start, end))
            return false;

        points.Add(start);
        points.Add(end);
        return true;
    }

    private static bool CoversGround(Vector3 start, Vector3 end)
    {
        Vector3 travel = end - start;
        travel.y = 0f;
        return travel.sqrMagnitude > 1e-6f;
    }
}
