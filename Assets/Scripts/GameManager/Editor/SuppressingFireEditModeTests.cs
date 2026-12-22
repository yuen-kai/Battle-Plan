using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[TestFixture]
[Category("SuppressingFire")]
public class SuppressingFireEditModeTests
{
    private const string SalvoDataPath = "Assets/UnitStats/Salvo.asset";
    private const string BulletPrefabPath = "Assets/Prefabs/Projectiles/BulletBlue.prefab";

    private static T GetConst<T>(string name)
    {
        FieldInfo field = typeof(SuppressingFire).GetField(
            name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
        );
        Assert.That(field, Is.Not.Null, $"SuppressingFire.{name} is missing.");
        return (T)field.GetValue(null);
    }

    [SetUp]
    public void UseTheConcourseTestBoard()
    {
        MapCatalog.SetActive(TestBoards.Concourse);
    }

    [TearDown]
    public void RestoreTheShippedBoard()
    {
        MatchOptions.Reset();
    }

    [Test]
    public void PiercingUsesSweptTransformMotionWithoutARigidbody()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BulletPrefabPath);
        Assert.That(prefab, Is.Not.Null, $"Could not load {BulletPrefabPath}.");

        GameObject instance = Object.Instantiate(prefab);
        try
        {
            Bullet bullet = instance.GetComponent<Bullet>();
            Vector3 velocity = Vector3.forward * 9f;

            bullet.Initialize(
                velocity,
                shotDamage: 5f,
                shotBackstabMultiplier: 1f,
                shotRange: 10f,
                shotBackstabAngle: 90f,
                damageableTeam: "RedTeam",
                authoritative: true,
                shotExplodesOnImpact: false,
                shotAoeRadius: 0f,
                shotPierces: true
            );

            Assert.That(bullet.pierces, Is.True);
            Assert.That(instance.GetComponent<Rigidbody>(), Is.Null);
            Assert.That(instance.GetComponentInChildren<SphereCollider>(), Is.Not.Null);

            FieldInfo launchVelocity = typeof(Bullet).GetField(
                "launchVelocity",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.That(
                launchVelocity,
                Is.Not.Null,
                "Bullet must retain its transform velocity while resolving swept impacts."
            );
            Assert.That((Vector3)launchVelocity.GetValue(bullet), Is.EqualTo(velocity));
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    [Test]
    public void FarsightIsTheOnlyNewUnitFiringPiercingRounds()
    {
        UnitData farsight = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/UnitStats/Farsight.asset");
        Assert.That(farsight, Is.Not.Null);
        Assert.That(
            farsight.bulletPierces,
            Is.True,
            "Farsight's whole kit is that its basic attack pierces."
        );
    }

    [Test]
    public void BarrageBulletsIgnoreEveryAdjacentWallNotJustTheAimedOne()
    {
        MethodInfo ignoreAdjacent = typeof(Bullet).GetMethod(
            "IgnoreAdjacentWalls",
            BindingFlags.Instance | BindingFlags.NonPublic
        );
        Assert.That(
            ignoreAdjacent,
            Is.Not.Null,
            "Suppressing Fire must ignore the full Moore neighborhood of walls around Salvo."
        );

        ParameterInfo[] fireParams = typeof(Shooting)
            .GetMethod(nameof(Shooting.FireBullet))
            ?.GetParameters();
        Assert.That(fireParams, Is.Not.Null);
        Assert.That(
            fireParams.Any(parameter => parameter.Name == "ignoreAdjacentWalls"),
            Is.True,
            "FireBullet must carry the adjacent-wall exception through host and client bullet creation."
        );
        Assert.That(
            fireParams.All(parameter => parameter.Name != "ignoredWallCell"),
            Is.True,
            "The single aimed-wall exception was replaced by ignoreAdjacentWalls."
        );
    }

    [Test]
    public void SalvoTargetsAnywhereOnTheBoardLikeBreach()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);
        UnitData breach = AssetDatabase.LoadAssetAtPath<UnitData>("Assets/UnitStats/Breach.asset");
        Assert.That(salvo, Is.Not.Null, $"Could not load {SalvoDataPath}.");
        Assert.That(breach, Is.Not.Null);

        Assert.That(salvo.selectAbilitySquare, Is.True);
        Assert.That(salvo.selectAbilityDirection, Is.EqualTo(breach.selectAbilityDirection));
        Assert.That(salvo.selectAbilityDirection, Is.False);
        Assert.That(salvo.abilitySquareRange, Is.EqualTo(breach.abilitySquareRange));
        Assert.That(salvo.responseDistLine, Is.EqualTo(breach.responseDistLine));
        Assert.That(salvo.CanTargetOwnCell, Is.False, "The caster's own cell names no direction.");
    }

    [Test]
    public void AnyOtherSquareOnTheBoardIsAValidBarrageAim()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);
        Assert.That(salvo, Is.Not.Null);
        Vector2Int start = new(0, 0);

        Assert.That(
            PlanMovement.ValidateAbilityTarget(
                salvo,
                start,
                new Vector2Int(GridSystem.ColumnCount - 1, GridSystem.RowCount - 1),
                isInBounds: true,
                isWall: false
            ),
            Is.EqualTo(AbilityTargetValidationReason.Valid),
            "The far corner is a legal aim."
        );
        Assert.That(
            PlanMovement.ValidateAbilityTarget(salvo, start, new Vector2Int(3, 1), true, true),
            Is.EqualTo(AbilityTargetValidationReason.Valid),
            "A wall cell is only a direction anchor."
        );
        Assert.That(
            PlanMovement.ValidateAbilityTarget(salvo, start, start, true, false),
            Is.EqualTo(AbilityTargetValidationReason.AimedAtOwnCell)
        );
    }

    [Test]
    public void BarrageDirectionPointsFlatAtTheChosenSquare()
    {
        Vector3 origin = new(1f, 0.9f, 1f);
        Vector3 square = new(4f, 0f, 5f);

        Vector3 direction = SuppressingFire.ResolveBarrageDirection(origin, square);
        Assert.That(direction.y, Is.Zero);
        Assert.That(Vector3.Distance(direction, new Vector3(0.6f, 0f, 0.8f)), Is.LessThan(1e-4f));
        Assert.That(
            SuppressingFire.ResolveBarrageDirection(origin, new Vector3(1f, 0f, 1f)),
            Is.EqualTo(Vector3.zero)
        );
    }

    [Test]
    public void TheBarragePrefersAClearLaneWhenTheBotPicksAnAim()
    {
        GameObject host = new("SuppressingFireLineOfFireProbe");
        try
        {
            Assert.That(
                host.AddComponent<SuppressingFire>().LineOfFire,
                Is.EqualTo(AbilityLineOfFire.Preferred)
            );
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void SalvosReloadIsEffectivelySeamless()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);

        Assert.That(salvo, Is.Not.Null, $"Could not load {SalvoDataPath}.");
        Assert.That(salvo.reloadTime, Is.InRange(0f, 0.1f));
    }

    [Test]
    public void TheBarrageIsGenuinelyWiderThanSalvosOrdinaryFire()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);
        Assert.That(salvo, Is.Not.Null, $"Could not load {SalvoDataPath}.");

        float spread = GetConst<float>("BarrageSpreadDegrees");
        int shots = GetConst<int>("BarrageShots");
        float secondsBetween = GetConst<float>("SecondsBetweenShots");

        Assert.That(
            spread,
            Is.GreaterThan(salvo.bulletSpread),
            "'A wide barrage' has to be wider than this unit's normal shooting, or the ability "
                + "is indistinguishable from holding the trigger down."
        );
        Assert.That(shots, Is.GreaterThanOrEqualTo(8), "A barrage is still a burst, not a few shots.");
        Assert.That(secondsBetween, Is.GreaterThan(0f));
        Assert.That(
            salvo.bulletRange,
            Is.GreaterThan(0f),
            "Barrage shots inherit ordinary bullet range."
        );

        float duration =
            shots * secondsBetween
            + GetConst<float>("WindUpSeconds")
            + GetConst<float>("RecoverySeconds");
        Assert.That(duration, Is.GreaterThanOrEqualTo(5f));

        Assert.That(
            secondsBetween,
            Is.GreaterThanOrEqualTo(0.08f),
            "Barrage cadence was tuned down deliberately; do not speed it back up without the designer."
        );
    }

    [Test]
    public void TheWindUpIsLongEnoughToBeInterruptedOnPurpose()
    {
        float windUp = GetConst<float>("WindUpSeconds");
        Assert.That(windUp, Is.GreaterThanOrEqualTo(0.25f));
        Assert.That(
            windUp,
            Is.LessThan(DashRush.KnockbackStunSeconds + 0.5f),
            "A wind-up much longer than the stun that interrupts it would be unreactable."
        );
    }

    [Test]
    public void ConePreview_MatchesTheBarrageEnvelope()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);
        Assert.That(salvo, Is.Not.Null);

        Mesh mesh = SuppressingFire.BuildConeMesh(
            SuppressingFire.BarrageSpreadDegrees,
            salvo.bulletRange
        );
        Assert.That(mesh, Is.Not.Null);
        Assert.That(mesh.vertexCount, Is.EqualTo(26), "Apex plus 25 arc samples.");

        float range = salvo.bulletRange * GameLoop.cellSize;
        Assert.That(mesh.vertices[0], Is.EqualTo(Vector3.zero));

        Vector3 left = mesh.vertices[1];
        Vector3 right = mesh.vertices[^1];
        Assert.That(left.magnitude, Is.EqualTo(range).Within(0.001f));
        Assert.That(right.magnitude, Is.EqualTo(range).Within(0.001f));

        float halfAngle = SuppressingFire.BarrageSpreadDegrees;
        Assert.That(
            Vector3.Angle(Vector3.forward, left),
            Is.EqualTo(halfAngle).Within(0.05f)
        );
        Assert.That(
            Vector3.Angle(Vector3.forward, right),
            Is.EqualTo(halfAngle).Within(0.05f)
        );
    }

    [Test]
    public void PlanningPreview_DrawsAConeInsteadOfALine()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);
        Assert.That(salvo, Is.Not.Null);
        Assert.That(salvo.unitModel, Is.Not.Null);

        GameObject caster = Object.Instantiate(salvo.unitModel);
        caster.transform.position =
            GameLoop.gridCoordToWorld(new Vector2Int(5, 5))
            + Helper.heightOffset(caster.transform);
        try
        {
            Vector3 start = GameLoop.gridCoordToWorld(new Vector2Int(5, 5));
            Vector3 square = GameLoop.gridCoordToWorld(new Vector2Int(6, 5));
            GameObject preview = PlanMovement.BuildAbilityPreview(
                null,
                caster,
                start,
                square,
                salvo,
                rosterSlot: 0,
                selected: true
            );
            try
            {
                Assert.That(
                    preview.GetComponentInChildren<MeshFilter>(),
                    Is.Not.Null,
                    "Suppressing Fire must preview as a cone mesh, not a line laser."
                );
                Assert.That(
                    preview.GetComponent<LineRenderer>(),
                    Is.Null,
                    "The old responseDistLine laser must not draw for Salvo anymore."
                );
            }
            finally
            {
                Object.DestroyImmediate(preview);
            }
        }
        finally
        {
            Object.DestroyImmediate(caster);
        }
    }

    [Test]
    public void PlanningPreview_AimsTheConeAtAFarOffDiagonalSquare()
    {
        UnitData salvo = AssetDatabase.LoadAssetAtPath<UnitData>(SalvoDataPath);
        Assert.That(salvo, Is.Not.Null);

        GameObject caster = Object.Instantiate(salvo.unitModel);
        Vector3 start = GameLoop.gridCoordToWorld(new Vector2Int(2, 2));
        caster.transform.position = start + Helper.heightOffset(caster.transform);
        try
        {
            Vector3 square = GameLoop.gridCoordToWorld(new Vector2Int(8, 5));
            GameObject preview = PlanMovement.BuildAbilityPreview(
                null,
                caster,
                start,
                square,
                salvo,
                rosterSlot: 0,
                selected: true
            );
            try
            {
                MeshFilter cone = preview.GetComponentInChildren<MeshFilter>();
                Assert.That(cone, Is.Not.Null, "A non-adjacent aim still previews as a cone.");
                Assert.That(preview.GetComponentInChildren<LineRenderer>(), Is.Null);

                Vector3 expected = SuppressingFire.ResolveBarrageDirection(
                    caster.transform.position,
                    square
                );
                Assert.That(
                    Vector3.Angle(cone.transform.forward, expected),
                    Is.LessThan(0.5f),
                    "The cone must point where the barrage will fire."
                );
            }
            finally
            {
                Object.DestroyImmediate(preview);
            }
        }
        finally
        {
            Object.DestroyImmediate(caster);
        }
    }
}
