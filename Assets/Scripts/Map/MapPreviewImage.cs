using System.Collections.Generic;
using UnityEngine;

// MapPreviewGenerator bakes the shipped PNG from this routine. Deployment and objectives come from the match's own routines; this file only colours them in.
public static class MapPreviewImage
{
    public const int PreviewWidth = 1080;
    public const int PreviewHeight = 720;

    private const int BoardAreaWidth = PreviewWidth - 180;
    private const int BoardAreaHeight = PreviewHeight - 120;

    private static int CellSize =>
        Mathf.Min(BoardAreaWidth / GridSystem.ColumnCount, BoardAreaHeight / GridSystem.RowCount);
    private static int BoardLeft => (PreviewWidth - GridSystem.ColumnCount * CellSize) / 2;
    private static int BoardBottom => (PreviewHeight - GridSystem.RowCount * CellSize) / 2;

    // Board colours mirror the display-sRGB hexes ArenaBuilder.MapPalette writes into the map materials.
    private static readonly Color32 Background = new(18, 21, 22, 255); // --toy-inset
    private static readonly Color32 DeckLight = new(168, 179, 184, 255); // --bp-ground-a   #A8B3B8
    private static readonly Color32 DeckDark = new(159, 170, 176, 255); // --bp-ground-b   #9FAAB0
    private static readonly Color32 GridLine = new(110, 122, 128, 255); // --bp-ground-line #6E7A80
    private static readonly Color32 CoverBody = new(70, 82, 90, 255); // --bp-cover      #46525A
    private static readonly Color32 CoverCap = new(173, 199, 209, 255); // Map_WallCap     #ADC7D1
    private static readonly Color32 CoverShadow = new(126, 138, 144, 255); // deck 40% to --bp-shadow
    private static readonly Color32 TableRim = new(94, 83, 70, 255); // --bp-table      #5E5346

    // Painted only for King of the Hill, matching GameLoop, which draws the pad only in that mode.
    private static readonly Color32 HillCell = TeamPalette.HillUnclaimed;

    // How far an extraction pad is mixed from the deck toward the crew that owns it.
    private const float ExtractionPadMix = 0.5f;

    // A lobby always previews the start of the series.
    private const int PreviewLegNumber = 1;

    private static readonly Color32 BlueSpawn = TeamPalette.Friendly;
    private static readonly Color32 RedSpawn = TeamPalette.Enemy;
    private static readonly Color32 BlueRankTick = TeamPalette.FriendlyBright;
    private static readonly Color32 RedRankTick = TeamPalette.EnemyBright;

    // The caller owns the texture. The mode is a parameter because lobbies draw options not yet committed to MatchOptions.Current.
    public static Texture2D CreateTexture(MapDefinition map, GameMode gameMode)
    {
        Texture2D texture = new(PreviewWidth, PreviewHeight, TextureFormat.RGBA32, false)
        {
            name = $"MapPreview_{map?.Id.ToString() ?? "Active"}_{gameMode}",
        };

        Color32[] pixels = new Color32[PreviewWidth * PreviewHeight];
        for (int index = 0; index < pixels.Length; index++)
            pixels[index] = Background;
        texture.SetPixels32(pixels);

        // Deployment comes from GameLoop, which reads the live board, so the requested map is made
        // active for the duration of the draw rather than duplicating the spawn rules here.
        MapDefinition previous = MapCatalog.Active;
        try
        {
            if (map != null)
                MapCatalog.SetActive(map);
            DrawBoard(texture, MapCatalog.Active, gameMode);
        }
        finally
        {
            MapCatalog.SetActive(previous);
        }

        texture.Apply(false, false);
        return texture;
    }

    public static byte[] EncodePng(MapDefinition map, GameMode gameMode)
    {
        Texture2D texture = CreateTexture(map, gameMode);
        try
        {
            return texture.EncodeToPNG();
        }
        finally
        {
            if (Application.isPlaying)
                Object.Destroy(texture);
            else
                Object.DestroyImmediate(texture);
        }
    }

    private static void DrawBoard(Texture2D texture, MapDefinition map, GameMode gameMode)
    {
        Dictionary<Vector2Int, Color32> objective = BuildObjectivePaint(map, gameMode);

        // Cells are drawn inset, so the field underneath is what shows through as grid lines.
        DrawRect(
            texture,
            BoardLeft,
            BoardBottom,
            GridSystem.ColumnCount * CellSize,
            GridSystem.RowCount * CellSize,
            GridLine
        );

        for (int row = 0; row < GridSystem.RowCount; row++)
        {
            for (int column = 0; column < GridSystem.ColumnCount; column++)
            {
                Vector2Int cell = new(column, row);
                DrawRect(
                    texture,
                    BoardLeft + column * CellSize + 2,
                    BoardBottom + row * CellSize + 2,
                    CellSize - 4,
                    CellSize - 4,
                    objective.TryGetValue(cell, out Color32 paint) ? paint : DeckColour(cell)
                );
            }
        }

        foreach (Vector2Int wall in map.Walls)
            DrawWall(texture, wall);

        List<Vector2Int[]> layout = GameLoop.CreateSpawnLayout(gameMode, PreviewLegNumber);
        DrawSpawns(texture, layout, GameLoop.HostTeamIndex, BlueSpawn, BlueRankTick, false);
        DrawSpawns(texture, layout, GameLoop.OpponentTeamIndex, RedSpawn, RedRankTick, true);

        int boardWidth = GridSystem.ColumnCount * CellSize;
        int boardHeight = GridSystem.RowCount * CellSize;
        DrawRect(texture, BoardLeft - 6, BoardBottom - 6, boardWidth + 12, 6, TableRim);
        DrawRect(texture, BoardLeft - 6, BoardBottom + boardHeight, boardWidth + 12, 6, TableRim);
        DrawRect(texture, BoardLeft - 6, BoardBottom, 6, boardHeight, TableRim);
        DrawRect(texture, BoardLeft + boardWidth, BoardBottom, 6, boardHeight, TableRim);
    }

    private static Dictionary<Vector2Int, Color32> BuildObjectivePaint(
        MapDefinition map,
        GameMode gameMode
    )
    {
        Dictionary<Vector2Int, Color32> paint = new();

        if (gameMode == GameMode.KingOfTheHill)
        {
            foreach (Vector2Int cell in map.HillCells)
                paint[cell] = HillCell;
            return paint;
        }

        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
        {
            Color32 pad = ExtractionPadColour(teamIndex);
            foreach (
                Vector2Int cell in GameLoop.EscortExtractionCellsFor(
                    gameMode,
                    PreviewLegNumber,
                    teamIndex
                )
            )
            {
                paint[cell] = pad;
            }
        }
        return paint;
    }

    private static Color32 ExtractionPadColour(int teamIndex) =>
        Blend(DeckLight, TeamPalette.ForTeamIndex(teamIndex), ExtractionPadMix);

    private static Color32 Blend(Color32 from, Color32 to, float amount) =>
        new(
            (byte)Mathf.RoundToInt(Mathf.Lerp(from.r, to.r, amount)),
            (byte)Mathf.RoundToInt(Mathf.Lerp(from.g, to.g, amount)),
            (byte)Mathf.RoundToInt(Mathf.Lerp(from.b, to.b, amount)),
            255
        );

    // Only the tests need this; it lives here so the margins stay in one place.
    public static Vector2Int CellCenterPixel(Vector2Int cell) =>
        new(
            BoardLeft + cell.x * CellSize + CellSize / 2,
            BoardBottom + cell.y * CellSize + CellSize / 2
        );

    // Must match the checker parity ArenaBuilder.BuildDeck uses; A is the lighter square.
    private static Color32 DeckColour(Vector2Int cell) =>
        (cell.x + cell.y) % 2 == 1 ? DeckDark : DeckLight;

    private static void DrawWall(Texture2D texture, Vector2Int cell)
    {
        int left = BoardLeft + cell.x * CellSize;
        int bottom = BoardBottom + cell.y * CellSize;
        DrawRect(texture, left + 16, bottom + 8, 36, 38, CoverShadow);
        DrawRect(texture, left + 12, bottom + 12, 36, 36, CoverBody);
        DrawRect(texture, left + 17, bottom + 17, 26, 26, CoverCap);
    }

    private static void DrawSpawns(
        Texture2D texture,
        List<Vector2Int[]> layout,
        int teamIndex,
        Color32 color,
        Color32 rankTick,
        bool diamond
    )
    {
        Vector2Int[] spawns =
            teamIndex >= 0 && teamIndex < layout.Count
                ? layout[teamIndex]
                : System.Array.Empty<Vector2Int>();
        foreach (Vector2Int spawn in spawns)
        {
            int centerX = BoardLeft + spawn.x * CellSize + CellSize / 2;
            int centerY = BoardBottom + spawn.y * CellSize + CellSize / 2;
            if (diamond)
            {
                DrawDiamond(texture, centerX, centerY, 20, CoverBody);
                DrawDiamond(texture, centerX, centerY, 17, color);
                DrawRect(
                    texture,
                    centerX - 13,
                    BoardBottom + GridSystem.RowCount * CellSize + 14,
                    26,
                    4,
                    rankTick
                );
            }
            else
            {
                DrawCircle(texture, centerX, centerY, 19, CoverBody);
                DrawCircle(texture, centerX, centerY, 16, color);
                DrawRect(texture, centerX - 13, BoardBottom - 18, 26, 4, rankTick);
            }
        }
    }

    private static void DrawCircle(
        Texture2D texture,
        int centerX,
        int centerY,
        int radius,
        Color32 color
    )
    {
        int radiusSquared = radius * radius;
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                if (x * x + y * y <= radiusSquared)
                    SetPixel(texture, centerX + x, centerY + y, color);
            }
        }
    }

    private static void DrawDiamond(
        Texture2D texture,
        int centerX,
        int centerY,
        int radius,
        Color32 color
    )
    {
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                if (Mathf.Abs(x) + Mathf.Abs(y) <= radius)
                    SetPixel(texture, centerX + x, centerY + y, color);
            }
        }
    }

    private static void DrawRect(
        Texture2D texture,
        int left,
        int bottom,
        int width,
        int height,
        Color32 color
    )
    {
        for (int y = bottom; y < bottom + height; y++)
        {
            for (int x = left; x < left + width; x++)
                SetPixel(texture, x, y, color);
        }
    }

    private static void SetPixel(Texture2D texture, int x, int y, Color32 color)
    {
        if (x >= 0 && x < texture.width && y >= 0 && y < texture.height)
            texture.SetPixel(x, y, color);
    }
}
