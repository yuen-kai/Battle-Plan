using UnityEngine;

public static class PaletteColorExtensions
{
    public static Color WithAlpha(this Color color, float alpha)
    {
        color.a = alpha;
        return color;
    }
}

// Display sRGB, mirrored by identically named tokens in TacticalToyboxTokens.uss; change both together.
public static class TeamPalette
{
    private static Color Hex(string hex) =>
        ColorUtility.TryParseHtmlString(hex, out Color parsed) ? parsed : Color.magenta;

    // ------------------------------------------------------------------ team identity

    public static readonly Color Friendly = Hex("#2F43F5");

    public static readonly Color Enemy = Hex("#F83547");

    public static readonly Color FriendlyBright = Hex("#6E7BFF");

    public static readonly Color EnemyBright = Hex("#FF6B7A");

    public static readonly Color FriendlyDeep = Hex("#0B22EB");

    public static readonly Color EnemyDeep = Hex("#ED081D");

    // ------------------------------------------------------------------ board signals

    public static readonly Color MoveRange = new(0.059f, 0.498f, 0.549f, 0.55f);

    public static readonly Color AbilityRange = new(0.541f, 0.353f, 0.039f, 0.55f);

    public static readonly Color AbilityTelegraph = new(0.541f, 0.353f, 0.039f, 1f);

    public static readonly Color AbilityBright = Hex("#F18F01");

    public static readonly Color HillUnclaimed = Hex("#E8E2D4");

    public static readonly Color RouteBlocked = Hex("#C43530");

    // ------------------------------------------------------------------ health

    public static readonly Color HealthHigh = Hex("#5CC87A");

    public static readonly Color HealthWarning = Hex("#F18F01");

    public static readonly Color HealthCritical = Hex("#BA3A2D");

    public const float HealthWarningThreshold = 0.6f;
    public const float HealthCriticalThreshold = 0.3f;

    // ------------------------------------------------------------------ HUD wash

    public static readonly Color FlashFriendly = new(0.227f, 0.373f, 0.851f, 0.16f);
    public static readonly Color FlashEnemy = new(0.769f, 0.208f, 0.188f, 0.16f);
    public static readonly Color FlashNeutral = new(0.945f, 0.561f, 0.004f, 0.14f);

    // ------------------------------------------------------------------ accessors

    // Viewer-relative: each player sees their own crew as Friendly.
    public static Color ForViewer(bool friendly) => friendly ? Friendly : Enemy;

    public static Color BrightForViewer(bool friendly) => friendly ? FriendlyBright : EnemyBright;

    // Absolute: team 0 is blue and team 1 red on both screens; only for state both players must name alike.
    public static Color ForTeamIndex(int teamIndex) => teamIndex == 0 ? Friendly : Enemy;

    public static Color ForHealthFraction(float fraction)
    {
        if (fraction <= HealthCriticalThreshold)
            return HealthCritical;
        return fraction <= HealthWarningThreshold ? HealthWarning : HealthHigh;
    }

    // Pairs with the unit-card__health-fill--* rules in GameHUD.uss.
    public static string HealthClassSuffix(float fraction)
    {
        if (fraction <= HealthCriticalThreshold)
            return "critical";
        return fraction <= HealthWarningThreshold ? "warning" : "high";
    }
}
