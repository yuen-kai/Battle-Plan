using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// The looping diagram on a tutorial lesson card. Each lesson is shown happening on a strip of
/// board, so the caption under it only has to name what was just seen.
/// </summary>
public sealed class TutorialLessonFigure
{
    public enum Kind
    {
        None,
        AutoFire,
        ForcedDodge,
        FullCrews,
    }

    private const int Columns = 9;
    private const int Rows = 3;
    private const float FadeSeconds = 0.25f;

    private static readonly Color Ink = new(0.122f, 0.157f, 0.18f, 1f);
    private static readonly Color Deck = new(0.86f, 0.9f, 0.91f, 1f);

    private readonly VisualElement stage;
    private readonly IVisualElementScheduledItem ticker;
    private Kind kind;
    private float startedAt;

    public TutorialLessonFigure(VisualElement stage)
    {
        this.stage = stage;
        if (stage == null)
            return;

        stage.generateVisualContent += Paint;
        ticker = stage.schedule.Execute(stage.MarkDirtyRepaint).Every(0);
        Show(Kind.None);
    }

    public Kind Current => kind;

    public void Show(Kind next)
    {
        if (stage == null)
            return;

        if (next != kind)
            startedAt = Time.realtimeSinceStartup;
        kind = next;
        stage.EnableInClassList("hidden", next == Kind.None);
        if (next == Kind.None)
            ticker.Pause();
        else
            ticker.Resume();
    }

    public void Dispose()
    {
        if (stage == null)
            return;

        ticker.Pause();
        stage.generateVisualContent -= Paint;
    }

    private void Paint(MeshGenerationContext context)
    {
        if (kind == Kind.None)
            return;

        Rect rect = stage.contentRect;
        float cell = Mathf.Min(rect.width / Columns, rect.height / Rows);
        if (cell <= 0f)
            return;

        Board board = new(rect, cell);
        Painter2D painter = context.painter2D;
        painter.lineJoin = LineJoin.Round;
        painter.lineCap = LineCap.Round;
        PaintGrid(painter, board);

        float elapsed = Time.realtimeSinceStartup - startedAt;
        switch (kind)
        {
            case Kind.AutoFire:
                PaintAutoFire(painter, board, elapsed % 3f, 3f);
                break;
            case Kind.ForcedDodge:
                PaintForcedDodge(painter, board, elapsed % 2.8f, 2.8f);
                break;
            case Kind.FullCrews:
                PaintFullCrews(painter, board, elapsed);
                break;
        }
    }

    /// <summary>Walks up, stops, and opens fire with nobody telling it to.</summary>
    private static void PaintAutoFire(Painter2D painter, Board board, float u, float cycle)
    {
        float alpha = LoopFade(u, cycle);
        Vector2 start = board.Cell(1, 1);
        Vector2 stop = board.Cell(4, 1);
        Vector2 enemy = board.Cell(7, 1);
        float walk = EaseInOut(u / 1f);
        Vector2 friendly = Vector2.Lerp(start, stop, walk);

        for (int column = 2; column <= 4; column++)
        {
            Vector2 dot = board.Cell(column, 1);
            bool passed = walk >= (column - 1f) / 3f;
            PaintDot(painter, dot, board.Size * 0.08f, TeamPalette.Friendly.WithAlpha((passed ? 0.25f : 0.6f) * alpha));
        }

        bool hit = false;
        for (int shot = 0; shot < 3; shot++)
        {
            float age = u - 1.25f - shot * 0.28f;
            if (age < 0f)
                continue;
            if (age >= 0.3f)
            {
                hit |= age < 0.45f;
                continue;
            }

            float s = age / 0.3f;
            Vector2 head = Vector2.Lerp(stop, enemy, s);
            Vector2 tail = Vector2.Lerp(stop, enemy, Mathf.Max(0f, s - 0.18f));
            painter.strokeColor = TeamPalette.FriendlyBright.WithAlpha(alpha);
            painter.lineWidth = 3f;
            painter.BeginPath();
            painter.MoveTo(tail);
            painter.LineTo(head);
            painter.Stroke();
        }

        PaintUnit(painter, board, enemy, TeamPalette.Enemy, alpha, hit ? 1f : 0f);
        PaintUnit(painter, board, friendly, TeamPalette.Friendly, alpha, 0f);
    }

    /// <summary>The throw goes up, the target sees it coming and hops clear before it lands.</summary>
    private static void PaintForcedDodge(Painter2D painter, Board board, float u, float cycle)
    {
        float alpha = LoopFade(u, cycle);
        Vector2 thrower = board.Cell(1, 1);
        Vector2 aim = board.Cell(7, 1);
        Vector2 safe = board.Cell(8, 0);
        float radius = board.Size * 0.95f;

        float landAt = 0.75f;
        float blast = u < landAt ? 0f : Mathf.Clamp01((u - landAt) / 0.5f);
        painter.fillColor = TeamPalette.AbilityBright.WithAlpha((u < landAt ? 0.14f : 0.32f * (1f - blast) + 0.08f) * alpha);
        painter.strokeColor = TeamPalette.AbilityBright.WithAlpha(0.8f * alpha);
        painter.lineWidth = 2f;
        painter.BeginPath();
        painter.Arc(aim, radius * (u < landAt ? 1f : 1f + 0.12f * Mathf.Sin(blast * Mathf.PI)), Angle.Degrees(0f), Angle.Degrees(360f));
        painter.Fill();
        painter.Stroke();

        float hop = Mathf.Clamp01((u - 0.3f) / 0.32f);
        Vector2 enemy = Vector2.Lerp(aim, safe, EaseInOut(hop)) + Vector2.down * Mathf.Sin(hop * Mathf.PI) * board.Size * 0.45f;
        if (hop > 0f)
        {
            Vector2 direction = (safe - aim).normalized;
            Vector2 side = new(-direction.y, direction.x);
            Vector2 tip = aim + (safe - aim) * 0.62f;
            painter.strokeColor = Ink.WithAlpha(0.55f * alpha * Mathf.Clamp01(hop * 2f));
            painter.lineWidth = 2f;
            painter.BeginPath();
            painter.MoveTo(aim + direction * board.Size * 0.4f);
            painter.LineTo(tip);
            painter.MoveTo(tip - direction * 6f + side * 5f);
            painter.LineTo(tip);
            painter.LineTo(tip - direction * 6f - side * 5f);
            painter.Stroke();
        }

        if (u < landAt)
        {
            float s = u / landAt;
            Vector2 shell = Vector2.Lerp(thrower, aim, s) + Vector2.down * Mathf.Sin(s * Mathf.PI) * board.Size * 1.3f;
            PaintDot(painter, shell, board.Size * 0.14f, TeamPalette.AbilityBright.WithAlpha(alpha));
        }

        PaintUnit(painter, board, enemy, TeamPalette.Enemy, alpha, 0f);
        PaintUnit(painter, board, thrower, TeamPalette.Friendly, alpha, 0f);
    }

    /// <summary>Both full crews squared up, so the student sees the size of what they are about to command.</summary>
    private static void PaintFullCrews(Painter2D painter, Board board, float elapsed)
    {
        int crew = RosterRules.UnitsPerPlayer;
        float height = board.Size * Rows;
        float spacing = height / crew;
        float sizeScale = Mathf.Min(1f, spacing * 0.42f / (board.Size * 0.34f));
        for (int i = 0; i < crew; i++)
        {
            float y = board.Origin.y + spacing * (i + 0.5f);
            float bob = Mathf.Sin(elapsed * 3f + i * 0.9f) * board.Size * 0.05f;
            float stagger = (i % 2) * board.Size * 0.6f;
            PaintUnit(painter, board, new Vector2(board.Cell(1, 0).x + stagger, y + bob), TeamPalette.Friendly, 1f, 0f, sizeScale);
            PaintUnit(painter, board, new Vector2(board.Cell(7, 0).x - stagger, y - bob), TeamPalette.Enemy, 1f, 0f, sizeScale);
        }
    }

    /// <summary>
    /// The strip is laid on its own patch of deck so it reads as the board whatever the card
    /// behind it is painted, light theme or dark.
    /// </summary>
    private static void PaintGrid(Painter2D painter, Board board)
    {
        Vector2 far = board.Origin + new Vector2(Columns, Rows) * board.Size;
        painter.fillColor = Deck;
        painter.BeginPath();
        painter.MoveTo(board.Origin);
        painter.LineTo(new Vector2(far.x, board.Origin.y));
        painter.LineTo(far);
        painter.LineTo(new Vector2(board.Origin.x, far.y));
        painter.ClosePath();
        painter.Fill();

        painter.strokeColor = Ink.WithAlpha(0.16f);
        painter.lineWidth = 1f;
        painter.BeginPath();
        for (int column = 0; column <= Columns; column++)
        {
            float x = board.Origin.x + column * board.Size;
            painter.MoveTo(new Vector2(x, board.Origin.y));
            painter.LineTo(new Vector2(x, board.Origin.y + Rows * board.Size));
        }
        for (int row = 0; row <= Rows; row++)
        {
            float y = board.Origin.y + row * board.Size;
            painter.MoveTo(new Vector2(board.Origin.x, y));
            painter.LineTo(new Vector2(board.Origin.x + Columns * board.Size, y));
        }
        painter.Stroke();
    }

    private static void PaintUnit(
        Painter2D painter,
        Board board,
        Vector2 center,
        Color team,
        float alpha,
        float flash,
        float sizeScale = 1f
    )
    {
        float radius = board.Size * 0.34f * sizeScale;
        painter.fillColor = Color.Lerp(team, Color.white, flash * 0.7f).WithAlpha(alpha);
        painter.strokeColor = Color.white.WithAlpha(alpha);
        painter.lineWidth = 2f;
        painter.BeginPath();
        painter.Arc(center, radius, Angle.Degrees(0f), Angle.Degrees(360f));
        painter.Fill();
        painter.Stroke();

        if (flash <= 0f)
            return;

        painter.strokeColor = team.WithAlpha(alpha * 0.8f);
        painter.BeginPath();
        painter.Arc(center, radius * 1.45f, Angle.Degrees(0f), Angle.Degrees(360f));
        painter.Stroke();
    }

    private static void PaintDot(Painter2D painter, Vector2 center, float radius, Color color)
    {
        painter.fillColor = color;
        painter.BeginPath();
        painter.Arc(center, radius, Angle.Degrees(0f), Angle.Degrees(360f));
        painter.Fill();
    }

    private static float LoopFade(float u, float cycle)
    {
        return Mathf.Min(Mathf.Clamp01(u / FadeSeconds), Mathf.Clamp01((cycle - u) / FadeSeconds));
    }

    private static float EaseInOut(float t)
    {
        t = Mathf.Clamp01(t);
        return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
    }

    private readonly struct Board
    {
        public readonly Vector2 Origin;
        public readonly float Size;

        public Board(Rect rect, float size)
        {
            Size = size;
            Origin = new Vector2(
                rect.x + (rect.width - size * Columns) * 0.5f,
                rect.y + (rect.height - size * Rows) * 0.5f
            );
        }

        public Vector2 Cell(int column, int row)
        {
            return Origin + new Vector2((column + 0.5f) * Size, (row + 0.5f) * Size);
        }
    }
}
