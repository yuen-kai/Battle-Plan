using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[TestFixture]
[Category("WallCornerPeek")]
public class WallCornerPeekEditModeTests
{
    private const string WallPrefabPath = "Assets/Prefabs/Map/Wall.prefab";
    private const string ColliderMeshPath = "Assets/Prefabs/Map/WallColliderOctagon.asset";
    private const string BlueBulletPrefabPath = "Assets/Prefabs/Projectiles/BulletBlue.prefab";
    private const string RedBulletPrefabPath = "Assets/Prefabs/Projectiles/BulletRed.prefab";
    private const float CornerChamferWorld = 0.4f;
    private const float Tolerance = 0.001f;
    private static readonly Vector3 TestCenter = new(1000f, 0f, 1000f);

    private GameObject wall;
    private float bulletCollisionRadius;

    [SetUp]
    public void SetUp()
    {
        MapCatalog.SetActive(TestBoards.Concourse);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WallPrefabPath);
        Assert.That(prefab, Is.Not.Null, $"Could not load {WallPrefabPath}.");
        wall = Object.Instantiate(prefab, TestCenter, Quaternion.identity);
        bulletCollisionRadius = GetProjectileCollisionRadius(BlueBulletPrefabPath);
        Assert.That(
            GetProjectileCollisionRadius(RedBulletPrefabPath),
            Is.EqualTo(bulletCollisionRadius).Within(Tolerance),
            "Both teams must use the same projectile clearance."
        );
        Physics.SyncTransforms();
    }

    [TearDown]
    public void TearDown()
    {
        if (wall != null)
            Object.DestroyImmediate(wall);
        MatchOptions.Reset();
    }

    [Test]
    public void WallCollider_IsAFullFaceChamferedOctagonalPrism()
    {
        Assert.That(wall.GetComponent<BoxCollider>(), Is.Null);

        MeshCollider collider = wall.GetComponent<MeshCollider>();
        Assert.That(collider, Is.Not.Null);
        Assert.That(collider.convex, Is.True);
        Assert.That(collider.isTrigger, Is.False);
        Assert.That(collider.sharedMesh, Is.Not.Null);
        Assert.That(wall.layer, Is.EqualTo(LayerMask.NameToLayer("Walls")));
        Assert.That(wall.transform.localScale.x, Is.EqualTo(GameLoop.cellSize).Within(Tolerance));
        Assert.That(wall.transform.localScale.z, Is.EqualTo(GameLoop.cellSize).Within(Tolerance));
        Assert.That(bulletCollisionRadius, Is.EqualTo(0.25f).Within(Tolerance));
        Assert.That(
            AssetDatabase.GetAssetPath(collider.sharedMesh),
            Is.EqualTo(ColliderMeshPath)
        );

        Mesh mesh = collider.sharedMesh;
        Assert.That(mesh.vertexCount, Is.EqualTo(16));
        Assert.That(mesh.bounds.size.x, Is.EqualTo(1f).Within(Tolerance));
        Assert.That(mesh.bounds.size.y, Is.EqualTo(1f).Within(Tolerance));
        Assert.That(mesh.bounds.size.z, Is.EqualTo(1f).Within(Tolerance));

        float expectedInner = 0.5f - CornerChamferWorld / GameLoop.cellSize;
        Assert.That(
            mesh.vertices.Any(vertex =>
                Mathf.Abs(Mathf.Abs(vertex.x) - 0.5f) <= Tolerance
                && Mathf.Abs(Mathf.Abs(vertex.z) - expectedInner) <= Tolerance
            ),
            Is.True,
            "The octagon should retain full-width faces and trim only its corners."
        );
        Assert.That(
            mesh.vertices.Any(vertex =>
                Mathf.Abs(Mathf.Abs(vertex.x) - 0.5f) <= Tolerance
                && Mathf.Abs(Mathf.Abs(vertex.z) - 0.5f) <= Tolerance
            ),
            Is.False,
            "No collider vertex should retain a square corner."
        );
    }

    [Test]
    public void WallCollider_BlocksStraightShotsButAllowsSingleCornerPeeks()
    {
        Vector3 straightStart = TestCenter + Vector3.left * GameLoop.cellSize;
        Vector3 straightEnd = TestCenter + Vector3.right * GameLoop.cellSize;
        Assert.That(
            SphereCastHitsWall(straightStart, straightEnd),
            Is.True,
            "Straight fire through the wall face must remain blocked."
        );

        Vector3 diagonalStart = TestCenter + Vector3.left * GameLoop.cellSize;
        Vector3 diagonalEnd = TestCenter + Vector3.forward * GameLoop.cellSize;
        Assert.That(
            SphereCastHitsWall(diagonalStart, diagonalEnd),
            Is.False,
            "A bullet-sized projectile should clear one chamfered wall corner diagonally."
        );
    }

    [Test]
    public void WallCollider_ShallowCornerLaneUsesProjectileClearanceNotThinRay()
    {
        Vector3 start = TestCenter + Vector3.back * (2f * GameLoop.cellSize);
        Vector3 end = TestCenter + (Vector3.right + Vector3.forward) * GameLoop.cellSize;

        Assert.That(
            RaycastHitsWall(start, end),
            Is.False,
            "This fixture must exercise a lane that a zero-radius targeting ray can clear."
        );
        Assert.That(
            SphereCastHitsWall(start, end),
            Is.True,
            "Targeting must reject a chamfer lane that the real projectile radius cannot clear."
        );
    }

    [Test]
    public void PeekMuzzle_GivesAGrazingCornerShotMoreRoom()
    {
        Vector3 shooter = TestCenter + Vector3.back * GameLoop.cellSize;
        Vector3 enemy = TestCenter + Vector3.right * GameLoop.cellSize;
        Vector3 muzzle = shooter + Shooting.PeekOffset(Shooting.PackPeek(Vector2Int.right));

        Assert.That(SphereCastHitsWall(shooter, enemy), Is.False);
        bulletCollisionRadius += 0.35f;
        Assert.That(SphereCastHitsWall(shooter, enemy), Is.True);
        Assert.That(SphereCastHitsWall(muzzle, enemy), Is.False);
    }

    [TestCase("Breach", "Torso", "ThighL")]
    [TestCase("Soldier", "Battle Plan character soldier rifle", "Battle Plan character blue soldier")]
    public void PeekPose_KeepsTheLegsUprightAndReturnsToRest(string unit, string upper, string planted)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        GameObject body = Object.Instantiate(
            AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Units/{unit}.prefab")
        );
        try
        {
            System.Type type = typeof(Shooting).Assembly.GetType("HitReactionDriver");
            Component driver = body.AddComponent(type);
            Transform Find(string name) =>
                body.GetComponentsInChildren<Transform>(true).First(part => part.name == name);
            void Pose(Vector3 side)
            {
                type.GetField("peekTarget", Hidden).SetValue(driver, side);
                type.GetField("peekPose", Hidden).SetValue(driver, side);
                type.GetMethod("LateUpdate", Hidden).Invoke(driver, null);
            }

            Vector3 restUpper = Find(upper).localPosition;
            Quaternion restTurn = Find(upper).localRotation;
            Quaternion restLegs = Find(planted).rotation;
            type.GetMethod("SetPeek", Hidden).Invoke(driver, new object[] { Vector2Int.right });

            Pose(Vector3.right);
            Vector3 posed = Find(upper).position;
            Quaternion posedTurn = Find(upper).rotation;
            for (int frame = 0; frame < 60; frame++)
                Pose(Vector3.right);

            Assert.That(Vector3.Distance(Find(upper).position, posed), Is.LessThan(Tolerance));
            Assert.That(Quaternion.Angle(Find(upper).rotation, posedTurn), Is.LessThan(0.1f));
            Assert.That(Quaternion.Angle(Find(planted).rotation, restLegs), Is.LessThan(0.1f));

            Pose(Vector3.zero);
            Assert.That(Vector3.Distance(Find(upper).localPosition, restUpper), Is.LessThan(Tolerance));
            Assert.That(Quaternion.Angle(Find(upper).localRotation, restTurn), Is.LessThan(0.1f));
        }
        finally
        {
            Object.DestroyImmediate(body);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ExactDiagonal_PeeksEvenWhenTheTargetHugsTheOppositeWall(bool targetHasWall)
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        Vector2Int cell = new(1, 1);
        Assert.That(GameLoop.wallLayout.Contains(cell + Vector2Int.up), Is.False);
        List<GameObject> made = new();
        List<Vector2Int> registered = new();
        GameObject Unit(Vector2Int at, string layer)
        {
            GameObject unit = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Units/Soldier.prefab")
            );
            made.Add(unit);
            foreach (Transform part in unit.GetComponentsInChildren<Transform>(true))
                part.gameObject.layer = LayerMask.NameToLayer(layer);
            unit.transform.position = GameLoop.gridCoordToWorld(at) + Vector3.up * 1.2f;
            return unit;
        }
        void Wall(Vector2Int at)
        {
            GameObject block = Object.Instantiate(wall);
            made.Add(block);
            if (GameLoop.wallLayout.Add(at))
                registered.Add(at);
            block.transform.position = GameLoop.gridCoordToWorld(at) + Vector3.up * 1.2f;
        }

        try
        {
            Shooting shooting = Unit(cell, "BlueTeam").GetComponent<Shooting>();
            GameObject enemy = Unit(cell + new Vector2Int(3, 3), "RedTeam");
            Wall(cell + Vector2Int.right);
            if (targetHasWall)
                Wall(cell + new Vector2Int(2, 3));
            Physics.SyncTransforms();
            typeof(Shooting).GetField("enemyTeam", Hidden).SetValue(shooting, "RedTeam");

            object[] arguments = { enemy, (byte)0 };
            bool fires = (bool)
                typeof(Shooting).GetMethod("TryFindShot", Hidden).Invoke(shooting, arguments);
            byte peek = (byte)arguments[1];

            Assert.That(fires, Is.True);
            Assert.That(Shooting.PeekSide(peek), Is.EqualTo(Vector2Int.up));
            Assert.That(
                peek,
                Is.EqualTo(
                    targetHasWall
                        ? Shooting.PackPeek(Vector2Int.up, Vector2Int.right)
                        : Shooting.PackPeek(Vector2Int.up)
                )
            );
        }
        finally
        {
            made.ForEach(Object.DestroyImmediate);
            GameLoop.wallLayout.ExceptWith(registered);
        }
    }

    [Test]
    public void PeekSides_LeanAcrossTheLineOfFireTowardTheTargetFirst()
    {
        Vector2Int cell = new(1, 1);
        Assert.That(GameLoop.wallLayout.Contains(cell + Vector2Int.right), Is.False);
        Assert.That(GameLoop.wallLayout.Contains(cell + Vector2Int.left), Is.False);

        Assert.That(
            Shooting.PeekSides(cell, new Vector3(1f, 0f, 3f)),
            Is.EqualTo(new[] { Vector2Int.right, Vector2Int.left })
        );
        Assert.That(
            Shooting.PeekSides(new Vector2Int(0, 1), Vector3.forward),
            Has.No.Member(Vector2Int.left),
            "A gun must not lean off the board."
        );
    }

    [Test]
    public void DiagonalTargeting_RemainsBoundedByFogVisibility()
    {
        Vector2Int viewer = new(3, 3);
        Vector2Int target = new(8, 7);
        HashSet<Vector2Int> visibleCells = GridSystem.ComputeVisibleCells(
            new[] { (viewer, 7) }
        );

        Assert.That(visibleCells.Contains(target), Is.False);
        Assert.That(
            GameLoop.IsTargetObservable(true, visibleCells, target, false),
            Is.False,
            "A physics corner peek must not acquire a cell hidden by authoritative fog."
        );
        Assert.That(GameLoop.IsTargetObservable(true, visibleCells, target, true), Is.True);
        Assert.That(GameLoop.IsTargetObservable(false, visibleCells, target, false), Is.True);
    }

    private bool SphereCastHitsWall(Vector3 start, Vector3 end)
    {
        Vector3 direction = end - start;
        return Physics.SphereCast(
            start,
            bulletCollisionRadius,
            direction.normalized,
            out RaycastHit hit,
            direction.magnitude,
            LayerMask.GetMask("Walls"),
            QueryTriggerInteraction.Ignore
        ) && hit.collider.transform.root.gameObject == wall;
    }

    private bool RaycastHitsWall(Vector3 start, Vector3 end)
    {
        Vector3 direction = end - start;
        return Physics.Raycast(
            start,
            direction.normalized,
            out RaycastHit hit,
            direction.magnitude,
            LayerMask.GetMask("Walls"),
            QueryTriggerInteraction.Ignore
        ) && hit.collider.transform.root.gameObject == wall;
    }

    private static float GetProjectileCollisionRadius(string prefabPath)
    {
        GameObject projectile = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        Assert.That(projectile, Is.Not.Null, $"Could not load {prefabPath}.");
        SphereCollider collider = projectile.GetComponent<SphereCollider>();
        Assert.That(collider, Is.Not.Null, $"{prefabPath} must have a SphereCollider.");
        return Shooting.GetProjectileCollisionRadius(projectile);
    }
}
