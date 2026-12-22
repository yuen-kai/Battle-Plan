using UnityEngine;

public static class AbilityJuice
{
    // Above the scene bloom threshold of 1.8.
    public static readonly Color HotCore = new(6f, 5.6f, 5.2f, 1f);

    public static readonly Color Alarm = new(1f, 0.77f, 0f, 1f);

    public static Color Hot(Color color, float intensity)
    {
        return new Color(color.r * intensity, color.g * intensity, color.b * intensity, color.a);
    }
}

public enum WindupShape
{
    Point,
    Disc,
    Line,
    Self,
}

public enum AftermathKind
{
    Scorch,
    Dust,
    Embers,
    Smoke,
}

public enum DamageTone
{
    Normal,
    Heavy,
    Critical,
}
