#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// Dev-only capture rig that films the trailer's shot list as 1080p60 frame sequences.
// Every beat runs on Time.captureDeltaTime, so a re-shoot of the same revision lands each event on the same frame.
public static class TrailerStudio
{
    public static int FrameWidth = 1920;
    public static int FrameHeight = 1080;

    const float CaptureStep = 1f / 60f;
    const int JpegQuality = 95;

    const float BoardPitch = 73f;

    const float AimHeight = 1.1f;

    static readonly Vector3 OffstagePosition = new(-400f, 0f, -400f);

    public static string Status = "idle";
    public static bool Running;
    public static bool Finished;
    public static string LastError = "";
    public static string LastRunDir = "";
    public static int FramesWritten;
    public static readonly List<string> Log = new();

    enum Ease
    {
        Linear,
        In,
        Out,
        InOut,
    }

    sealed class Actor
    {
        public int Team;
        public string Unit;
        public Vector2Int Cell;

        /// <summary>Cell this actor turns to face while staging.</summary>
        public Vector2 Face = new(-1f, -1f);

        /// <summary>Opens fire at this offset once the beat is live; negative never fires.</summary>
        public float ShootAt = -1f;

        // Fraction of max HP this unit starts on.
        public float StartHealth = 1f;

        // Any unit that has to fight needs a walk, even one cell: Movement calls Shooting.StartShooting when a walk finishes.
        public Vector2Int[] Walk = Array.Empty<Vector2Int>();
        public float WalkAt = -1f;

        // Takes the route as a dodge, through the dodge window's own call, rather than a walk.
        public bool Dive;

        // Walking a unit in arms it, so a victim that only needs to be hit holds fire.
        public bool HoldsFire;

        // A unit never told to move or shoot is left in its bind pose.
        public string Animation;

        /// <summary>Draws a plan ribbon over this route, one cell at a time, from <see cref="RouteAt"/>.</summary>
        public Vector2Int[] Route = Array.Empty<Vector2Int>();
        public float RouteAt = -1f;
        public float RouteSeconds = 1.2f;

        // Negative plans nothing. An alternative to Route: a plan is either a route or an ability.
        public Vector2Int AbilityPlan = new(-1, -1);
        public float AbilityPlanAt = -1f;
    }

    sealed class Beat
    {
        public string Name;
        public float PreRoll = 0.4f;
        public float Seconds = 4f;
        public Actor[] Cast = Array.Empty<Actor>();

        public Vector2 FromLook = new(7f, 4.5f);
        public Vector2 ToLook = new(7f, 4.5f);
        public float FromDistance = 18f;
        public float ToDistance = 18f;
        public float FromPitch = BoardPitch;
        public float ToPitch = BoardPitch;
        public float FromYaw;
        public float ToYaw;
        public Ease Move = Ease.InOut;

        public bool Fog;

        // Nothing is staged: both crews start whole and the rig only drives the two seats and the camera.
        public bool LiveMatch;

        /// <summary>Height the camera aims at; overrides <see cref="AimHeight"/> for close work.</summary>
        public float Aim = AimHeight;

        /// <summary>Index into <see cref="Cast"/> of the unit that casts, or -1 for no ability.</summary>
        public int Caster = -1;
        public Vector2Int AbilityTarget;
        public float AbilityAt = -1f;

        // Clears every plan ribbon at this offset, as the round loop does when execution starts.
        public float RibbonsClearAt = -1f;

        /// <summary>Deploys the smoke footprint the round loop would normally own on landing.</summary>
        public bool SmokeFootprint;
    }

    static Actor At(int team, string unit, int col, int row, float startHealth = 1f) =>
        new()
        {
            Team = team,
            Unit = unit,
            Cell = new Vector2Int(col, row),
            StartHealth = startHealth,
        };

    const int Friendly = 0;
    const int Enemy = 1;

    static Actor Loser(string unit, int row, float health, float firesAt) =>
        new()
        {
            Team = Friendly,
            Unit = unit,
            Cell = new Vector2Int(3, row),
            Walk = new[] { new Vector2Int(4, row) },
            WalkAt = 0.05f,
            Face = new Vector2(9f, row),
            StartHealth = health,
            HoldsFire = true,
            ShootAt = firesAt,
        };

    static Actor Killer(string unit, int col, int row, float shootAt) =>
        new()
        {
            Team = Enemy,
            Unit = unit,
            Cell = new Vector2Int(8, row),
            Walk = new[] { new Vector2Int(col, row) },
            WalkAt = 0.05f,
            Face = new Vector2(0f, row),
            HoldsFire = true,
            ShootAt = shootAt,
        };

    // The camera opens on the low-row side of its target, so facing row zero faces the lens.
    static Beat Portrait(
        string name,
        string unit,
        int col,
        int row,
        float fromDistance,
        float toDistance,
        float fromYaw,
        float toYaw,
        float aim = 2.45f
    ) =>
        new()
        {
            Name = name,
            Seconds = 4.5f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = unit,
                    Cell = new Vector2Int(col, row),
                    Face = new Vector2(col, -4f),
                    Animation = "Idle",
                },
            },
            FromLook = new Vector2(col, row),
            ToLook = new Vector2(col, row),
            Aim = aim,
            FromDistance = fromDistance,
            ToDistance = toDistance,
            FromPitch = 40f,
            ToPitch = 35f,
            FromYaw = fromYaw,
            ToYaw = toYaw,
            Move = Ease.Linear,
        };

    sealed class Order
    {
        public int Team;
        public string Unit;
        public Vector2Int Start;
        public Vector2Int[] Route = Array.Empty<Vector2Int>();

        /// <summary>Whether this route appears during planning. Only the host's plan is shown.</summary>
        public bool Drawn;
    }

    // Written once because both the planning and execution shots are built from it.
    static readonly Order[] Turn =
    {
        new()
        {
            Team = Friendly,
            Unit = "Sniper",
            Start = new Vector2Int(2, 0),
            Drawn = true,
            Route = new[]
            {
                new Vector2Int(2, 1),
                new Vector2Int(1, 1),
                new Vector2Int(1, 2),
                new Vector2Int(1, 3),
                new Vector2Int(1, 4),
            },
        },
        new()
        {
            Team = Friendly,
            Unit = "Commander",
            Start = new Vector2Int(4, 0),
            Drawn = true,
            Route = new[]
            {
                new Vector2Int(5, 0),
                new Vector2Int(5, 1),
                new Vector2Int(5, 2),
                new Vector2Int(6, 2),
            },
        },
        new()
        {
            Team = Friendly,
            Unit = "Soldier",
            Start = new Vector2Int(7, 0),
            Drawn = true,
            Route = new[]
            {
                new Vector2Int(7, 1),
                new Vector2Int(8, 1),
                new Vector2Int(8, 2),
                new Vector2Int(8, 3),
                new Vector2Int(8, 4),
            },
        },
        new()
        {
            Team = Friendly,
            Unit = "Ramrod",
            Start = new Vector2Int(10, 0),
            Drawn = true,
            Route = new[]
            {
                new Vector2Int(11, 0),
                new Vector2Int(11, 1),
                new Vector2Int(11, 2),
            },
        },
        new()
        {
            Team = Friendly,
            Unit = "PogoRider",
            Start = new Vector2Int(12, 0),
            Drawn = true,
            Route = new[]
            {
                new Vector2Int(13, 0),
                new Vector2Int(13, 1),
                new Vector2Int(13, 2),
                new Vector2Int(13, 3),
                new Vector2Int(13, 4),
                new Vector2Int(12, 4),
            },
        },
        new()
        {
            Team = Enemy,
            Unit = "Sniper",
            Start = new Vector2Int(12, 9),
            Route = new[]
            {
                new Vector2Int(12, 8),
                new Vector2Int(12, 7),
                new Vector2Int(11, 7),
                new Vector2Int(11, 6),
            },
        },
        new()
        {
            Team = Enemy,
            Unit = "Commander",
            Start = new Vector2Int(10, 9),
            Route = new[]
            {
                new Vector2Int(9, 9),
                new Vector2Int(8, 9),
                new Vector2Int(8, 8),
                new Vector2Int(8, 7),
            },
        },
        new()
        {
            Team = Enemy,
            Unit = "Soldier",
            Start = new Vector2Int(7, 9),
            Route = new[]
            {
                new Vector2Int(7, 8),
                new Vector2Int(6, 8),
                new Vector2Int(6, 7),
                new Vector2Int(6, 6),
            },
        },
        new()
        {
            Team = Enemy,
            Unit = "Ramrod",
            Start = new Vector2Int(4, 9),
            Route = new[]
            {
                new Vector2Int(3, 9),
                new Vector2Int(3, 8),
                new Vector2Int(3, 7),
                new Vector2Int(3, 6),
            },
        },
        new()
        {
            Team = Enemy,
            Unit = "PogoRider",
            Start = new Vector2Int(2, 9),
            Route = new[]
            {
                new Vector2Int(1, 9),
                new Vector2Int(1, 8),
                new Vector2Int(1, 7),
                new Vector2Int(1, 6),
                new Vector2Int(1, 5),
            },
        },
    };

    const float TurnDrawPerCell = 0.22f;
    const float TurnDrawGap = 0.30f;
    const float TurnDrawFirst = 0.25f;

    const float TurnPlanHold = 0.8f;

    /// <summary>When the crews step off, which is also when the plan comes down.</summary>
    const float TurnStepOff = 0.6f;

    static Actor TurnActor(Order order) =>
        new()
        {
            Team = order.Team,
            Unit = order.Unit,
            Cell = order.Start,
            Face = new Vector2(order.Start.x, order.Team == Friendly ? 9f : 0f),
            Animation = "Idle",
        };

    static float TurnDrawSeconds(Order order) => TurnDrawPerCell * order.Route.Length;

    // Timings are derived so lengthening a route cannot overlap two draws.
    static Actor[] TurnPlanned()
    {
        Actor[] cast = new Actor[Turn.Length];
        float at = TurnDrawFirst;
        for (int i = 0; i < Turn.Length; i++)
        {
            Order order = Turn[i];
            cast[i] = TurnActor(order);
            if (!order.Drawn)
                continue;
            cast[i].Route = order.Route;
            cast[i].RouteAt = at;
            cast[i].RouteSeconds = TurnDrawSeconds(order);
            at += TurnDrawSeconds(order) + TurnDrawGap;
        }
        return cast;
    }

    /// <summary>When the last order lands, which is what the planning beat's length is measured from.</summary>
    static float TurnPlanSeconds()
    {
        float at = TurnDrawFirst;
        foreach (Order order in Turn)
        {
            if (order.Drawn)
                at += TurnDrawSeconds(order) + TurnDrawGap;
        }
        return at - TurnDrawGap + TurnPlanHold;
    }

    static Actor[] TurnExecuted()
    {
        Actor[] cast = new Actor[Turn.Length];
        for (int i = 0; i < Turn.Length; i++)
        {
            Order order = Turn[i];
            cast[i] = TurnActor(order);
            cast[i].Walk = order.Route;
            cast[i].WalkAt = TurnStepOff;
            if (!order.Drawn)
                continue;
            cast[i].Route = order.Route;
            cast[i].RouteAt = 0f;
            cast[i].RouteSeconds = 0.01f;
        }
        return cast;
    }

    static Beat WholeBoard(Beat beat, float fromYaw, float toYaw)
    {
        beat.FromLook = new Vector2(7f, 4.5f);
        beat.ToLook = new Vector2(7f, 4.5f);
        beat.FromDistance = 29.2f;
        beat.ToDistance = 28.8f;
        beat.FromPitch = 73f;
        beat.ToPitch = 73f;
        beat.FromYaw = fromYaw;
        beat.ToYaw = toYaw;
        beat.Move = Ease.Linear;
        return beat;
    }

    static readonly Beat[] Beats =
    {
        // ---- Act one ----
        new()
        {
            Name = "a1-fog",
            Seconds = 3.4f,
            Fog = true,
            Cast = new[]
            {
                At(Friendly, "Sniper", 2, 4),
                At(Friendly, "Soldier", 2, 5),
                At(Enemy, "Soldier", 12, 4),
            },
            FromLook = new Vector2(7f, 4.5f),
            ToLook = new Vector2(7f, 4.5f),
            FromDistance = 32f,
            ToDistance = 27f,
            FromPitch = 58f,
            ToPitch = 70f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a1-plan",
            Seconds = 4.4f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(1, 7),
                    Route = new[]
                    {
                        new Vector2Int(2, 7),
                        new Vector2Int(3, 7),
                        new Vector2Int(3, 6),
                    },
                    RouteAt = 0.2f,
                    RouteSeconds = 1.1f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(1, 2),
                    Route = new[]
                    {
                        new Vector2Int(2, 2),
                        new Vector2Int(3, 2),
                        new Vector2Int(3, 3),
                    },
                    RouteAt = 1.0f,
                    RouteSeconds = 1.1f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(2, 4),
                    Route = new[]
                    {
                        new Vector2Int(3, 4),
                        new Vector2Int(4, 4),
                        new Vector2Int(5, 4),
                        new Vector2Int(6, 4),
                    },
                    RouteAt = 1.8f,
                    RouteSeconds = 1.3f,
                },
            },
            FromLook = new Vector2(4f, 4.5f),
            ToLook = new Vector2(5f, 4.5f),
            FromDistance = 24f,
            ToDistance = 19f,
            FromPitch = 72f,
            ToPitch = 66f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "a1-execute",
            Seconds = 3.6f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(1, 7),
                    Walk = new[]
                    {
                        new Vector2Int(2, 7),
                        new Vector2Int(3, 7),
                        new Vector2Int(3, 6),
                    },
                    WalkAt = 0.15f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(1, 2),
                    Walk = new[]
                    {
                        new Vector2Int(2, 2),
                        new Vector2Int(3, 2),
                        new Vector2Int(3, 3),
                    },
                    WalkAt = 0.15f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(2, 4),
                    Walk = new[]
                    {
                        new Vector2Int(3, 4),
                        new Vector2Int(4, 4),
                        new Vector2Int(5, 4),
                        new Vector2Int(6, 4),
                    },
                    WalkAt = 0.15f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(12, 5),
                    Walk = new[] { new Vector2Int(11, 5), new Vector2Int(10, 5) },
                    WalkAt = 0.15f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(12, 4),
                    Walk = new[] { new Vector2Int(11, 4), new Vector2Int(10, 4) },
                    WalkAt = 0.15f,
                },
            },
            FromLook = new Vector2(7f, 4.5f),
            ToLook = new Vector2(7f, 4.5f),
            FromDistance = 27f,
            ToDistance = 22f,
            FromPitch = 70f,
            ToPitch = 64f,
            Move = Ease.InOut,
        },
        // ---- Act two portraits ----
        Portrait("p-sniper", "Sniper", 7, 4, 2.7f, 2.3f, -12f, 5f),
        Portrait("p-pogo", "PogoRider", 6, 5, 2.65f, 2.25f, 10f, -6f),
        Portrait("p-shotgunner", "Ramrod", 8, 4, 2.6f, 2.2f, -9f, 7f),
        Portrait("p-soldier", "Soldier", 7, 5, 2.65f, 2.25f, 8f, -5f),
        Portrait("p-commander", "Commander", 6, 4, 2.6f, 2.2f, -7f, 8f),

        // ---- Act two ----
        new()
        {
            Name = "a2-sniper",
            Seconds = 6.5f,
            Cast = new[]
            {
                At(Friendly, "Sniper", 2, 4),
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(10, 5),
                    Walk = new[]
                    {
                        new Vector2Int(10, 4),
                        new Vector2Int(10, 3),
                        new Vector2Int(10, 2),
                    },
                    WalkAt = 1.0f,
                    StartHealth = 0.4f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(12, 4),
            AbilityAt = 0.6f,
            FromLook = new Vector2(5f, 4.5f),
            ToLook = new Vector2(9f, 4.5f),
            FromDistance = 16f,
            ToDistance = 20f,
            FromPitch = 52f,
            ToPitch = 62f,
            FromYaw = -14f,
            ToYaw = 6f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a2-pogo",
            Seconds = 5.2f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(4, 7),
                    Face = new Vector2(7f, 5f),
                    ShootAt = 2.4f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(7, 5),
                    Face = new Vector2(12f, 5f),
                    StartHealth = 0.35f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(6, 5),
            AbilityAt = 0.8f,
            FromLook = new Vector2(5f, 6f),
            ToLook = new Vector2(6.6f, 5f),
            FromDistance = 13f,
            ToDistance = 11f,
            FromPitch = 48f,
            ToPitch = 58f,
            FromYaw = 18f,
            ToYaw = -8f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "a2-shotgunner",
            Seconds = 6.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(3, 5),
                    Walk = new[] { new Vector2Int(4, 5) },
                    WalkAt = 0.05f,
                    Face = new Vector2(8f, 5f),
                    ShootAt = 0.9f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(6, 5),
                    Walk = new[] { new Vector2Int(5, 5) },
                    WalkAt = 0.05f,
                    StartHealth = 0.05f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(6, 4),
                    Walk = new[] { new Vector2Int(5, 4) },
                    WalkAt = 0.05f,
                    StartHealth = 0.05f,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(7, 5),
            AbilityAt = 2.4f,
            FromLook = new Vector2(6f, 4.6f),
            ToLook = new Vector2(7.6f, 4.8f),
            FromDistance = 12.5f,
            ToDistance = 10.5f,
            FromPitch = 46f,
            ToPitch = 56f,
            FromYaw = -20f,
            ToYaw = -4f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "a2-soldier",
            Seconds = 5.0f,
            Cast = new[]
            {
                At(Friendly, "Soldier", 4, 4),
                At(Enemy, "Soldier", 9, 5, 0.5f),
                At(Enemy, "Ramrod", 10, 4, 0.5f),
                At(Enemy, "PogoRider", 8, 4, 0.5f),
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(9, 4),
            AbilityAt = 0.7f,
            FromLook = new Vector2(7f, 4.4f),
            ToLook = new Vector2(9f, 4.2f),
            FromDistance = 14.5f,
            ToDistance = 12.5f,
            FromPitch = 54f,
            ToPitch = 64f,
            FromYaw = 10f,
            ToYaw = -6f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a2-commander",
            Seconds = 5.4f,
            Cast = new[]
            {
                At(Friendly, "Commander", 4, 4),
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(4, 6),
                    Walk = new[]
                    {
                        new Vector2Int(4, 5),
                        new Vector2Int(5, 5),
                        new Vector2Int(6, 5),
                        new Vector2Int(7, 5),
                    },
                    WalkAt = 2.4f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(4, 2),
                    Walk = new[]
                    {
                        new Vector2Int(5, 2),
                        new Vector2Int(6, 2),
                        new Vector2Int(6, 3),
                        new Vector2Int(7, 3),
                    },
                    WalkAt = 2.6f,
                },
                At(Enemy, "Sniper", 12, 5),
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(7, 4),
            AbilityAt = 0.7f,
            SmokeFootprint = true,
            FromLook = new Vector2(6f, 4.5f),
            ToLook = new Vector2(7.4f, 4.5f),
            FromDistance = 17f,
            ToDistance = 14.5f,
            FromPitch = 50f,
            ToPitch = 60f,
            FromYaw = -12f,
            ToYaw = 4f,
            Move = Ease.InOut,
        },
        // ---- Act three: live match ----
        new()
        {
            Name = "a3-match",
            Seconds = 52f,
            LiveMatch = true,
            FromLook = new Vector2(7f, 4.5f),
            ToLook = new Vector2(7f, 4.5f),
            FromDistance = 29.2f,
            ToDistance = 28.8f,
            FromPitch = 73f,
            ToPitch = 73f,
            FromYaw = 1.2f,
            ToYaw = -1.2f,
            Move = Ease.Linear,
        },
        // ---- Planning with abilities ----
        new()
        {
            Name = "g-plan-abilities",
            Seconds = 6.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(3, 0),
                    Face = new Vector2(3f, 9f),
                    AbilityPlan = new Vector2Int(3, 1),
                    AbilityPlanAt = 0.35f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(5, 1),
                    Face = new Vector2(5f, 9f),
                    AbilityPlan = new Vector2Int(5, 5),
                    AbilityPlanAt = 0.85f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sniper",
                    Cell = new Vector2Int(8, 2),
                    Face = new Vector2(8f, 9f),
                    AbilityPlan = new Vector2Int(8, 7),
                    AbilityPlanAt = 1.35f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(11, 1),
                    Face = new Vector2(12f, 9f),
                    AbilityPlan = new Vector2Int(12, 5),
                    AbilityPlanAt = 1.85f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Commander",
                    Cell = new Vector2Int(13, 0),
                    Face = new Vector2(12f, 9f),
                    AbilityPlan = new Vector2Int(12, 3),
                    AbilityPlanAt = 2.35f,
                },
                At(Enemy, "PogoRider", 1, 9),
                At(Enemy, "Soldier", 4, 8),
                At(Enemy, "Sniper", 7, 9),
                At(Enemy, "Ramrod", 10, 8),
                At(Enemy, "Commander", 13, 9),
            },
            FromLook = new Vector2(7f, 4.5f),
            ToLook = new Vector2(7f, 4.5f),
            FromDistance = 29.2f,
            ToDistance = 28.8f,
            FromPitch = 73f,
            ToPitch = 73f,
            FromYaw = -1.2f,
            ToYaw = 1.2f,
            Move = Ease.Linear,
        },
        new()
        {
            Name = "g-plan-mixed",
            Seconds = 6.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(3, 0),
                    Route = new[]
                    {
                        new Vector2Int(3, 1),
                        new Vector2Int(3, 2),
                        new Vector2Int(3, 3),
                    },
                    RouteAt = 0.3f,
                    RouteSeconds = 0.9f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(5, 1),
                    Face = new Vector2(5f, 9f),
                    AbilityPlan = new Vector2Int(5, 5),
                    AbilityPlanAt = 1.0f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sniper",
                    Cell = new Vector2Int(8, 2),
                    Route = new[]
                    {
                        new Vector2Int(8, 3),
                        new Vector2Int(8, 4),
                        new Vector2Int(8, 5),
                    },
                    RouteAt = 1.6f,
                    RouteSeconds = 0.9f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Commander",
                    Cell = new Vector2Int(13, 0),
                    Face = new Vector2(12f, 9f),
                    AbilityPlan = new Vector2Int(12, 3),
                    AbilityPlanAt = 2.2f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(11, 1),
                    Route = new[]
                    {
                        new Vector2Int(11, 2),
                        new Vector2Int(11, 3),
                        new Vector2Int(12, 3),
                    },
                    RouteAt = 2.8f,
                    RouteSeconds = 0.9f,
                },
                At(Enemy, "PogoRider", 1, 9),
                At(Enemy, "Soldier", 4, 8),
                At(Enemy, "Sniper", 7, 9),
                At(Enemy, "Ramrod", 10, 8),
                At(Enemy, "Commander", 13, 9),
            },
            FromLook = new Vector2(7f, 4.5f),
            ToLook = new Vector2(7f, 4.5f),
            FromDistance = 29.2f,
            ToDistance = 28.8f,
            FromPitch = 73f,
            ToPitch = 73f,
            FromYaw = 1.2f,
            ToYaw = -1.2f,
            Move = Ease.Linear,
        },
        // ---- Gameplay film ----
        WholeBoard(
            new Beat
            {
                Name = "n-plan",
                Seconds = TurnPlanSeconds(),
                Cast = TurnPlanned(),
            },
            -1.0f,
            0.6f
        ),
        WholeBoard(
            new Beat
            {
                Name = "n-exec",
                Seconds = 8.6f,
                Cast = TurnExecuted(),
                RibbonsClearAt = TurnStepOff - 0.04f,
            },
            0.6f,
            -1.0f
        ),
        new()
        {
            Name = "n-lock",
            Seconds = 4.2f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sniper",
                    Cell = new Vector2Int(3, 4),
                    Face = new Vector2(13f, 4f),
                    Animation = "Idle",
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(8, 5),
                    Walk = new[] { new Vector2Int(8, 4), new Vector2Int(8, 3) },
                    WalkAt = 0.9f,
                    StartHealth = 0.4f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(12, 4),
            AbilityAt = 0.5f,
            FromLook = new Vector2(5f, 4.5f),
            ToLook = new Vector2(8.5f, 4.3f),
            FromDistance = 17f,
            ToDistance = 13.5f,
            FromPitch = 50f,
            ToPitch = 60f,
            FromYaw = -18f,
            ToYaw = 6f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "n-grenade",
            Seconds = 4.2f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(4, 5),
                    Walk = new[] { new Vector2Int(5, 5) },
                    WalkAt = 0.05f,
                    Face = new Vector2(11f, 5f),
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(10, 5),
                    Walk = new[] { new Vector2Int(9, 5) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                    StartHealth = 0.5f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(10, 4),
                    Walk = new[] { new Vector2Int(9, 4) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                    StartHealth = 0.35f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(8, 6),
                    Walk = new[] { new Vector2Int(8, 5) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                    StartHealth = 0.5f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(9, 5),
            AbilityAt = 1.4f,
            FromLook = new Vector2(6.5f, 4.8f),
            ToLook = new Vector2(9f, 4.7f),
            FromDistance = 15f,
            ToDistance = 11f,
            FromPitch = 50f,
            ToPitch = 62f,
            FromYaw = 16f,
            ToYaw = -4f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "n-breach",
            Seconds = 4.5f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(9, 2),
                    Walk = new[] { new Vector2Int(10, 2) },
                    WalkAt = 0.05f,
                    Face = new Vector2(13f, 2f),
                    ShootAt = 0.9f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(12, 2),
                    Walk = new[] { new Vector2Int(11, 2) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                    StartHealth = 0.05f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(12, 1),
                    Walk = new[] { new Vector2Int(11, 1) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                    StartHealth = 0.05f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(13, 2),
            AbilityAt = 2.3f,
            FromLook = new Vector2(10.5f, 2.2f),
            ToLook = new Vector2(12.2f, 1.9f),
            FromDistance = 12f,
            ToDistance = 9.5f,
            FromPitch = 44f,
            ToPitch = 56f,
            FromYaw = -22f,
            ToYaw = 0f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "n-vault",
            Seconds = 4.4f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(11, 7),
                    Face = new Vector2(9f, 5f),
                    ShootAt = 2.4f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Sniper",
                    Cell = new Vector2Int(8, 5),
                    Face = new Vector2(2f, 5f),
                    Animation = "Idle",
                    HoldsFire = true,
                    StartHealth = 0.35f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(9, 5),
            AbilityAt = 0.9f,
            FromLook = new Vector2(10.5f, 6.2f),
            ToLook = new Vector2(8.8f, 5.2f),
            FromDistance = 12.5f,
            ToDistance = 9.5f,
            FromPitch = 44f,
            ToPitch = 56f,
            FromYaw = 20f,
            ToYaw = -2f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "n-smoke",
            Seconds = 5.2f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Commander",
                    Cell = new Vector2Int(11, 4),
                    Face = new Vector2(7f, 4f),
                    Animation = "Idle",
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(11, 6),
                    Walk = new[]
                    {
                        new Vector2Int(11, 5),
                        new Vector2Int(10, 5),
                        new Vector2Int(9, 5),
                        new Vector2Int(8, 5),
                    },
                    WalkAt = 2.3f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(12, 2),
                    Walk = new[]
                    {
                        new Vector2Int(11, 2),
                        new Vector2Int(10, 2),
                        new Vector2Int(9, 2),
                        new Vector2Int(8, 2),
                    },
                    WalkAt = 2.5f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Sniper",
                    Cell = new Vector2Int(3, 4),
                    Face = new Vector2(13f, 4f),
                    Animation = "Idle",
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(8, 4),
            AbilityAt = 0.7f,
            SmokeFootprint = true,
            FromLook = new Vector2(10f, 4.5f),
            ToLook = new Vector2(8.2f, 4.5f),
            FromDistance = 17f,
            ToDistance = 14f,
            FromPitch = 52f,
            ToPitch = 62f,
            FromYaw = 14f,
            ToYaw = -4f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "n-crossfire",
            Seconds = 4.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(5, 4),
                    Walk = new[] { new Vector2Int(6, 4) },
                    WalkAt = 0.05f,
                    Face = new Vector2(11f, 4f),
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Commander",
                    Cell = new Vector2Int(5, 5),
                    Walk = new[] { new Vector2Int(6, 5) },
                    WalkAt = 0.05f,
                    Face = new Vector2(11f, 5f),
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(10, 4),
                    Walk = new[] { new Vector2Int(9, 4) },
                    WalkAt = 0.05f,
                    StartHealth = 0.15f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Sniper",
                    Cell = new Vector2Int(10, 5),
                    Walk = new[] { new Vector2Int(9, 5) },
                    WalkAt = 0.05f,
                    StartHealth = 0.25f,
                },
            },
            FromLook = new Vector2(6.5f, 4.5f),
            ToLook = new Vector2(8.6f, 4.5f),
            FromDistance = 14f,
            ToDistance = 11f,
            FromPitch = 48f,
            ToPitch = 58f,
            FromYaw = -16f,
            ToYaw = 8f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "n-melee",
            Seconds = 4.6f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sniper",
                    Cell = new Vector2Int(4, 6),
                    Walk = new[] { new Vector2Int(4, 5) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Commander",
                    Cell = new Vector2Int(5, 4),
                    Walk = new[] { new Vector2Int(6, 4) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Soldier",
                    Cell = new Vector2Int(5, 5),
                    Walk = new[] { new Vector2Int(6, 5) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(5, 2),
                    Walk = new[] { new Vector2Int(6, 2) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(4, 7),
                    Walk = new[] { new Vector2Int(5, 7) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(10, 5),
                    Walk = new[] { new Vector2Int(9, 5) },
                    WalkAt = 0.05f,
                    StartHealth = 0.2f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(10, 4),
                    Walk = new[] { new Vector2Int(9, 4) },
                    WalkAt = 0.05f,
                    StartHealth = 0.2f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(10, 2),
                    Walk = new[] { new Vector2Int(9, 2) },
                    WalkAt = 0.05f,
                    StartHealth = 0.35f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Sniper",
                    Cell = new Vector2Int(11, 6),
                    Walk = new[] { new Vector2Int(10, 6) },
                    WalkAt = 0.05f,
                    StartHealth = 0.3f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "PogoRider",
                    Cell = new Vector2Int(11, 8),
                    Walk = new[] { new Vector2Int(11, 7) },
                    WalkAt = 0.05f,
                    StartHealth = 0.3f,
                },
            },
            FromLook = new Vector2(7f, 4.6f),
            ToLook = new Vector2(7.8f, 4.6f),
            FromDistance = 18f,
            ToDistance = 15f,
            FromPitch = 58f,
            ToPitch = 64f,
            FromYaw = -10f,
            ToYaw = 10f,
            Move = Ease.InOut,
        },
        // ---- Other boards ----
        // Each is shot in its own Play session because the board is chosen at match start: TrailerShoot.ShootOn(tag, map, beats).
        WholeBoard(
            new Beat
            {
                Name = "m-foundry",
                Seconds = 3.6f,
                Cast = new[]
                {
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Soldier",
                        Cell = new Vector2Int(5, 4),
                        Walk = new[] { new Vector2Int(6, 4) },
                        WalkAt = 0.05f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Commander",
                        Cell = new Vector2Int(5, 5),
                        Walk = new[] { new Vector2Int(6, 5) },
                        WalkAt = 0.05f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Ramrod",
                        Cell = new Vector2Int(6, 2),
                        Walk = new[] { new Vector2Int(6, 3) },
                        WalkAt = 0.05f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Sniper",
                        Cell = new Vector2Int(6, 7),
                        Walk = new[] { new Vector2Int(6, 6) },
                        WalkAt = 0.05f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Soldier",
                        Cell = new Vector2Int(9, 4),
                        Walk = new[] { new Vector2Int(8, 4) },
                        WalkAt = 0.05f,
                        StartHealth = 0.25f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Commander",
                        Cell = new Vector2Int(9, 5),
                        Walk = new[] { new Vector2Int(8, 5) },
                        WalkAt = 0.05f,
                        StartHealth = 0.25f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Ramrod",
                        Cell = new Vector2Int(8, 2),
                        Walk = new[] { new Vector2Int(8, 3) },
                        WalkAt = 0.05f,
                        StartHealth = 0.3f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "PogoRider",
                        Cell = new Vector2Int(8, 6),
                        Walk = new[] { new Vector2Int(7, 6) },
                        WalkAt = 0.05f,
                        StartHealth = 0.3f,
                    },
                },
                Caster = 0,
                AbilityTarget = new Vector2Int(8, 4),
                AbilityAt = 1.5f,
            },
            -1.0f,
            0.8f
        ),
        WholeBoard(
            new Beat
            {
                Name = "m-bastion",
                Seconds = 4.4f,
                Cast = new[]
                {
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Commander",
                        Cell = new Vector2Int(6, 5),
                        Face = new Vector2(8f, 7f),
                        Animation = "Idle",
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Ramrod",
                        Cell = new Vector2Int(8, 9),
                        Walk = new[]
                        {
                            new Vector2Int(8, 8),
                            new Vector2Int(8, 7),
                            new Vector2Int(8, 6),
                        },
                        WalkAt = 0.9f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Soldier",
                        Cell = new Vector2Int(10, 4),
                        Walk = new[] { new Vector2Int(9, 4), new Vector2Int(8, 4) },
                        WalkAt = 0.9f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Commander",
                        Cell = new Vector2Int(12, 9),
                        Face = new Vector2(8f, 4f),
                        Animation = "Idle",
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Sniper",
                        Cell = new Vector2Int(11, 8),
                        Face = new Vector2(8f, 4f),
                        Animation = "Idle",
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Soldier",
                        Cell = new Vector2Int(6, 3),
                        Walk = new[] { new Vector2Int(6, 4) },
                        WalkAt = 0.05f,
                        StartHealth = 0.3f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Sniper",
                        Cell = new Vector2Int(7, 6),
                        Walk = new[] { new Vector2Int(7, 5) },
                        WalkAt = 0.05f,
                        StartHealth = 0.3f,
                    },
                },
                Caster = 0,
                AbilityTarget = new Vector2Int(8, 7),
                AbilityAt = 0.4f,
                SmokeFootprint = true,
            },
            0.9f,
            -0.9f
        ),
        WholeBoard(
            new Beat
            {
                Name = "m-causeway",
                Seconds = 3.8f,
                Cast = new[]
                {
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Sniper",
                        Cell = new Vector2Int(4, 4),
                        Face = new Vector2(13f, 4f),
                        Animation = "Idle",
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Soldier",
                        Cell = new Vector2Int(7, 5),
                        Walk = new[] { new Vector2Int(7, 4), new Vector2Int(7, 3) },
                        WalkAt = 0.9f,
                        StartHealth = 0.4f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "Ramrod",
                        Cell = new Vector2Int(1, 4),
                        Walk = new[] { new Vector2Int(1, 5) },
                        WalkAt = 0.05f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Ramrod",
                        Cell = new Vector2Int(1, 7),
                        Walk = new[] { new Vector2Int(1, 6) },
                        WalkAt = 0.05f,
                        StartHealth = 0.25f,
                    },
                    new Actor
                    {
                        Team = Friendly,
                        Unit = "PogoRider",
                        Cell = new Vector2Int(13, 3),
                        Walk = new[] { new Vector2Int(13, 4) },
                        WalkAt = 0.05f,
                    },
                    new Actor
                    {
                        Team = Enemy,
                        Unit = "Commander",
                        Cell = new Vector2Int(13, 7),
                        Walk = new[] { new Vector2Int(13, 6) },
                        WalkAt = 0.05f,
                        StartHealth = 0.3f,
                    },
                },
                Caster = 0,
                AbilityTarget = new Vector2Int(10, 4),
                AbilityAt = 0.5f,
            },
            -0.8f,
            1.0f
        ),
        // ---- Escort the President ----
        // Filmed in a real escort match: the president and extraction zones only exist in that mode.
        // The host escorts, pinned in TrailerShoot.
        new()
        {
            Name = "e-advance",
            Seconds = 5.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "The President",
                    Cell = new Vector2Int(7, 3),
                    Walk = new[] { new Vector2Int(7, 4) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sentinel",
                    Cell = new Vector2Int(6, 4),
                    Walk = new[] { new Vector2Int(6, 5) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Salvo",
                    Cell = new Vector2Int(8, 4),
                    Walk = new[] { new Vector2Int(8, 5) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Blitz",
                    Cell = new Vector2Int(5, 4),
                    Walk = new[] { new Vector2Int(5, 5) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Outrider",
                    Cell = new Vector2Int(9, 4),
                    Walk = new[] { new Vector2Int(9, 5) },
                    WalkAt = 0.05f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Breach",
                    Cell = new Vector2Int(6, 8),
                    Walk = new[] { new Vector2Int(6, 7) },
                    WalkAt = 0.05f,
                    Face = new Vector2(6f, 0f),
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Farsight",
                    Cell = new Vector2Int(9, 8),
                    Walk = new[] { new Vector2Int(9, 7) },
                    WalkAt = 0.05f,
                    Face = new Vector2(9f, 0f),
                    HoldsFire = true,
                    ShootAt = 1.6f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Voltaic",
                    Cell = new Vector2Int(11, 8),
                    Walk = new[] { new Vector2Int(11, 7) },
                    WalkAt = 0.05f,
                    Face = new Vector2(11f, 0f),
                    HoldsFire = true,
                    ShootAt = 2.0f,
                },
            },
            FromLook = new Vector2(7f, 5.2f),
            ToLook = new Vector2(7f, 5.9f),
            FromDistance = 21f,
            ToDistance = 19f,
            FromPitch = 58f,
            ToPitch = 54f,
            FromYaw = 7f,
            ToYaw = -5f,
            Aim = 1.2f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "e-block",
            Seconds = 5.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Enemy,
                    Unit = "Breach",
                    Cell = new Vector2Int(6, 9),
                    Face = new Vector2(6f, 0f),
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "The President",
                    Cell = new Vector2Int(6, 2),
                    Walk = new[] { new Vector2Int(6, 3) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sentinel",
                    Cell = new Vector2Int(8, 6),
                    Walk = new[] { new Vector2Int(7, 6), new Vector2Int(6, 6) },
                    WalkAt = 0.85f,
                    Dive = true,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(6, 1),
            AbilityAt = 0.7f,
            FromLook = new Vector2(6f, 4.8f),
            ToLook = new Vector2(6f, 5.6f),
            FromDistance = 17f,
            ToDistance = 15f,
            FromPitch = 47f,
            ToPitch = 43f,
            FromYaw = -7f,
            ToYaw = 5f,
            Aim = 1.3f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "e-extract",
            Seconds = 4.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "The President",
                    Cell = new Vector2Int(7, 8),
                    Walk = new[] { new Vector2Int(7, 9) },
                    WalkAt = 0.6f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sentinel",
                    Cell = new Vector2Int(6, 8),
                    Face = new Vector2(6f, 0f),
                },
                new Actor
                {
                    Team = Friendly,
                    Unit = "Blitz",
                    Cell = new Vector2Int(8, 8),
                    Face = new Vector2(8f, 0f),
                },
            },
            FromLook = new Vector2(7f, 8.2f),
            ToLook = new Vector2(7f, 8.8f),
            FromDistance = 15f,
            ToDistance = 13f,
            FromPitch = 58f,
            ToPitch = 53f,
            FromYaw = 12f,
            ToYaw = -4f,
            Aim = 1.3f,
            Move = Ease.Out,
        },

        // ---- New crew ----
        Portrait("p-sentinel", "Sentinel", 7, 4, 3.4f, 3.0f, -12f, 5f, 2.15f),
        Portrait("p-salvo", "Salvo", 6, 5, 3.35f, 2.95f, 10f, -6f, 2.15f),
        Portrait("p-breach", "Breach", 8, 4, 3.3f, 2.9f, -9f, 7f, 2.15f),
        Portrait("p-voltaic", "Voltaic", 7, 5, 3.35f, 2.95f, 8f, -5f, 2.15f),
        Portrait("p-farsight", "Farsight", 6, 4, 3.3f, 2.9f, -7f, 8f, 2.15f),
        Portrait("p-blitz", "Blitz", 8, 5, 3.3f, 2.9f, 9f, -7f, 2.15f),
        Portrait("p-outrider", "Outrider", 7, 4, 3.25f, 2.85f, -10f, 6f, 2.15f),

        new()
        {
            Name = "a-sentinel",
            Seconds = 5.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Sentinel",
                    Cell = new Vector2Int(6, 4),
                    Face = new Vector2(6f, 9f),
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(6, 8),
                    Walk = new[] { new Vector2Int(6, 7) },
                    WalkAt = 0.05f,
                    Face = new Vector2(6f, 0f),
                    HoldsFire = true,
                    ShootAt = 1.5f,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(6, 5),
            AbilityAt = 0.6f,
            FromLook = new Vector2(6f, 5.4f),
            ToLook = new Vector2(6f, 5.8f),
            FromDistance = 11f,
            ToDistance = 9.5f,
            FromPitch = 40f,
            ToPitch = 36f,
            FromYaw = 62f,
            ToYaw = 40f,
            Aim = 1.5f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a-salvo",
            Seconds = 5.6f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Salvo",
                    Cell = new Vector2Int(5, 4),
                    Face = new Vector2(5f, 0f),
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(5, 2),
                    Face = new Vector2(5f, 9f),
                    StartHealth = 0.2f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(5, 1),
                    Face = new Vector2(5f, 9f),
                    StartHealth = 0.2f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(6, 1),
                    Face = new Vector2(6f, 9f),
                    StartHealth = 0.15f,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(5, 3),
            AbilityAt = 0.7f,
            FromLook = new Vector2(5f, 2.4f),
            ToLook = new Vector2(5f, 2.0f),
            FromDistance = 14f,
            ToDistance = 12.5f,
            FromPitch = 42f,
            ToPitch = 37f,
            FromYaw = -104f,
            ToYaw = -82f,
            Aim = 1.5f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a-breach",
            Seconds = 5.4f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Breach",
                    Cell = new Vector2Int(6, 3),
                    Face = new Vector2(6f, 9f),
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(6, 6),
                    Face = new Vector2(6f, 0f),
                    StartHealth = 0.6f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(7, 6),
                    Face = new Vector2(7f, 0f),
                    StartHealth = 0.6f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Sniper",
                    Cell = new Vector2Int(5, 5),
                    Face = new Vector2(5f, 0f),
                    StartHealth = 0.6f,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(6, 9),
            AbilityAt = 0.8f,
            FromLook = new Vector2(6f, 5.2f),
            ToLook = new Vector2(6f, 6.0f),
            FromDistance = 14f,
            ToDistance = 12f,
            FromPitch = 46f,
            ToPitch = 41f,
            FromYaw = 22f,
            ToYaw = -10f,
            Aim = 1.5f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a-voltaic",
            Seconds = 5.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Voltaic",
                    Cell = new Vector2Int(7, 4),
                    Walk = new[] { new Vector2Int(7, 5) },
                    WalkAt = 0.05f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(6, 6),
                    Face = new Vector2(6f, 0f),
                    StartHealth = 0.3f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(8, 6),
                    Face = new Vector2(8f, 0f),
                    StartHealth = 0.3f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(9, 5),
                    Face = new Vector2(0f, 5f),
                    StartHealth = 0.3f,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(7, 5),
            AbilityAt = 1.3f,
            FromLook = new Vector2(7.4f, 5.4f),
            ToLook = new Vector2(7.6f, 5.6f),
            FromDistance = 12f,
            ToDistance = 10f,
            FromPitch = 48f,
            ToPitch = 42f,
            FromYaw = -20f,
            ToYaw = 10f,
            Aim = 1.5f,
            Move = Ease.Out,
        },
        new()
        {
            Name = "a-farsight",
            Seconds = 5.0f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Farsight",
                    Cell = new Vector2Int(6, 2),
                    Face = new Vector2(6f, 9f),
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(6, 4),
                    Face = new Vector2(6f, 0f),
                    StartHealth = 0.2f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(6, 5),
                    Face = new Vector2(6f, 0f),
                    StartHealth = 0.2f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Ramrod",
                    Cell = new Vector2Int(6, 6),
                    Face = new Vector2(6f, 0f),
                    StartHealth = 0.2f,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(6, 3),
            AbilityAt = 0.8f,
            FromLook = new Vector2(6f, 4.4f),
            ToLook = new Vector2(6f, 4.8f),
            FromDistance = 14f,
            ToDistance = 12.5f,
            FromPitch = 42f,
            ToPitch = 37f,
            FromYaw = 76f,
            ToYaw = 58f,
            Aim = 1.5f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a-blitz",
            Seconds = 5.4f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Blitz",
                    Cell = new Vector2Int(4, 3),
                    Face = new Vector2(8f, 6f),
                    HoldsFire = true,
                },
                // The landing cell stays clear: the game will not send a unit onto an occupied square.
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(7, 5),
                    Face = new Vector2(7f, 0f),
                    StartHealth = 0.3f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(7, 6),
                    Face = new Vector2(7f, 0f),
                    StartHealth = 0.3f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Sniper",
                    Cell = new Vector2Int(8, 5),
                    Face = new Vector2(0f, 5f),
                    StartHealth = 0.3f,
                    HoldsFire = true,
                },
            },
            Caster = 0,
            AbilityTarget = new Vector2Int(8, 6),
            AbilityAt = 0.7f,
            FromLook = new Vector2(5.6f, 4.4f),
            ToLook = new Vector2(8f, 6f),
            FromDistance = 14f,
            ToDistance = 11f,
            FromPitch = 46f,
            ToPitch = 40f,
            FromYaw = 22f,
            ToYaw = -10f,
            Aim = 1.5f,
            Move = Ease.InOut,
        },
        new()
        {
            Name = "a-outrider",
            Seconds = 5.4f,
            Cast = new[]
            {
                new Actor
                {
                    Team = Friendly,
                    Unit = "Outrider",
                    Cell = new Vector2Int(3, 4),
                    Walk = new[]
                    {
                        new Vector2Int(4, 4),
                        new Vector2Int(5, 4),
                        new Vector2Int(6, 4),
                        new Vector2Int(7, 4),
                    },
                    WalkAt = 0.5f,
                    ShootAt = 0.3f,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Soldier",
                    Cell = new Vector2Int(7, 6),
                    Face = new Vector2(7f, 0f),
                    StartHealth = 0.25f,
                    HoldsFire = true,
                },
                new Actor
                {
                    Team = Enemy,
                    Unit = "Commander",
                    Cell = new Vector2Int(8, 3),
                    Face = new Vector2(0f, 3f),
                    StartHealth = 0.25f,
                    HoldsFire = true,
                },
            },
            FromLook = new Vector2(4.5f, 4.4f),
            ToLook = new Vector2(7.4f, 4.6f),
            FromDistance = 12f,
            ToDistance = 11f,
            FromPitch = 44f,
            ToPitch = 40f,
            FromYaw = 26f,
            ToYaw = -14f,
            Aim = 1.5f,
            Move = Ease.Linear,
        },
    };

    public static string[] BeatNames()
    {
        string[] names = new string[Beats.Length];
        for (int i = 0; i < Beats.Length; i++)
            names[i] = Beats[i].Name;
        return names;
    }

    // Films every beat into Captures/Trailer/shots/<tag>/. Call in Play mode with a match live, then poll Finished.
    public static void CaptureAll(string tag) => Begin(tag, null);

    /// <summary>Films a subset of beats, by name, so one bad shot can be reshot on its own.</summary>
    public static void Capture(string tag, params string[] beatNames) => Begin(tag, beatNames);

    static void Begin(string tag, string[] filter)
    {
        if (Running)
        {
            LastError = "already running";
            return;
        }
        if (!Application.isPlaying)
        {
            LastError = "not in play mode";
            return;
        }
        if (GameLoop.Instance == null)
        {
            LastError = "no live GameLoop; start a match first";
            return;
        }

        Running = true;
        Finished = false;
        LastError = "";
        FramesWritten = 0;
        Log.Clear();

        GameObject runnerObject = new("TrailerStudioRunner")
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        runnerObject.AddComponent<Runner>().StartCoroutine(Run(tag, filter, runnerObject));
    }

    sealed class Runner : MonoBehaviour { }

    static IEnumerator Run(string tag, string[] filter, GameObject runnerObject)
    {
        string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
        string runDir = Path.Combine(projectRoot, "Captures", "Trailer", "shots", tag);
        LastRunDir = runDir;

        float savedTimeScale = Time.timeScale;
        float savedCaptureDelta = Time.captureDeltaTime;
        UniversalRenderPipelineAsset pipeline =
            UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline
            as UniversalRenderPipelineAsset;
        float savedRenderScale = pipeline != null ? pipeline.renderScale : 1f;

        Camera boardCamera = GameLoop.Instance != null ? GameLoop.Instance.TeamCamera : Camera.main;
        RenderTexture target = null;
        RenderTexture resolve = null;
        Camera studioCamera = null;
        Texture2D readback = null;
        Dictionary<Transform, Vector3> parked = new();

        try
        {
            // Capture must run at 1x or captureDeltaTime misreports beat length and the footage drifts from the edit.
            Time.timeScale = 1f;

            // The quality tier's render scale would be applied a second time into a camera target texture, landing the frame in a corner.
            if (pipeline != null)
                pipeline.renderScale = 1f;

            // URP copies the target's descriptor for its intermediate buffer, so an 8-bit target would clamp pre-tonemap colour and kill Bloom.
            target = new RenderTexture(FrameWidth, FrameHeight, 24, RenderTextureFormat.DefaultHDR)
            {
                antiAliasing = 1,
                name = "TrailerTargetHDR",
            };
            target.Create();
            resolve = new RenderTexture(FrameWidth, FrameHeight, 0, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1,
                name = "TrailerResolve",
            };
            resolve.Create();
            resolveTarget = resolve;
            readback = new Texture2D(FrameWidth, FrameHeight, TextureFormat.RGB24, mipChain: false);
            studioCamera = BuildStudioCamera(boardCamera, target);

            // Camera-facing effects must face the recording lens. Not done via GameLoop.TeamCamera, which would hand this camera to ImpactCamera and wipe its shake.
            GameLoop.devViewCameraOverride = studioCamera;

            // The camera hangs off the board camera so ImpactCamera shake still moves the shot; world-space poses are converted into its resting frame.
            restInverse =
                boardCamera != null
                    ? Matrix4x4.TRS(
                        boardCamera.transform.position,
                        boardCamera.transform.rotation,
                        Vector3.one
                    ).inverse
                    : Matrix4x4.identity;

            Directory.CreateDirectory(runDir);

            foreach (Beat beat in Beats)
            {
                if (filter != null && Array.IndexOf(filter, beat.Name) < 0)
                    continue;

                Status = $"staging {beat.Name}";
                yield return Drain(
                    RunBeat(beat, runDir, studioCamera, target, readback, parked),
                    beat.Name
                );
            }

            Status = "done";
        }
        finally
        {
            GameLoop.devViewCameraOverride = null;
            Time.captureDeltaTime = savedCaptureDelta;
            Time.timeScale = savedTimeScale;
            if (pipeline != null)
                pipeline.renderScale = savedRenderScale;
            RestoreParked(parked);
            ClearRibbons();
            ClearSmokeScreen();
            SetFogEnabled(true);

            if (studioCamera != null)
                UnityEngine.Object.Destroy(studioCamera.gameObject);
            resolveTarget = null;
            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
            if (resolve != null)
            {
                resolve.Release();
                UnityEngine.Object.Destroy(resolve);
            }
            if (readback != null)
                UnityEngine.Object.Destroy(readback);
            UnityEngine.Object.Destroy(runnerObject);

            Running = false;
            Finished = true;
        }
    }

    static IEnumerator Drain(IEnumerator routine, string label)
    {
        while (true)
        {
            bool moved;
            try
            {
                moved = routine.MoveNext();
            }
            catch (Exception exception)
            {
                Log.Add($"{label}: FAILED {exception.Message}");
                yield break;
            }
            if (!moved)
                yield break;
            yield return routine.Current;
        }
    }

    static IEnumerator RunBeat(
        Beat beat,
        string runDir,
        Camera studioCamera,
        RenderTexture target,
        Texture2D readback,
        Dictionary<Transform, Vector3> parked
    )
    {
        SetFogEnabled(beat.Fog);
        ClearRibbons();
        ClearSmokeScreen();

        if (beat.LiveMatch)
            ResetLiveDriver();

        // Beats share one live board, so rounds and bullets the previous beat left in flight must be cleared.
        CeaseFireEverywhere();

        Actor[] cast = beat.LiveMatch ? LiveCast() : beat.Cast;
        if (!beat.LiveMatch)
        {
            ValidateCells(beat);
            ParkAllUnits(parked);
        }

        GameObject[] staged = new GameObject[cast.Length];
        for (int i = 0; i < cast.Length; i++)
        {
            Actor actor = cast[i];
            if (beat.LiveMatch)
            {
                staged[i] = FindUnit(actor.Team, actor.Unit);
                continue;
            }
            GameObject unit = FindUnit(actor.Team, actor.Unit);
            if (unit == null)
            {
                Log.Add($"{beat.Name}: no {actor.Unit} on team {actor.Team}");
                yield break;
            }

            ReviveIfDead(unit, actor.Cell);
            PlaceUnit(unit.transform, actor.Cell, parked);
            if (actor.Face.x >= 0f)
                FaceTowards(unit.transform, CellToWorld(actor.Face));

            // Set unconditionally so a single-beat reshoot matches the same beat inside a full run.
            Health health = unit.GetComponent<Health>();
            if (health != null)
                health.DevSetHealth(health.MaxHealth * Mathf.Clamp01(actor.StartHealth));

            if (!string.IsNullOrEmpty(actor.Animation))
                unit.GetComponent<AnimationHandler>()?.PlayAnimation(actor.Animation);

            Shooting shooting = unit.GetComponent<Shooting>();
            if (shooting != null)
            {
                shooting.allowShooting = false;
                shooting.StandDown();
            }

            staged[i] = unit;
        }

        Physics.SyncTransforms();
        yield return null;
        yield return null;

        Ability ability = beat.Caster >= 0 ? staged[beat.Caster].GetComponent<Ability>() : null;
        Vector3 abilityWorld = GameLoop.gridCoordToWorld(beat.AbilityTarget);
        float abilityRadius =
            beat.Caster >= 0
                ? staged[beat.Caster].GetComponent<Movement>()?.unitData?.abilityRadius ?? 1.5f
                : 1.5f;
        int casterTeam =
            beat.Caster >= 0 ? cast[beat.Caster].Team : GameLoop.HostTeamIndex;
        Color casterColor = GameLoop.GetTeamColorForViewer(casterTeam);

        List<Coroutine> spawned = new();
        bool[] walked = new bool[cast.Length];
        bool[] fired = new bool[cast.Length];
        bool[] routed = new bool[cast.Length];
        bool[] telegraphed = new bool[cast.Length];

        List<string> telegraphs = new();

        float[] deathAt = new float[cast.Length];
        for (int i = 0; i < deathAt.Length; i++)
            deathAt[i] = -1f;
        PathRibbon[] ribbons = new PathRibbon[cast.Length];
        bool abilityFired = false;
        bool ribbonsStruck = false;

        void Tick(float since)
        {
            if (beat.LiveMatch)
                DriveLiveMatch(since);

            if (!ribbonsStruck && beat.RibbonsClearAt >= 0f && since >= beat.RibbonsClearAt)
            {
                ribbonsStruck = true;
                ClearRibbons();
            }

            if (!abilityFired && ability != null && beat.AbilityAt >= 0f && since >= beat.AbilityAt)
            {
                abilityFired = true;
                // Mirrors GameLoop.RunAbility, which is what an activation looks like on every peer.
                HitFlash.FlashTarget(staged[beat.Caster], 0.4f, 1.5f);
                ImpactShockwave.Spawn(
                    staged[beat.Caster].transform.position,
                    casterColor,
                    1.8f,
                    0.45f
                );
                spawned.Add(
                    ability.StartCoroutine(ability.RunAbility(abilityWorld, abilityRadius))
                );
                if (beat.SmokeFootprint)
                    spawned.Add(ability.StartCoroutine(DeploySmokeScreen(beat.AbilityTarget)));
            }

            for (int i = 0; i < cast.Length; i++)
            {
                Actor actor = cast[i];
                GameObject unit = staged[i];
                if (unit == null)
                    continue;

                if (
                    !walked[i]
                    && actor.WalkAt >= 0f
                    && actor.Walk.Length > 0
                    && since >= actor.WalkAt
                )
                {
                    walked[i] = true;
                    Movement movement = unit.GetComponent<Movement>();
                    if (movement != null)
                    {
                        List<Vector3> cells = new(actor.Walk.Length);
                        foreach (Vector2Int cell in actor.Walk)
                            cells.Add(GameLoop.gridCoordToWorld(cell));
                        spawned.Add(
                            movement.StartCoroutine(movement.MoveToCells(cells, actor.Dive))
                        );
                    }
                }

                if (deathAt[i] < 0f)
                {
                    Health pulse = unit.GetComponent<Health>();
                    if (pulse != null && !pulse.IsAlive)
                        deathAt[i] = since;
                }

                // Holding fire lasts until this unit's own turn to shoot, if it has one.
                if (actor.HoldsFire && (actor.ShootAt < 0f || since < actor.ShootAt))
                {
                    // StandDown, not just the flag: a firing cycle with a target empties the magazine without rechecking permission.
                    Shooting held = unit.GetComponent<Shooting>();
                    if (held != null && held.allowShooting)
                        held.StandDown();
                }

                if (!fired[i] && actor.ShootAt >= 0f && since >= actor.ShootAt)
                {
                    fired[i] = true;
                    Shooting shooting = unit.GetComponent<Shooting>();
                    if (shooting != null)
                    {
                        shooting.allowShooting = true;
                        shooting.StartShooting();
                    }
                }

                if (
                    !telegraphed[i]
                    && actor.AbilityPlanAt >= 0f
                    && actor.AbilityPlan.x >= 0
                    && since >= actor.AbilityPlanAt
                )
                {
                    telegraphed[i] = true;
                    string drawn = ShowAbilityPlan(
                        unit,
                        unit.transform.position,
                        GameLoop.gridCoordToWorld(actor.AbilityPlan)
                    );
                    telegraphs.Add(drawn ?? $"{actor.Unit}:DREW NOTHING");
                }

                if (
                    !routed[i]
                    && !ribbonsStruck
                    && actor.RouteAt >= 0f
                    && actor.Route.Length > 0
                    && since >= actor.RouteAt
                )
                {
                    routed[i] = true;
                    ribbons[i] = CreatePlanRibbon($"TrailerRibbon{i}", i);
                }

                if (ribbons[i] != null && !ribbonsStruck)
                {
                    float progress = Mathf.Clamp01(
                        (since - actor.RouteAt) / Mathf.Max(0.01f, actor.RouteSeconds)
                    );
                    int shown = Mathf.Clamp(
                        Mathf.CeilToInt(progress * actor.Route.Length),
                        0,
                        actor.Route.Length
                    );
                    List<Vector3> plan = new(shown + 1)
                    {
                        GameLoop.gridCoordToWorld(actor.Cell),
                    };
                    for (int step = 0; step < shown; step++)
                        plan.Add(GameLoop.gridCoordToWorld(actor.Route[step]));
                    ribbons[i].SetRoute(plan, null);
                }
            }
        }

        yield return CaptureSequence(
            Path.Combine(runDir, beat.Name),
            beat,
            target,
            readback,
            studioCamera,
            Tick
        );

        foreach (GameObject unit in staged)
        {
            if (unit == null)
                continue;
            Shooting shooting = unit.GetComponent<Shooting>();
            if (shooting != null)
            {
                shooting.StandDown();
                shooting.allowShooting = false;
            }
            unit.GetComponent<Ability>()?.ResetForRespawn();
        }
        ClearRibbons();
        ClearSmokeScreen();

        StringBuilder outcome = new();
        for (int i = 0; i < staged.Length; i++)
        {
            if (staged[i] == null)
                continue;
            Health health = staged[i].GetComponent<Health>();
            if (health == null)
                continue;
            string side = cast[i].Team == Friendly ? "blue" : "red";
            outcome.Append(
                health.IsAlive
                    ? $" {side}:{cast[i].Unit}={health.CurrentHealth:0}/{health.MaxHealth:0}"
                    : $" {side}:{cast[i].Unit}=DEAD@{deathAt[i]:0.00}s"
            );
        }

        Log.Add($"{beat.Name}: filmed {beat.Seconds:0.00}s,{outcome}");
        if (telegraphs.Count > 0)
            Log.Add($"{beat.Name} telegraphs: {string.Join(" ", telegraphs)}");
        if (beat.LiveMatch && PhaseLog.Count > 0)
            Log.Add($"{beat.Name} phases: {string.Join(" ", PhaseLog)}");
        if (beat.LiveMatch && PlanLog.Count > 0)
            Log.Add($"{beat.Name} plans: {string.Join(" ", PlanLog)}");
        Status = $"captured {beat.Name}";
        yield return null;
    }

    static IEnumerator CaptureSequence(
        string shotDir,
        Beat beat,
        RenderTexture target,
        Texture2D readback,
        Camera studioCamera,
        Action<float> onTick
    )
    {
        Directory.CreateDirectory(shotDir);
        foreach (string stale in Directory.GetFiles(shotDir, "*.jpg"))
            File.Delete(stale);

        StringBuilder manifest = new();
        manifest.AppendLine("frame,time_seconds,phase");

        Time.captureDeltaTime = CaptureStep;

        int written = 0;
        float clock = 0f;
        float total = beat.PreRoll + beat.Seconds;

        while (clock <= total)
        {
            float progress = Mathf.Clamp01(clock / Mathf.Max(0.01f, total));
            float shaped = Shape(beat.Move, progress);
            SetCameraPose(
                studioCamera,
                CellToWorld(Vector2.Lerp(beat.FromLook, beat.ToLook, shaped))
                    + (Vector3.up * beat.Aim),
                Mathf.Lerp(beat.FromDistance, beat.ToDistance, shaped),
                Mathf.Lerp(beat.FromPitch, beat.ToPitch, shaped),
                Mathf.Lerp(beat.FromYaw, beat.ToYaw, shaped)
            );

            if (clock >= beat.PreRoll && onTick != null)
            {
                // Guarded so a throwing beat costs only its own shot instead of hanging the shoot with the capture clock unrestored.
                try
                {
                    onTick(clock - beat.PreRoll);
                }
                catch (Exception tickException)
                {
                    Log.Add($"{beat.Name}: TICK THREW {tickException.Message}");
                    onTick = null;
                }
            }

            yield return new WaitForEndOfFrame();

            float shotTime = clock - beat.PreRoll;
            WriteFrame(target, readback, Path.Combine(shotDir, $"f{written:D4}.jpg"));
            manifest.AppendLine(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1:0.0000},{2}",
                    written,
                    shotTime,
                    shotTime < 0f ? "preroll" : "live"
                )
            );
            written++;
            FramesWritten++;

            clock += CaptureStep;
        }

        Time.captureDeltaTime = 0f;
        File.WriteAllText(Path.Combine(shotDir, "frames.csv"), manifest.ToString());
    }

    static float Shape(Ease ease, float t) =>
        ease switch
        {
            Ease.In => t * t,
            Ease.Out => 1f - ((1f - t) * (1f - t)),
            Ease.InOut => t * t * (3f - (2f * t)),
            _ => t,
        };

    // Through GameLoop.DevShowSmokeScreen so the round loop's vision pass decides which cells read as seen.
    static IEnumerator DeploySmokeScreen(Vector2Int center)
    {
        yield return new WaitForSeconds(Smoke.ThrowSeconds);

        List<Vector3> cells = new();
        for (int dx = -Smoke.FootprintRadius; dx <= Smoke.FootprintRadius; dx++)
        {
            for (int dy = -Smoke.FootprintRadius; dy <= Smoke.FootprintRadius; dy++)
                cells.Add(GameLoop.gridCoordToWorld(center + new Vector2Int(dx, dy)));
        }

        if (GameLoop.Instance != null)
            GameLoop.Instance.DevShowSmokeScreen(cells.ToArray());
    }

    static readonly List<PathRibbon> activeRibbons = new();

    static void ClearSmokeScreen()
    {
        if (GameLoop.Instance != null)
            GameLoop.Instance.DevHideSmokeScreen();
    }

    static PathRibbon CreatePlanRibbon(string name, int rosterSlot)
    {
        PathRibbon ribbon = PathRibbon.Create(null, name, rosterSlot);
        if (ribbon == null)
            return null;

        ribbon.SetSelected(true);
        activeRibbons.Add(ribbon);
        return ribbon;
    }

    static void ClearRibbons()
    {
        foreach (PathRibbon ribbon in activeRibbons)
        {
            if (ribbon == null)
                continue;
            ribbon.Clear();
            if (ribbon.gameObject != null)
                UnityEngine.Object.Destroy(ribbon.gameObject);
        }
        activeRibbons.Clear();

        foreach (GameObject telegraph in activeTelegraphs)
        {
            if (telegraph == null)
                continue;
            telegraph.SetActive(false);
            UnityEngine.Object.Destroy(telegraph);
        }
        activeTelegraphs.Clear();
    }

    static readonly List<GameObject> activeTelegraphs = new();

    // Built by the planning screen's own builder. Returns what the plan reads as, for the report.
    static string ShowAbilityPlan(GameObject unit, Vector3 start, Vector3 square)
    {
        UnitData data = unit != null ? unit.GetComponent<Movement>()?.unitData : null;
        if (data == null || !data.selectAbilitySquare)
            return null;

        GameObject host = PlanMovement.BuildAbilityPreview(
            null,
            unit,
            start,
            square,
            data,
            unit.GetComponent<Unit>()?.RosterSlot ?? 0,
            selected: true
        );
        if (host == null)
            return null;

        activeTelegraphs.Add(host);
        Vector2Int cell = GridSystem.ConvertToGridCoords(square);
        return $"{data.unitName}:{data.abilityName}->({cell.x},{cell.y})";
    }

    /// <summary>Resolve surface for the float camera target; see the note where it is created.</summary>
    static RenderTexture resolveTarget;
    static Matrix4x4 restInverse = Matrix4x4.identity;

    static void WriteFrame(RenderTexture target, Texture2D readback, string path)
    {
        RenderTexture readSource = target;
        if (resolveTarget != null)
        {
            Graphics.Blit(target, resolveTarget);
            readSource = resolveTarget;
        }

        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = readSource;
        readback.ReadPixels(new Rect(0, 0, FrameWidth, FrameHeight), 0, 0, recalculateMipMaps: false);
        readback.Apply(updateMipmaps: false);
        RenderTexture.active = previous;
        File.WriteAllBytes(path, readback.EncodeToJPG(JpegQuality));
    }

    static Camera BuildStudioCamera(Camera source, RenderTexture target)
    {
        GameObject cameraObject = new("TrailerStudioCamera")
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        Camera studio = cameraObject.AddComponent<Camera>();

        // Copied field by field: CopyFrom also carries the board camera's locked aspect and renders into one corner.
        if (source != null)
        {
            studio.clearFlags = source.clearFlags;
            studio.backgroundColor = source.backgroundColor;
            studio.cullingMask = source.cullingMask;
            studio.nearClipPlane = source.nearClipPlane;
            studio.farClipPlane = source.farClipPlane;
            studio.allowMSAA = source.allowMSAA;
            studio.depth = source.depth + 10f;
            cameraObject.transform.SetParent(source.transform, worldPositionStays: false);
        }
        studio.orthographic = false;
        studio.fieldOfView = 60f;
        studio.allowHDR = true;
        studio.rect = new Rect(0f, 0f, 1f, 1f);
        studio.targetTexture = target;
        studio.ResetAspect();

        UniversalAdditionalCameraData studioData =
            cameraObject.GetComponent<UniversalAdditionalCameraData>()
            ?? cameraObject.AddComponent<UniversalAdditionalCameraData>();
        studioData.renderType = CameraRenderType.Base;
        studioData.renderPostProcessing = true;
        studioData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        studioData.antialiasingQuality = AntialiasingQuality.High;
        studioData.renderShadows = true;

        UniversalAdditionalCameraData sourceData =
            source != null ? source.GetComponent<UniversalAdditionalCameraData>() : null;
        if (sourceData != null)
            studioData.volumeLayerMask = sourceData.volumeLayerMask;

        return studio;
    }

    static void SetCameraPose(Camera studio, Vector3 lookAt, float distance, float pitch, float yaw)
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 position = lookAt - (rotation * Vector3.forward * distance);

        if (studio.transform.parent == null)
        {
            studio.transform.SetPositionAndRotation(position, rotation);
            return;
        }

        Matrix4x4 local = restInverse * Matrix4x4.TRS(position, rotation, Vector3.one);
        studio.transform.localPosition = local.GetColumn(3);
        studio.transform.localRotation = local.rotation;
    }

    static Vector3 CellToWorld(Vector2 cell)
    {
        return new Vector3(
            GameLoop.gridBounds.xMin + (cell.x * GameLoop.cellSize),
            0f,
            GameLoop.gridBounds.yMin + (cell.y * GameLoop.cellSize)
        );
    }

    static Vector3 WorldForCell(Vector2Int cell, float height)
    {
        Vector3 world = GameLoop.gridCoordToWorld(cell);
        world.y = height;
        return world;
    }

    static void PlaceUnit(Transform unit, Vector2Int cell, Dictionary<Transform, Vector3> parked)
    {
        if (!parked.ContainsKey(unit))
            parked[unit] = unit.position;

        // Uses the unit's live-match height; the current y may be mid-leap or mid-death.
        unit.position = WorldForCell(cell, parked[unit].y);
    }

    // ---- Live match ------------------------------------------------------------------------

    static BotPlayer hostBrain;
    static int plannedRound = -1;
    static int dodgedRound = -1;
    static GameLoop.Phase? lastPhase;

    // Dev-mode planning resolves instantly, so the phase is held open this long with the host's plan drawn.
    public static float PlanHoldSeconds = 5.5f;

    // How long the held plan takes to appear, per unit.
    public static float PlanDrawSeconds = 0.85f;
    const float PlanStagger = 0.42f;

    static PathsDict heldPlans;
    static float planHoldUntil;
    static float planDrawFrom;

    sealed class HeldPlan
    {
        public GameObject Unit;
        public bool IsAbility;
        public List<Vector3> Path;
        public PathRibbon Ribbon;
        public float At;
        public bool Shown;
    }

    static readonly List<HeldPlan> heldDraw = new();

    static readonly List<string> PhaseLog = new();

    static readonly List<string> PlanLog = new();

    static void ResetLiveDriver()
    {
        hostBrain = null;
        plannedRound = -1;
        dodgedRound = -1;
        lastPhase = null;
        heldPlans = null;
        planHoldUntil = 0f;
        planDrawFrom = 0f;
        heldDraw.Clear();
        PhaseLog.Clear();
        PlanLog.Clear();
    }

    // Host plan only, ordered by roster slot.
    static void HoldPlanForDrawing(PathsDict plans)
    {
        heldDraw.Clear();
        if (plans == null)
            return;

        List<HeldPlan> pending = new();
        foreach (KeyValuePair<GameObject, (bool ability, List<Vector3> path)> plan in plans)
        {
            if (plan.Key == null || plan.Value.path == null || plan.Value.path.Count < 2)
                continue;
            pending.Add(
                new HeldPlan
                {
                    Unit = plan.Key,
                    IsAbility = plan.Value.ability,
                    Path = plan.Value.path,
                    At = plan.Key.GetComponent<Unit>()?.RosterSlot ?? 0,
                }
            );
        }

        pending.Sort((left, right) => left.At.CompareTo(right.At));
        for (int index = 0; index < pending.Count; index++)
        {
            pending[index].At = index * PlanStagger;
            heldDraw.Add(pending[index]);
        }
    }

    static void GrowPlanRibbons(float elapsed)
    {
        foreach (HeldPlan plan in heldDraw)
        {
            if (plan.Unit == null || elapsed < plan.At)
                continue;

            if (plan.IsAbility)
            {
                if (plan.Shown)
                    continue;
                plan.Shown = true;
                ShowAbilityPlan(plan.Unit, plan.Path[0], plan.Path[1]);
                continue;
            }

            if (plan.Ribbon == null)
            {
                int slot = plan.Unit.GetComponent<Unit>()?.RosterSlot ?? 0;
                plan.Ribbon = CreatePlanRibbon($"TrailerPlan{slot}", slot);
                if (plan.Ribbon == null)
                    continue;
            }

            float progress = Mathf.Clamp01(
                (elapsed - plan.At) / Mathf.Max(0.01f, PlanDrawSeconds)
            );
            int steps = plan.Path.Count - 1;
            int shown = Mathf.Clamp(Mathf.CeilToInt(progress * steps), 1, steps);
            plan.Ribbon.SetRoute(plan.Path.GetRange(0, shown + 1), null);
        }
    }

    static string DescribePlan(int round)
    {
        List<string> steps = new();
        List<string> abilities = new();
        foreach (HeldPlan plan in heldDraw)
        {
            if (!plan.IsAbility)
            {
                steps.Add((plan.Path.Count - 1).ToString());
                continue;
            }
            UnitData data = plan.Unit.GetComponent<Movement>()?.unitData;
            Vector2Int cell = GridSystem.ConvertToGridCoords(plan.Path[1]);
            abilities.Add($"{data?.abilityName ?? "ability"}->({cell.x},{cell.y})");
        }

        steps.Sort();
        steps.Reverse();
        string ability = abilities.Count > 0 ? string.Join("+", abilities) : "none";
        string cells = steps.Count > 0 ? string.Join("/", steps) : "0";
        return $"r{round}:routeCells={cells},ability={ability}";
    }

    static Actor[] LiveCast()
    {
        List<Actor> cast = new();
        for (int team = 0; team <= 1; team++)
        {
            foreach (GameObject unit in GameLoop.GetTeamUnits(team))
            {
                UnitData data = unit != null ? unit.GetComponent<Movement>()?.unitData : null;
                if (data != null)
                    cast.Add(new Actor { Team = team, Unit = data.unitName });
            }
        }
        return cast.ToArray();
    }

    // Drives the host seat with a second BotPlayer, dodge windows included, so both crews use identical reasoning.
    static void DriveLiveMatch(float since)
    {
        GameLoop loop = GameLoop.Instance;
        if (loop == null)
            return;

        GameLoop.Phase phase = GameLoop.currentPhase;
        int round = loop.RoundNumber;

        if (phase != lastPhase)
        {
            PhaseLog.Add($"r{round}:{phase}@{since:0.00}");
            lastPhase = phase;
        }

        if (phase == GameLoop.Phase.Planning && round != plannedRound)
        {
            if (heldPlans == null)
            {
                hostBrain ??= new BotPlayer(loop, GameLoop.HostTeamIndex);
                heldPlans = hostBrain.CreatePlanningContribution(round);
                HoldPlanForDrawing(heldPlans);
                PlanLog.Add(DescribePlan(round));
                planDrawFrom = since;
                planHoldUntil = since + PlanHoldSeconds;
                return;
            }

            GrowPlanRibbons(since - planDrawFrom);

            if (since >= planHoldUntil)
            {
                ClearRibbons();
                loop.DevSubmitPlansServer(heldPlans);
                heldPlans = null;
                plannedRound = round;
            }
        }
        else if (phase == GameLoop.Phase.Dodging && round != dodgedRound)
        {
            AnswerDodge();
            dodgedRound = round;
        }
    }

    // Alerted units are found by the alert badge the round loop shows above them.
    static void AnswerDodge()
    {
        GameObject[] units = GameLoop.GetTeamUnits(GameLoop.HostTeamIndex);
        GameObject[] enemies = GameLoop.GetTeamUnits(GameLoop.OpponentTeamIndex);

        for (int i = 0; i < units.Length; i++)
        {
            GameObject unit = units[i];
            if (unit == null || !unit.activeSelf)
                continue;
            Transform alert = unit.transform.Find("UnitCanvas/Alert");
            if (alert == null || !alert.gameObject.activeSelf)
                continue;

            Vector2Int from = GridSystem.ConvertToGridCoords(unit.transform.position);
            if (TryFindDive(from, enemies, out Vector2Int to))
                DevInput.SetDodgePath(GameLoop.HostTeamIndex, i, to.x, to.y);
        }

        DevInput.SubmitDodge();
    }

    static bool TryFindDive(Vector2Int from, GameObject[] enemies, out Vector2Int destination)
    {
        Vector2 away = Vector2.zero;
        foreach (GameObject enemy in enemies)
        {
            if (enemy == null || !enemy.activeSelf)
                continue;
            Vector2Int cell = GridSystem.ConvertToGridCoords(enemy.transform.position);
            Vector2 offset = new(from.x - cell.x, from.y - cell.y);
            float distance = offset.magnitude;
            if (distance > 0.01f)
                away += offset / (distance * distance);
        }

        // Two cells is the usual dive allowance; prefer the furthest legal step directly away.
        Vector2 heading = away.sqrMagnitude > 0.001f ? away.normalized : Vector2.up;
        for (int reach = 2; reach >= 1; reach--)
        {
            Vector2Int candidate = new(
                from.x + Mathf.RoundToInt(heading.x * reach),
                from.y + Mathf.RoundToInt(heading.y * reach)
            );
            if (
                candidate != from
                && GridSystem.IsCellInBounds(candidate)
                && !GameLoop.wallLayout.Contains(candidate)
            )
            {
                destination = candidate;
                return true;
            }
        }

        destination = from;
        return false;
    }

    static void ValidateCells(Beat beat)
    {
        void Check(Vector2Int cell, string what)
        {
            if (!GridSystem.IsCellInBounds(cell))
                Log.Add($"{beat.Name}: {what} ({cell.x},{cell.y}) is off the board");
            else if (GameLoop.wallLayout.Contains(cell))
                Log.Add($"{beat.Name}: {what} ({cell.x},{cell.y}) is a WALL");
        }

        void Walk(Vector2Int from, IReadOnlyList<Vector2Int> steps, string what)
        {
            Vector2Int at = from;
            foreach (Vector2Int step in steps)
            {
                Check(step, what);
                int distance = Mathf.Abs(step.x - at.x) + Mathf.Abs(step.y - at.y);
                if (distance != 1)
                {
                    Log.Add(
                        $"{beat.Name}: {what} ({at.x},{at.y})->({step.x},{step.y}) is "
                            + (distance == 2 && step.x != at.x && step.y != at.y
                                ? "DIAGONAL"
                                : $"{distance} cells")
                            + "; moves must be one orthogonal step"
                    );
                }
                at = step;
            }
        }

        foreach (Actor actor in beat.Cast)
        {
            Check(actor.Cell, $"{actor.Unit} start");
            Walk(actor.Cell, actor.Walk, $"{actor.Unit} walk");
            Walk(actor.Cell, actor.Route, $"{actor.Unit} route");

            // An ability may legitimately be aimed at a wall — a grenade clears the cell behind
            // it, smoke drops on top of it — so only the board's edge is an error here.
            if (actor.AbilityPlan.x >= 0 && !GridSystem.IsCellInBounds(actor.AbilityPlan))
            {
                Log.Add(
                    $"{beat.Name}: {actor.Unit} ability target "
                        + $"({actor.AbilityPlan.x},{actor.AbilityPlan.y}) is off the board"
                );
            }
        }

        foreach (Actor actor in beat.Cast)
        {
            foreach (Actor other in beat.Cast)
            {
                if (ReferenceEquals(actor, other))
                    continue;
                if (actor.Cell == other.Cell)
                    Log.Add($"{beat.Name}: {actor.Unit} and {other.Unit} share ({actor.Cell.x},{actor.Cell.y})");
                foreach (Vector2Int step in actor.Walk)
                {
                    if (step == other.Cell && other.Walk.Length == 0)
                        Log.Add($"{beat.Name}: {actor.Unit} walks through {other.Unit} at ({step.x},{step.y})");
                }
            }
        }
    }

    static void FaceTowards(Transform unit, Vector3 worldTarget)
    {
        Vector3 flat = worldTarget - unit.position;
        flat.y = 0f;
        if (flat.sqrMagnitude > 0.0001f)
            unit.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
    }

    // Parking a unit offstage does not stop it shooting, and bullets in flight belong to no unit.
    static void CeaseFireEverywhere()
    {
        for (int team = 0; team <= 1; team++)
        {
            foreach (GameObject unit in GameLoop.GetTeamUnits(team))
            {
                Shooting shooting = unit != null ? unit.GetComponent<Shooting>() : null;
                if (shooting == null)
                    continue;
                shooting.StandDown();
                shooting.allowShooting = false;
            }
        }

        foreach (Bullet bullet in UnityEngine.Object.FindObjectsByType<Bullet>(FindObjectsSortMode.None))
        {
            if (bullet != null)
                UnityEngine.Object.Destroy(bullet.gameObject);
        }
    }

    static void ParkAllUnits(Dictionary<Transform, Vector3> parked)
    {
        for (int team = 0; team <= 1; team++)
        {
            foreach (GameObject unit in GameLoop.GetTeamUnits(team))
            {
                if (unit == null || !unit.activeSelf)
                    continue;
                Transform unitTransform = unit.transform;
                if (!parked.ContainsKey(unitTransform))
                    parked[unitTransform] = unitTransform.position;
                unitTransform.position = OffstagePosition;
            }
        }
    }

    static void RestoreParked(Dictionary<Transform, Vector3> parked)
    {
        foreach (KeyValuePair<Transform, Vector3> entry in parked)
        {
            if (entry.Key != null)
                entry.Key.position = entry.Value;
        }
        parked.Clear();
    }

    static void ReviveIfDead(GameObject unit, Vector2Int cell)
    {
        Health health = unit.GetComponent<Health>();
        if (health == null || health.IsAlive)
            return;
        health.RespawnAt(WorldForCell(cell, 0f), unit.transform.rotation);
    }

    static GameObject FindUnit(int team, string unitName)
    {
        foreach (GameObject unit in GameLoop.GetTeamUnits(team))
        {
            if (unit == null)
                continue;
            UnitData data = unit.GetComponent<Movement>()?.unitData;
            if (data != null && string.Equals(data.unitName, unitName, StringComparison.OrdinalIgnoreCase))
                return unit;
        }
        return null;
    }

    static void SetFogEnabled(bool enabled)
    {
        try
        {
            DevInput.SetFog(enabled);
        }
        catch (Exception)
        {
            // Fog control is a convenience; a beat is still valid without it.
        }
    }
}
#endif
