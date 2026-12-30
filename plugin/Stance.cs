using System;
using System.Numerics;

namespace AiCompanion;

/// <summary>How somebody really holds themselves, going by where their joints are. Has no game code in it.</summary>
public static class Stance
{
    /// <summary>How high the head is above the lowest foot or hand, against how tall that person is: about 1 when standing, and half of that on all fours.</summary>
    /// <param name="j">Joints, in the order the actor gives them.</param>
    public static float Upright(Vector3[] j)
    {
        var tall = Vector3.Distance(j[0], j[1]) + Vector3.Distance(j[1], j[2]) + Vector3.Distance(j[2], j[3]) + Vector3.Distance(j[4], j[5]) + Vector3.Distance(j[5], j[6]) + Vector3.Distance(j[6], j[7]);
        return tall > 0.1f ? (j[0].Y - MathF.Min(MathF.Min(j[7].Y, j[8].Y), MathF.Min(j[9].Y, j[10].Y))) / tall : 1f;
    }
}
