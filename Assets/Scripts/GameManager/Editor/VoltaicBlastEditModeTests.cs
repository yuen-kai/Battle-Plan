using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

[TestFixture]
[Category("ArcSurge")]
public class VoltaicBlastEditModeTests
{
    private const string WallPrefabPath = "Assets/Prefabs/Map/Wall.prefab";
    private const string VoltaicDataPath = "Assets/UnitStats/Voltaic.asset";
    private const string VoltaicPrefabPath = "Assets/Prefabs/Units/Voltaic.prefab";
    private const string BlueTeamTag = "BlueTeam";
    private const string RedTeamLayer = "RedTeam";
    private const float Radius = 4f;
    private const float FullDamage = 130f;
    private const float OuterDamage = 70f;
    private const float StartingHealth = 200f;
    private const float Tolerance = 0.001f;

    private readonly List<GameObject> spawnedObjects = new();
    private GameObject networkManagerHost;

    [SetUp]
    public void SetUp()
    {
        networkManagerHost = new GameObject("VoltaicBlastEditModeTestsNetworkManager");
        SetSingleton(networkManagerHost.AddComponent<NetworkManager>());
    }

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject spawned in spawnedObjects)
        {
            if (spawned != null)
                Object.DestroyImmediate(spawned);
        }
        spawnedObjects.Clear();

        SetSingleton(null);
        Object.DestroyImmediate(networkManagerHost);
    }

    [Test]
    public void VoltaicData_RadiusIsFourCells()
    {
        UnitData data = AssetDatabase.LoadAssetAtPath<UnitData>(VoltaicDataPath);
        Assert.That(data, Is.Not.Null, $"Could not load {VoltaicDataPath}.");
        Assert.That(data.abilityRadius, Is.EqualTo(Radius).Within(Tolerance));
    }

    [Test]
    public void VoltaicPrefab_OuterRingIsOneCellAtSniperAndSeventyDamage()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VoltaicPrefabPath);
        Assert.That(prefab, Is.Not.Null, $"Could not load {VoltaicPrefabPath}.");
        ArcSurge ability = prefab.GetComponentInChildren<ArcSurge>(true);
        Assert.That(ability, Is.Not.Null);

        SerializedObject serialized = new(ability);
        Assert.That(serialized.FindProperty("outerRingCells").floatValue, Is.EqualTo(1f).Within(Tolerance));
        Assert.That(ArcSurge.InnerRingDamage, Is.EqualTo(FullDamage));
        Assert.That(ArcSurge.OuterRingDamage, Is.EqualTo(OuterDamage));
    }

    [Test]
    public void LineOfFire_IsIrrelevantBecauseWallsDoNotBlock()
    {
        Assert.That(CreateCaster(Vector3.zero).LineOfFire, Is.EqualTo(AbilityLineOfFire.Irrelevant));
    }

    [Test]
    public void ResolveTargets_ReachesAnEnemyBehindAWall()
    {
        Vector3 center = new(5000f, 0f, 5000f);
        ArcSurge arcSurge = CreateCaster(center);
        SpawnWall(center + Vector3.right * GameLoop.cellSize);
        GameObject hidden = CreateEnemy(center + Vector3.right * 2f * GameLoop.cellSize);

        Physics.SyncTransforms();

        Assert.That(arcSurge.ResolveTargets(center, Radius), Contains.Item(hidden));
    }

    [TestCase(2, 1, 78f)]
    [TestCase(4, 1, 42f)]
    [TestCase(4, 2, 42f)]
    public void ApplyZap_WallsReduceDamageOnceAndKeepFullStun(int distance, int walls, float damage)
    {
        Vector3 center = new(5200f, 0f, 5200f);
        ArcSurge surge = CreateCaster(center);
        for (int x = 1; x <= walls; x++)
            SpawnWall(center + CellOffset(x, 0));
        GameObject target = CreateZapTarget("BehindWall", center + CellOffset(distance, 0));
        Physics.SyncTransforms();

        surge.ApplyZap(new List<GameObject> { target }, center, Radius);

        Assert.That(target.GetComponent<Health>().CurrentHealth, Is.EqualTo(StartingHealth - damage).Within(Tolerance));
        Assert.That(target.GetComponent<Unit>().IsStunned, Is.True);
    }

    [Test]
    public void ResolveTargets_EnemyShieldStillBlocksEvenWithAWallInTheWay()
    {
        Vector3 center = new(5500f, 0f, 5500f);
        ArcSurge arcSurge = CreateCaster(center);
        SetTeamIndex(arcSurge.gameObject.AddComponent<Unit>(), GameLoop.HostTeamIndex);
        SpawnWall(center + Vector3.right * GameLoop.cellSize);

        GameObject shielded = CreateEnemy(center + Vector3.right * 3f * GameLoop.cellSize);
        shielded.AddComponent<Unit>();
        GameObject shield = new("VoltaicBlastShield")
        {
            layer = LayerMask.NameToLayer(ShieldRush.RedShieldLayerName),
        };
        shield.transform.SetParent(shielded.transform, false);
        shield.transform.position = center + Vector3.right * 2f * GameLoop.cellSize;
        shield.AddComponent<BoxCollider>().size = new Vector3(0.2f, 2f, 1f);

        Physics.SyncTransforms();

        List<GameObject> targets = arcSurge.ResolveTargets(
            center,
            Radius,
            out List<ArcSurge.BlockedStrike> blocked
        );
        Assert.That(targets.Contains(shielded), Is.False);
        Assert.That(blocked.Count, Is.EqualTo(1));
        Assert.That(blocked[0].ShieldOwner, Is.EqualTo(shielded));
    }

    [Test]
    public void ResolveTargets_ReachesTheFourCellBoundaryButNotBeyond()
    {
        Vector3 center = new(6000f, 0f, 6000f);
        ArcSurge arcSurge = CreateCaster(center);
        GameObject edge = CreateEnemy(center + CellOffset(4, 0));
        GameObject diagonalEdge = CreateEnemy(center + CellOffset(-2, 3));
        GameObject outside = CreateEnemy(center + CellOffset(1, -4));
        GameObject corner = CreateEnemy(center + CellOffset(-3, -3));

        Physics.SyncTransforms();

        List<GameObject> targets = arcSurge.ResolveTargets(center, Radius);
        Assert.That(targets, Contains.Item(edge));
        Assert.That(targets, Contains.Item(diagonalEdge));
        Assert.That(targets.Contains(outside), Is.False);
        Assert.That(targets.Contains(corner), Is.False);
    }

    [TestCase(0, 0, FullDamage)]
    [TestCase(1, 0, FullDamage)]
    [TestCase(3, 0, FullDamage)]
    [TestCase(2, 2, FullDamage)]
    [TestCase(3, 1, OuterDamage)]
    [TestCase(2, 3, OuterDamage)]
    [TestCase(4, 0, OuterDamage)]
    public void DamageAt_InnerRingInsideThreeCellsAndOuterRingBeyond(int x, int y, float expected)
    {
        Vector3 center = new(6500f, 0f, 6500f);
        ArcSurge arcSurge = CreateCaster(center);
        Assert.That(
            arcSurge.DamageAt(center, center + CellOffset(x, y), Radius),
            Is.EqualTo(expected).Within(Tolerance)
        );
    }

    [Test]
    public void ApplyZap_OuterRingTargetTakesReducedDamageAndAFullStun()
    {
        Vector3 center = new(7000f, 0f, 7000f);
        ArcSurge arcSurge = CreateCaster(center);
        GameObject inner = CreateZapTarget("VoltaicInnerTarget", center + CellOffset(0, 3));
        GameObject outer = CreateZapTarget("VoltaicOuterTarget", center + CellOffset(4, 0));

        arcSurge.ApplyZap(new List<GameObject> { inner, outer }, center, Radius);

        Assert.That(
            inner.GetComponent<Health>().CurrentHealth,
            Is.EqualTo(StartingHealth - FullDamage).Within(Tolerance)
        );
        Assert.That(
            outer.GetComponent<Health>().CurrentHealth,
            Is.EqualTo(StartingHealth - OuterDamage).Within(Tolerance)
        );
        Assert.That(inner.GetComponent<Unit>().IsStunned, Is.True);
        Assert.That(outer.GetComponent<Unit>().IsStunned, Is.True);
    }

    private static Vector3 CellOffset(int x, int y)
    {
        return new Vector3(x, 0f, y) * GameLoop.cellSize;
    }

    private ArcSurge CreateCaster(Vector3 position)
    {
        GameObject caster = new("VoltaicBlastCaster");
        spawnedObjects.Add(caster);
        caster.tag = BlueTeamTag;
        caster.transform.position = position;
        return caster.AddComponent<ArcSurge>();
    }

    private void SpawnWall(Vector3 position)
    {
        GameObject wallPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WallPrefabPath);
        Assert.That(wallPrefab, Is.Not.Null, $"Could not load {WallPrefabPath}.");
        GameObject wall = Object.Instantiate(wallPrefab, position, Quaternion.identity);
        spawnedObjects.Add(wall);
        wall.transform.position += Helper.heightOffset(wall.transform);
    }

    private GameObject CreateEnemy(Vector3 position)
    {
        GameObject enemy = new($"VoltaicBlastEnemy_{spawnedObjects.Count}");
        spawnedObjects.Add(enemy);
        enemy.transform.position = position;
        enemy.AddComponent<SphereCollider>();
        enemy.layer = LayerMask.NameToLayer(RedTeamLayer);
        return enemy;
    }

    private GameObject CreateZapTarget(string name, Vector3 position)
    {
        GameObject target = new(name);
        spawnedObjects.Add(target);
        target.transform.position = position;

        Health health = target.AddComponent<Health>();
        Unit unit = target.AddComponent<Unit>();
        target.AddComponent<Movement>();
        target.AddComponent<Shooting>();

        SetIsServer(health, true);
        SetIsServer(unit, true);
        SetNetworkValue(health, "currentHealth", StartingHealth);
        return target;
    }

    private static void SetTeamIndex(Unit unit, int teamIndex)
    {
        SetNetworkValue(unit, "teamIndex", teamIndex);
    }

    private static void SetNetworkValue<T>(object owner, string fieldName, T value)
    {
        FieldInfo field = owner.GetType().GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic
        );
        Assert.That(field, Is.Not.Null, $"Missing {owner.GetType().Name}.{fieldName} field.");
        ((NetworkVariable<T>)field.GetValue(owner)).Value = value;
    }

    private static void SetIsServer(NetworkBehaviour behaviour, bool value)
    {
        PropertyInfo property = typeof(NetworkBehaviour).GetProperty(
            "IsServer",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );
        Assert.That(property, Is.Not.Null, "Missing NetworkBehaviour.IsServer property.");
        property.SetValue(behaviour, value);
    }

    private static void SetSingleton(NetworkManager manager)
    {
        PropertyInfo property = typeof(NetworkManager).GetProperty(
            "Singleton",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
        );
        Assert.That(property, Is.Not.Null, "Missing NetworkManager.Singleton property.");
        property.SetValue(null, manager);
    }
}
