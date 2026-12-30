// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared.DoAfter;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Artillery;

[Serializable, NetSerializable]
public sealed partial class DutyMortarDeployDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class DutyMortarPackDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class DutyMortarLoadDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class DutyMortarUnloadDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class DutyMortarLinkDesignatorDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class DutyMortarTargetDoAfterEvent : DoAfterEvent
{
    [DataField]
    public int X;

    [DataField]
    public int Y;

    public DutyMortarTargetDoAfterEvent()
    {
    }

    public DutyMortarTargetDoAfterEvent(int x, int y)
    {
        X = x;
        Y = y;
    }

    public override DoAfterEvent Clone()
    {
        return new DutyMortarTargetDoAfterEvent(X, Y);
    }
}

[Serializable, NetSerializable]
public sealed partial class DutyMortarDialDoAfterEvent : DoAfterEvent
{
    [DataField]
    public int X;

    [DataField]
    public int Y;

    public DutyMortarDialDoAfterEvent()
    {
    }

    public DutyMortarDialDoAfterEvent(int x, int y)
    {
        X = x;
        Y = y;
    }

    public override DoAfterEvent Clone()
    {
        return new DutyMortarDialDoAfterEvent(X, Y);
    }
}

[Serializable, NetSerializable]
public sealed partial class DutyRangefinderDoAfterEvent : DoAfterEvent
{
    [DataField]
    public MapCoordinates TargetCoords;

    public DutyRangefinderDoAfterEvent()
    {
    }

    public DutyRangefinderDoAfterEvent(MapCoordinates targetCoords)
    {
        TargetCoords = targetCoords;
    }

    public override DoAfterEvent Clone()
    {
        return new DutyRangefinderDoAfterEvent(TargetCoords);
    }
}

[ByRefEvent]
public readonly record struct DutyMortarFiredEvent(
    EntityUid Mortar,
    EntityUid User,
    DutyMortarShellType ShellType,
    MapCoordinates FiredFrom,
    MapCoordinates Target);

[ByRefEvent]
public readonly record struct DutyMortarImpactEvent(
    EntityUid? Mortar,
    EntityUid? Shooter,
    DutyMortarShellType ShellType,
    MapCoordinates Target,
    bool Cancelled);
