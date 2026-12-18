using System.Collections.Generic;
using System.Linq;

public enum CharacterBone
{
    Hips,
    Torso,
    Head,
    ShoulderL,
    ForearmL,
    HandL,
    ShoulderR,
    ForearmR,
    HandR,
    ThighL,
    FootL,
    ThighR,
    FootR,
    // Rests turned so local Y runs down the barrel and is never keyed (see IsPosed); Rotor spins about its local Y.
    Weapon,
    Rotor,
}

public static class CharacterSkeleton
{
    public const string ModelRootName = "Body";

    public static readonly CharacterBone[] All = (CharacterBone[])System.Enum.GetValues(typeof(CharacterBone));

    private static readonly Dictionary<CharacterBone, CharacterBone> Parents = new()
    {
        { CharacterBone.Torso, CharacterBone.Hips },
        { CharacterBone.Head, CharacterBone.Torso },
        { CharacterBone.ShoulderL, CharacterBone.Torso },
        { CharacterBone.ForearmL, CharacterBone.ShoulderL },
        { CharacterBone.HandL, CharacterBone.ForearmL },
        { CharacterBone.ShoulderR, CharacterBone.Torso },
        { CharacterBone.ForearmR, CharacterBone.ShoulderR },
        { CharacterBone.HandR, CharacterBone.ForearmR },
        { CharacterBone.ThighL, CharacterBone.Hips },
        { CharacterBone.FootL, CharacterBone.ThighL },
        { CharacterBone.ThighR, CharacterBone.Hips },
        { CharacterBone.FootR, CharacterBone.ThighR },
        { CharacterBone.Weapon, CharacterBone.HandR },
        { CharacterBone.Rotor, CharacterBone.Weapon },
    };

    // Euler curves are absolute: a clip keying a bone that rests turned discards that turn.
    public static bool IsPosed(CharacterBone bone) => bone != CharacterBone.Weapon;

    public static bool IsRoot(CharacterBone bone) => bone == CharacterBone.Hips;

    public static CharacterBone Parent(CharacterBone bone) => Parents[bone];

    // AnimationClip bindings use this path, so renaming a joint breaks every clip.
    public static string Path(CharacterBone bone)
    {
        List<string> names = new() { bone.ToString() };
        while (!IsRoot(bone))
        {
            bone = Parent(bone);
            names.Add(bone.ToString());
        }
        names.Reverse();
        return string.Join("/", names);
    }

    public static CharacterBone[] Arm(bool left) =>
        left
            ? new[] { CharacterBone.ShoulderL, CharacterBone.ForearmL, CharacterBone.HandL }
            : new[] { CharacterBone.ShoulderR, CharacterBone.ForearmR, CharacterBone.HandR };

    public static CharacterBone[] Leg(bool left) =>
        left
            ? new[] { CharacterBone.ThighL, CharacterBone.FootL }
            : new[] { CharacterBone.ThighR, CharacterBone.FootR };

    public static IEnumerable<CharacterBone> Mirrored(CharacterBone bone) =>
        All.Where(other => other.ToString() == Flip(bone.ToString()));

    private static string Flip(string name) =>
        name.EndsWith("L") ? name[..^1] + "R" : name.EndsWith("R") ? name[..^1] + "L" : name;
}
