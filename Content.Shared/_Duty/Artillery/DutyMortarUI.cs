// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Artillery;

[Serializable, NetSerializable]
public enum DutyMortarUiKey : byte
{
    Key = 0,
}

[Serializable, NetSerializable]
public sealed class DutyMortarSetTargetMessage : BoundUserInterfaceMessage
{
    public int X;
    public int Y;

    public DutyMortarSetTargetMessage(int x, int y)
    {
        X = x;
        Y = y;
    }
}

[Serializable, NetSerializable]
public sealed class DutyMortarSetDialMessage : BoundUserInterfaceMessage
{
    public int X;
    public int Y;

    public DutyMortarSetDialMessage(int x, int y)
    {
        X = x;
        Y = y;
    }
}

[Serializable, NetSerializable]
public sealed class DutyMortarFireMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DutyMortarToggleLaserModeMessage : BoundUserInterfaceMessage
{
    public bool Enabled;

    public DutyMortarToggleLaserModeMessage(bool enabled)
    {
        Enabled = enabled;
    }
}

[Serializable, NetSerializable]
public sealed class DutyMortarPullDesignatorTargetMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DutyMortarUiState : BoundUserInterfaceState
{
    public bool Deployed;
    public bool IsFiring;
    public bool ArtilleryEnabled;

    public float MortarX;
    public float MortarY;

    public int TargetX;
    public int TargetY;
    public int DialX;
    public int DialY;
    public int EffectiveTargetX;
    public int EffectiveTargetY;

    public float MinRange;
    public float MaxRange;
    public int MaxDial;
    public int MaxTarget;
    public float Distance;
    public float AzimuthDeg;

    public bool HasLoadedShell;
    public string LoadedShellName = string.Empty;
    public DutyMortarShellType? LoadedShellType;
    public float ShellSafetyRadius;
    public float MaxDispersion;

    public float CooldownRemaining;

    public bool HasLinkedDesignator;
    public bool LaserTargetingMode;
    public bool DesignatorHasMeasurement;
    public float DesignatorTargetX;
    public float DesignatorTargetY;

    public DutyArtilleryValidationResult Validation = new();
    public List<DutyArtilleryZoneRule> ProtectedZones = new();
    public DutyArtilleryBounds? PlayableBounds;
}
