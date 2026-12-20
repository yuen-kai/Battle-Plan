#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

// Reads the live board rather than SandboxSession's setup, since units may have moved, been hurt or be recharging.
public static class SandboxRoundSummary
{
    public static string Build()
    {
        GameLoop loop = GameLoop.Instance;
        MatchOptions options = loop != null ? loop.Options : MatchOptions.Current;
        bool fog = loop != null ? loop.FogOfWarEnabled : SandboxSession.FogOfWar;

        StringBuilder text = new();
        text.AppendLine(Title);
        text.AppendLine(
            $"mode={options.GameModeDisplayName} "
                + $"fog={(fog ? "on" : "off")} round={loop?.RoundNumber ?? 0} "
                + $"phase={GameLoop.currentPhase}"
        );
        text.AppendLine(
            $"grid={GridSystem.ColumnCount}x{GridSystem.RowCount}, cells are (column,row)"
        );
        PathsDict orders = OrderSource(loop);
        PathsDict dives = DiveSource(loop);
        text.AppendLine(DescribeOrderSource(loop, orders));

        for (int teamIndex = 0; teamIndex < GameLoop.TeamCount; teamIndex++)
            AppendTeam(text, teamIndex, loop, orders, dives);

        AppendWalls(text);
        IEnumerable<Vector2Int> standing = HasCommittedRound(loop) ? loop.RoundStartWalls : GameLoop.wallLayout;
        AppendCells(text, "cover destroyed", SandboxSession.Walls.Except(standing));
        AppendCells(text, "smoke", loop?.ActiveSmokeCells);
        return text.ToString();
    }

    private static bool HasCommittedRound(GameLoop loop) =>
        loop != null && loop.RoundCommittedOrders != null;

    private static bool IsDodging => GameLoop.currentPhase == GameLoop.Phase.Dodging;

    private static PathsDict OrderSource(GameLoop loop) =>
        HasCommittedRound(loop) ? loop.RoundCommittedOrders : PlanMovement.Instance?.plans;

    private static PathsDict DiveSource(GameLoop loop)
    {
        if (!HasCommittedRound(loop))
            return null;
        return IsDodging ? PlanMovement.Instance?.plans : loop.RoundDives;
    }

    private static string DescribeOrderSource(GameLoop loop, PathsDict orders)
    {
        if (orders == null)
            return "orders: none authored yet";
        if (!HasCommittedRound(loop))
            return "orders: planning-phase orders";

        string round = $"round {loop.RoundCommittedNumber}";
        if (IsDodging)
            return $"orders: {round} committed orders; dives: drafts in the open dodge window";
        return $"orders: {round} committed orders; dives: applied in {round}, each replacing its unit's order; "
            + $"units are as they stood before {round} executed";
    }

    private static void AppendTeam(
        StringBuilder text,
        int teamIndex,
        GameLoop loop,
        PathsDict orders,
        PathsDict dives
    )
    {
        SandboxCrew crew = SandboxSession.Crew(teamIndex);
        string teamName =
            teamIndex < GameLoop.teamNames.Count
                ? GameLoop.teamNames[teamIndex]
                : $"team {teamIndex}";

        text.AppendLine();
        text.AppendLine($"Team {teamIndex} ({teamName}) immortal={(crew.immortal ? "yes" : "no")}");

        IEnumerable<GameObject> units = GameLoop
            .GetTeamUnits(teamIndex)
            .Where(unit => unit != null)
            .OrderBy(unit => unit.GetComponent<Unit>()?.RosterSlot ?? int.MaxValue);
        foreach (GameObject unit in units)
            AppendUnit(text, unit, crew, loop, orders, dives);
    }

    private static void AppendUnit(
        StringBuilder text,
        GameObject unit,
        SandboxCrew crew,
        GameLoop loop,
        PathsDict orders,
        PathsDict dives
    )
    {
        Unit identity = unit.GetComponent<Unit>();
        Health health = unit.GetComponent<Health>();
        UnitData data = unit.GetComponent<Movement>()?.unitData;
        int slot = identity != null ? identity.RosterSlot : -1;
        string catalog = crew.HasSlot(slot) ? $" (catalog {crew.unitIndices[slot]})" : string.Empty;
        string name = data != null ? data.unitName : unit.name;

        Vector2Int cell = GridSystem.ConvertToGridCoords(GridSystem.GetNearestGridCell(unit));
        float? currentHealth = health != null ? health.CurrentHealth : null;
        int cooldownRounds = identity != null ? identity.AbilityCooldownRoundsRemaining : 0;
        bool alive = unit.activeSelf;
        if (HasCommittedRound(loop) && loop.RoundStartUnits.TryGetValue(unit, out var start))
        {
            cell = start.cell;
            currentHealth = start.health;
            cooldownRounds = start.cooldownRounds;
            alive = start.alive;
        }

        float maxHealth = data != null ? data.maxHealth : health != null ? health.MaxHealth : 0f;
        text.AppendLine(
            $"  [{slot}] {name}{catalog} cell=({cell.x},{cell.y}) {DescribeHealth(currentHealth, maxHealth)} "
                + $"{DescribeAbility(data, cooldownRounds)}{(alive ? string.Empty : " DEAD")}"
        );
        text.AppendLine($"      {DescribeOrder(orders, unit, data)}");
        if (dives != null && dives.TryGetValue(unit, out (bool, List<Vector3>) dive))
            text.AppendLine($"      {DescribeDive(dive.Item2)}");
    }

    private static string DescribeDive(List<Vector3> path)
    {
        List<Vector2Int> cells = (path ?? new List<Vector3>())
            .Select(GridSystem.ConvertToGridCoords)
            .ToList();
        return cells.Count > 1
            ? $"dive: {string.Join(" -> ", cells.Select(FormatCell))}"
            : "dive: none drawn (holds)";
    }

    private static string DescribeHealth(float? current, float max) =>
        current.HasValue ? $"hp={current.Value:0.#}/{max:0.#}" : "hp=?";

    private static string DescribeAbility(UnitData data, int cooldownRounds)
    {
        if (data == null || string.IsNullOrWhiteSpace(data.abilityName))
            return "ability=none";

        string state = cooldownRounds > 0
            ? $"recharging {cooldownRounds} {(cooldownRounds == 1 ? "round" : "rounds")}"
            : "ready";
        return $"ability=\"{data.abilityName}\" {state}";
    }

    private static string DescribeOrder(PathsDict plans, GameObject unit, UnitData data)
    {
        if (plans == null || !plans.TryGetValue(unit, out (bool, List<Vector3>) plan))
            return "order: hold";

        List<Vector2Int> cells = (plan.Item2 ?? new List<Vector3>())
            .Select(GridSystem.ConvertToGridCoords)
            .ToList();

        if (!plan.Item1)
        {
            return cells.Count > 1
                ? $"order: move {string.Join(" -> ", cells.Select(FormatCell))}"
                : "order: hold";
        }

        string abilityName = data != null ? data.abilityName : "ability";
        if (data != null && !data.selectAbilitySquare && !data.selectAbilityDirection)
            return $"order: ability \"{abilityName}\" (self-cast, no target)";
        if (cells.Count < 2)
            return $"order: ability \"{abilityName}\" (target not chosen yet)";

        Vector2Int target = cells[1];
        if (data != null && data.selectAbilityDirection)
        {
            Vector2Int direction = target - cells[0];
            return $"order: ability \"{abilityName}\" direction=({direction.x},{direction.y}) "
                + $"anchor={FormatCell(target)}";
        }
        return $"order: ability \"{abilityName}\" target={FormatCell(target)}";
    }

    private static void AppendWalls(StringBuilder text)
    {
        List<Vector2Int> walls = SandboxSession.Walls.ToList();
        MapDefinition layout = MapCatalog.All.FirstOrDefault(SandboxSession.WallsMatch);
        string source = layout != null ? $"{layout.DisplayName} layout" : "custom";

        text.AppendLine();
        if (walls.Count == 0)
        {
            text.AppendLine("walls: none");
            return;
        }
        text.AppendLine($"walls ({walls.Count}, {source}): {FormatCells(walls)}");
    }

    private static string FormatCells(IEnumerable<Vector2Int> cells) =>
        string.Join(" ", cells.OrderBy(cell => cell.y).ThenBy(cell => cell.x).Select(FormatCell));

    private static void AppendCells(StringBuilder text, string label, IEnumerable<Vector2Int> cells)
    {
        List<Vector2Int> ordered = (cells ?? Enumerable.Empty<Vector2Int>())
            .OrderBy(cell => cell.y)
            .ThenBy(cell => cell.x)
            .ToList();
        if (ordered.Count == 0)
            return;

        text.AppendLine();
        text.AppendLine($"{label}: {string.Join(" ", ordered.Select(FormatCell))}");
    }

    private static string FormatCell(Vector2Int cell) => $"({cell.x},{cell.y})";

    private const string Title = "=== Battle Plan sandbox round ===";

    private static readonly Regex CellPattern = new(@"\((-?\d+),(-?\d+)\)");
    private static readonly Regex TeamPattern = new(@"^Team (\d+) .*immortal=(yes|no)");
    private static readonly Regex UnitPattern = new(
        @"^\s*\[\d+\] (?<name>.+?)(?: \(catalog (?<catalog>\d+)\))? cell=\((?<x>-?\d+),(?<y>-?\d+)\)"
    );
    private static readonly Regex HealthPattern = new(@" hp=(?<hp>\d+(?:\.\d+)?)/");
    private static readonly Regex CooldownPattern = new(@" recharging (?<rounds>\d+) round");

    private sealed class LoadedUnit
    {
        public int catalogIndex;
        public string name;
        public Vector2Int cell;
        public bool dead;
        public float health;
        public int cooldownRounds;
        public string order;
        public string dive;
    }

    // Rebuilds SandboxSession's setup as the copied round stood before it executed, with its orders seeded and its
    // dives drawn in the next dodge window. A copy taken in the dodge window resumes that window instead of planning.
    // Copies that list units where they ended up after the round carry no usable orders.
    public static bool TryLoad(string text, out string error)
    {
        error = null;
        string[] lines = (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');
        if (!lines.Any(line => line.Trim() == Title))
        {
            error = "The clipboard holds no copied round.";
            return false;
        }

        List<UnitData> catalog = GameLoop.Instance?.allUnits?.units;
        if (catalog == null)
        {
            error = "The unit catalog is not loaded yet.";
            return false;
        }

        bool fog = false;
        bool ordersStartAtCells = true;
        bool resumesDodge = false;
        HashSet<Vector2Int> walls = null;
        HashSet<Vector2Int> placed = new();
        HashSet<Vector2Int> removed = new();
        HashSet<Vector2Int> destroyed = new();
        bool[] immortal = new bool[GameLoop.TeamCount];
        List<LoadedUnit>[] teams = Enumerable.Range(0, GameLoop.TeamCount).Select(_ => new List<LoadedUnit>()).ToArray();
        int teamIndex = -1;
        LoadedUnit unit = null;

        foreach (string raw in lines)
        {
            string line = raw.Trim();
            Match match;
            if (line.Contains(" phase=") && line.Contains("fog="))
            {
                fog = line.Contains(" fog=on ");
                string phase = Regex.Match(line, @"phase=(\w+)").Groups[1].Value;
                resumesDodge = phase == nameof(GameLoop.Phase.Dodging);
            }
            else if (line.StartsWith("orders:"))
            {
                if (line.Contains("cells and hp are as of now"))
                    ordersStartAtCells = false;
            }
            else if ((match = TeamPattern.Match(line)).Success)
            {
                teamIndex = int.Parse(match.Groups[1].Value);
                if (teamIndex < 0 || teamIndex >= GameLoop.TeamCount)
                {
                    error = $"The copy names team {teamIndex}, which this board does not have.";
                    return false;
                }
                immortal[teamIndex] = match.Groups[2].Value == "yes";
                unit = null;
            }
            else if (teamIndex >= 0 && (match = UnitPattern.Match(raw)).Success)
            {
                Match health = HealthPattern.Match(raw);
                Match cooldown = CooldownPattern.Match(raw);
                unit = new LoadedUnit
                {
                    name = match.Groups["name"].Value,
                    catalogIndex = match.Groups["catalog"].Success ? int.Parse(match.Groups["catalog"].Value) : -1,
                    cell = new Vector2Int(int.Parse(match.Groups["x"].Value), int.Parse(match.Groups["y"].Value)),
                    dead = line.EndsWith(" DEAD"),
                    health = health.Success
                        ? float.Parse(health.Groups["hp"].Value, CultureInfo.InvariantCulture)
                        : 0f,
                    cooldownRounds = cooldown.Success ? int.Parse(cooldown.Groups["rounds"].Value) : 0,
                };
                teams[teamIndex].Add(unit);
            }
            else if (unit != null && line.StartsWith("order: "))
                unit.order = line.Substring("order: ".Length);
            else if (unit != null && line.StartsWith("dive: "))
                unit.dive = line.Substring("dive: ".Length);
            else if (line == "walls: none")
                walls = new HashSet<Vector2Int>();
            else if (line.StartsWith("walls ("))
                walls = ParseCells(line.Substring(line.IndexOf(':') + 1));
            else if (line.StartsWith("walls placed:"))
                placed = ParseCells(line.Substring(line.IndexOf(':') + 1));
            else if (line.StartsWith("walls removed:"))
                removed = ParseCells(line.Substring(line.IndexOf(':') + 1));
            else if (line.StartsWith("cover destroyed:"))
                destroyed = ParseCells(line.Substring(line.IndexOf(':') + 1));
        }

        if (walls == null)
        {
            walls = new HashSet<Vector2Int>(SandboxSession.BoardMap.Walls);
            walls.UnionWith(placed);
            walls.ExceptWith(removed);
        }
        walls.ExceptWith(destroyed);

        HashSet<Vector2Int> taken = new();
        for (int team = 0; team < teams.Length; team++)
        {
            teams[team].RemoveAll(entry => entry.dead);
            if (teams[team].Count == 0)
            {
                error = $"Team {team} has no living unit in the copy.";
                return false;
            }
            if (teams[team].Count > SandboxSession.MaxUnitsPerTeam)
            {
                error = $"Team {team} fields more than {SandboxSession.MaxUnitsPerTeam} units.";
                return false;
            }
            foreach (LoadedUnit entry in teams[team])
            {
                entry.catalogIndex = ResolveCatalogIndex(catalog, entry);
                if (entry.catalogIndex < 0)
                {
                    error = $"No \"{entry.name}\" in the unit catalog.";
                    return false;
                }
                if (!GridSystem.IsCellInBounds(entry.cell) || walls.Contains(entry.cell) || !taken.Add(entry.cell))
                {
                    error = $"{entry.name} stands on {FormatCell(entry.cell)}, which is off the board, a wall or shared.";
                    return false;
                }
            }
        }

        SandboxSession.FogOfWar = fog;
        SandboxSession.SetWalls(walls);
        List<SandboxUnitState>[] states = new List<SandboxUnitState>[teams.Length];
        for (int team = 0; team < teams.Length; team++)
        {
            SandboxCrew crew = SandboxSession.Crew(team);
            crew.unitIndices.Clear();
            crew.cells.Clear();
            crew.immortal = immortal[team];
            states[team] = new List<SandboxUnitState>();
            foreach (LoadedUnit entry in teams[team])
            {
                crew.unitIndices.Add(entry.catalogIndex);
                crew.cells.Add(entry.cell);
                SandboxUnitState state = new()
                {
                    health = entry.health,
                    cooldownRounds = entry.cooldownRounds,
                };
                if (ordersStartAtCells)
                    ParseOrder(entry.order, entry.cell, state);
                state.diveCells = ParsePath(entry.dive, entry.cell);
                states[team].Add(state);
            }
        }
        SandboxSession.SetLoadedUnitStates(states, resumesDodge);
        return true;
    }

    private static int ResolveCatalogIndex(List<UnitData> catalog, LoadedUnit entry)
    {
        bool Usable(int index) => index >= 0 && index < catalog.Count && catalog[index] != null && catalog[index].unitModel != null;

        if (Usable(entry.catalogIndex) && catalog[entry.catalogIndex].unitName == entry.name)
            return entry.catalogIndex;
        int byName = catalog.FindIndex(data => data != null && data.unitName == entry.name);
        return Usable(byName) ? byName : -1;
    }

    private static void ParseOrder(string order, Vector2Int start, SandboxUnitState state)
    {
        if (string.IsNullOrEmpty(order) || order == "hold")
            return;

        List<Vector2Int> cells = CellPattern
            .Matches(order)
            .Cast<Match>()
            .Select(match => new Vector2Int(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)))
            .ToList();

        if (order.StartsWith("move "))
        {
            if (cells.Count > 1 && cells[0] == start)
                state.orderCells = cells;
            return;
        }
        if (!order.StartsWith("ability "))
            return;

        state.ability = true;
        state.orderCells = new List<Vector2Int> { start };
        if (order.Contains(" target=") || order.Contains(" anchor="))
            state.orderCells.Add(cells[cells.Count - 1]);
    }

    private static List<Vector2Int> ParsePath(string text, Vector2Int start)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        List<Vector2Int> cells = CellPattern
            .Matches(text)
            .Cast<Match>()
            .Select(match => new Vector2Int(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)))
            .ToList();
        return cells.Count > 1 && cells[0] == start ? cells : null;
    }

    private static HashSet<Vector2Int> ParseCells(string text)
    {
        return new HashSet<Vector2Int>(
            CellPattern
                .Matches(text)
                .Cast<Match>()
                .Select(match => new Vector2Int(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)))
        );
    }
}
#endif
