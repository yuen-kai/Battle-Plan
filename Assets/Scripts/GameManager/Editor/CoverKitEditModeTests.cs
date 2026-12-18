using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[TestFixture]
public class CoverKitEditModeTests
{
    // A chamfered box is 20 triangles.
    private const int UnbrokenBoxTriBudget = 24;

    private static readonly string[] CoverBodies =
    {
        "Cover_Block",
        "Cover_Container",
        "Cover_Stack",
        "Cover_Pillar",
    };

    [TestCaseSource(nameof(CoverBodies))]
    public void CoverBodiesHaveNoGrooves(string meshName)
    {
        Mesh mesh = Load(meshName);

        Assert.That(
            mesh.triangles.Length / 3,
            Is.LessThanOrEqualTo(UnbrokenBoxTriBudget),
            $"{meshName} carries interior geometry; a cover body is one unbroken box."
        );
    }

    [TestCaseSource(nameof(CoverBodies))]
    public void CoverBodiesShareOneEnvelope(string meshName)
    {
        Mesh mesh = Load(meshName);

        Assert.That(mesh.bounds.size.x, Is.EqualTo(2.7f).Within(0.001f));
        Assert.That(mesh.bounds.size.z, Is.EqualTo(2.7f).Within(0.001f));
        Assert.That(mesh.bounds.size.y, Is.EqualTo(1.94f).Within(0.001f));
    }

    private static Mesh Load(string meshName)
    {
        string path = $"Assets/Meshes/Arena/{meshName}.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        Assert.That(mesh, Is.Not.Null, $"Could not load {path}.");
        return mesh;
    }
}
