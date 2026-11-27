using System;
using Godot;

namespace FalloutRemake.Preview;

internal partial class FirearmPoseModifier : SkeletonModifier3D
{
    internal Action<Skeleton3D>? ApplyPose { get; set; }

    public override void _ProcessModificationWithDelta(double delta)
    {
        if (GetSkeleton() is { } skeleton) ApplyPose?.Invoke(skeleton);
    }
}
