// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Artillery;

[Serializable, NetSerializable]
public enum DutyMortarShellType : byte
{
    HE = 0,
    Frag = 1,
    Smoke = 2,
    Flare = 3,
}

[Serializable, NetSerializable]
public enum DutyMortarVisuals : byte
{
    Item = 0,
    Deployed = 1,
    Loaded = 2,
    Firing = 3,
}

[Serializable, NetSerializable]
public enum DutyMortarVisualLayers : byte
{
    State = 0,
}

[Serializable, NetSerializable]
public enum DutyArtilleryValidationError : byte
{
    None = 0,
    Disabled = 1,
    InvalidCoordinates = 2,
    DifferentMap = 3,
    OutOfBounds = 4,
    TooClose = 5,
    TooFar = 6,
    ProtectedZone = 7,
    NotDeployed = 8,
    InvalidTile = 9,
    NoShell = 10,
}

[Serializable, NetSerializable]
public enum DutyRangefinderMode : byte
{
    Rangefinder = 0,
    Designator = 1,
}
