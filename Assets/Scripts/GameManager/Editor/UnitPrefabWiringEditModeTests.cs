using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

// The catalog and the prefab unitData fields are independent references; these tests assert they agree.
[TestFixture]
[Category("UnitPrefabWiring")]
public class UnitPrefabWiringEditModeTests
{
    private const string CatalogPath = "Assets/UnitStats/AllUnits.asset";

    private static UnitDatabase LoadCatalog()
    {
        UnitDatabase catalog = AssetDatabase.LoadAssetAtPath<UnitDatabase>(CatalogPath);
        Assert.That(catalog?.units, Is.Not.Null, $"Could not load {CatalogPath}.");
        return catalog;
    }

    // Found by reflection so components added later are covered.
    private static IEnumerable<(string component, string field, UnitData value)> EnumerateUnitDataRefs(
        GameObject prefabRoot
    )
    {
        foreach (MonoBehaviour behaviour in prefabRoot.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null)
                continue;

            FieldInfo[] fields = behaviour
                .GetType()
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (FieldInfo field in fields)
            {
                if (field.FieldType != typeof(UnitData))
                    continue;
                bool serialized =
                    field.IsPublic || field.GetCustomAttribute<SerializeField>() != null;
                if (!serialized)
                    continue;

                yield return (
                    behaviour.GetType().Name,
                    field.Name,
                    field.GetValue(behaviour) as UnitData
                );
            }
        }
    }

    [Test]
    public void EveryUnitPrefab_PointsAtItsOwnUnitDataAndNoOtherUnits()
    {
        UnitDatabase catalog = LoadCatalog();

        for (int unitIndex = 0; unitIndex < catalog.units.Count; unitIndex++)
        {
            UnitData expected = catalog.units[unitIndex];
            Assert.That(expected, Is.Not.Null, $"Catalog index {unitIndex} is an empty slot.");
            Assert.That(
                expected.unitModel,
                Is.Not.Null,
                $"{expected.name} (index {unitIndex}) has no unitModel prefab."
            );

            int refCount = 0;
            foreach (var reference in EnumerateUnitDataRefs(expected.unitModel))
            {
                refCount++;
                Assert.That(
                    reference.value,
                    Is.SameAs(expected),
                    $"{expected.unitModel.name}'s {reference.component}.{reference.field} points at "
                        + $"'{(reference.value != null ? reference.value.name : "null")}' instead of "
                        + $"'{expected.name}'. A prefab duplicated from another unit keeps that "
                        + "unit's stats until this is repointed, so this unit would play as that one."
                );
            }

            Assert.That(
                refCount,
                Is.GreaterThan(0),
                $"{expected.unitModel.name} has no UnitData reference at all, so it has no stats."
            );
        }
    }

    [Test]
    public void EveryUnitData_IsCarriedByThePrefabItSpawns()
    {
        UnitDatabase catalog = LoadCatalog();

        foreach (UnitData unit in catalog.units)
        {
            if (unit == null || unit.unitModel == null)
                continue;

            bool carriesItself = false;
            foreach (var reference in EnumerateUnitDataRefs(unit.unitModel))
                carriesItself |= reference.value == unit;

            Assert.That(
                carriesItself,
                Is.True,
                $"{unit.name}.unitModel is '{unit.unitModel.name}', but that prefab carries no "
                    + $"reference back to {unit.name}."
            );
        }
    }

    [Test]
    public void ShieldStancePrefabs_CarryAShieldChildWithACollider()
    {
        UnitDatabase catalog = LoadCatalog();
        int checkedPrefabs = 0;

        foreach (UnitData unit in catalog.units)
        {
            if (unit == null || unit.unitModel == null)
                continue;
            if (unit.unitModel.GetComponent<ShieldStance>() == null)
                continue;

            checkedPrefabs++;
            // transform.Find matches immediate children only; Sentinel has a deeper cosmetic "Shield" too.
            Transform shield = unit.unitModel.transform.Find("Shield");
            Assert.That(
                shield,
                Is.Not.Null,
                $"{unit.unitModel.name} has ShieldStance but no immediate child named 'Shield', so "
                    + "the ability would silently raise nothing."
            );
            Assert.That(
                shield.GetComponent<Collider>(),
                Is.Not.Null,
                $"{unit.unitModel.name}'s Shield has no Collider, so it cannot stop a bullet — the "
                    + "whole point of the ability."
            );
        }

        Assert.That(
            checkedPrefabs,
            Is.GreaterThan(0),
            "No prefab in the catalog carries ShieldStance; this test would pass vacuously."
        );
    }

    [Test]
    public void UnitPrefabAbilityCount_MatchesItsAdvertisedKit()
    {
        UnitDatabase catalog = LoadCatalog();

        foreach (UnitData unit in catalog.units)
        {
            if (unit == null || unit.unitModel == null)
                continue;

            Ability[] abilities = unit.unitModel.GetComponentsInChildren<Ability>(true);
            int expectedCount = string.IsNullOrWhiteSpace(unit.abilityName) ? 0 : 1;
            Assert.That(
                abilities.Length,
                Is.EqualTo(expectedCount),
                $"{unit.unitModel.name} advertises '{unit.abilityName}' but carries "
                    + $"{abilities.Length} Ability components."
            );
        }
    }

    [Test]
    public void UnitsWithoutAbilitiesHaveNeutralAbilityConfiguration()
    {
        UnitDatabase catalog = LoadCatalog();

        foreach (UnitData unit in catalog.units)
        {
            if (unit == null || !string.IsNullOrWhiteSpace(unit.abilityName))
                continue;

            Assert.That(unit.abilitySprite, Is.Null, $"{unit.name} has an unused ability sprite.");
            Assert.That(unit.abilityCardSprite, Is.Null, $"{unit.name} has an unused ability card.");
            Assert.That(unit.abilitySquareRange, Is.Zero, $"{unit.name} has stale ability range.");
            Assert.That(unit.abilityRadius, Is.Zero, $"{unit.name} has stale ability radius.");
            Assert.That(unit.abilityCooldownRounds, Is.Zero, $"{unit.name} has stale cooldown.");
        }
    }

    [Test]
    public void UnitPrefabNetworkHashes_AreNonzeroAndUnique()
    {
        UnitDatabase catalog = LoadCatalog();
        HashSet<uint> hashes = new();

        foreach (UnitData unit in catalog.units)
        {
            if (unit == null || unit.unitModel == null)
                continue;

            NetworkObject networkObject = unit.unitModel.GetComponent<NetworkObject>();
            Assert.That(networkObject, Is.Not.Null, $"{unit.unitModel.name} has no NetworkObject.");

            SerializedProperty hashProperty = new SerializedObject(networkObject).FindProperty(
                "GlobalObjectIdHash"
            );
            Assert.That(hashProperty, Is.Not.Null);
            uint hash = hashProperty.uintValue;
            Assert.That(hash, Is.Not.Zero, $"{unit.unitModel.name} has an invalid network hash.");
            Assert.That(
                hashes.Add(hash),
                Is.True,
                $"{unit.unitModel.name} duplicates network hash {hash}."
            );
        }
    }
}
