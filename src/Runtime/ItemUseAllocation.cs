using System;
using System.Text.Json.Serialization;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public enum ItemUsePhase { Placed, Consumed }
public enum ItemUseStatus { Ready, NoItem, Empty, Unsupported, InvalidState, Duplicate, LimitReached }
public sealed record ItemUseAllocation([property: JsonRequired] Guid Id, [property: JsonRequired] string OwnerKey, [property: JsonRequired] string ItemKey,
    [property: JsonRequired] int Quantity, [property: JsonRequired] ItemUsePhase Phase, [property: JsonRequired] ActorLocation Placement,
    [property: JsonRequired] ExplosiveSchedule Schedule, [property: JsonRequired] int RemainingTicks);
public sealed record ItemBalance(int Original, int Remaining, int Carried, int Placed, int Consumed, int InCustody = 0, int OnGround = 0);
public sealed record ExplosiveProfile(int InactivePid, int ActivePid, int MinimumDamage, int MaximumDamage, int SceneryRadius);

internal static class ItemUseProfile
{
    internal const int DynamitePid = 51;
    private static readonly ExplosiveProfile Dynamite = new(DynamitePid, 206, 30, 50, ExplosiveUseProposal.SceneryRadius);
    private static readonly ExplosiveProfile Plastic = new(ExplosiveUseProposal.InactivePid, ExplosiveUseProposal.ActivePid,
        ExplosiveUseProposal.MinimumDamage, ExplosiveUseProposal.MaximumDamage, ExplosiveUseProposal.SceneryRadius);

    internal static ExplosiveProfile? ForPid(int inactivePid) => inactivePid switch
    {
        DynamitePid => Dynamite,
        ExplosiveUseProposal.InactivePid => Plastic,
        _ => null
    };

    internal static ExplosiveProfile? For(Prototype? prototype) => prototype is { Type: 0, Subtype: 5, ScriptId: -1, Resource.Size: 69 }
        ? prototype switch
        {
            { Pid: DynamitePid, BaseWeight: 5, Resource.Sha256: "369FD3E3BE53D7D395089F6F37E9DABB600B29998443803A7DD28CEE5BDA27C6" } => Dynamite,
            { Pid: ExplosiveUseProposal.InactivePid, BaseWeight: 4, Resource.Sha256: ExplosiveUseProposal.SourcePrototypeHash } => Plastic,
            _ => null
        }
        : null;

    internal static bool Supported(Prototype? prototype) => For(prototype) != null;
    internal static bool ValidSchedule(ExplosiveSchedule? schedule) => schedule != null
        && schedule.SelectedSeconds is >= ExplosiveTimer.MinimumSeconds and <= ExplosiveTimer.MaximumSeconds
        && schedule.SelectedSeconds % ExplosiveTimer.StepSeconds == 0
        && (schedule.Expiry == ExplosiveExpiry.Normal && schedule.DelayTicks == schedule.SelectedSeconds * ExplosiveTimer.TicksPerSecond
            || schedule.Expiry == ExplosiveExpiry.Premature && (schedule.DelayTicks == 0 || schedule.DelayTicks == schedule.SelectedSeconds * ExplosiveTimer.TicksPerSecond / 2));
    internal static bool Valid(ItemUseAllocation? use) => use != null && use.Id != Guid.Empty && use.OwnerKey != null && use.ItemKey != null && use.Quantity == 1
        && use.Placement is { Map: >= 0 and <= 1023, Elevation: >= 0 and <= 2, Hex: > 0 and < 40000, Rotation: >= 0 and <= 5 }
        && ValidSchedule(use.Schedule) && use.RemainingTicks >= 0 && use.RemainingTicks <= use.Schedule.DelayTicks
        && (use.Phase == ItemUsePhase.Placed || use.Phase == ItemUsePhase.Consumed && use.RemainingTicks == 0);
}
