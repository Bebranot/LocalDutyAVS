// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Полевой дальномер / лазерный целеуказатель корректировщика (адаптация RMC-14).
/// Измеряет только видимые точки по прямой линии обзора (LOS) без тактической карты и раскрытия интерьеров.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class DutyRangefinderComponent : Component
{
    [DataField, AutoNetworkedField]
    public float MaxRange = 80f;

    [DataField, AutoNetworkedField]
    public TimeSpan MeasureDoAfter = TimeSpan.FromSeconds(1.5);

    [DataField, AutoNetworkedField]
    public DutyRangefinderMode Mode = DutyRangefinderMode.Rangefinder;

    [DataField, AutoNetworkedField]
    public bool CanDesignate = true;

    [DataField, AutoNetworkedField]
    public bool HasMeasurement;

    [DataField, AutoNetworkedField]
    public float LastTargetX;

    [DataField, AutoNetworkedField]
    public float LastTargetY;

    [DataField, AutoNetworkedField]
    public float LastDistance;

    [DataField, AutoNetworkedField]
    public float LastAzimuthDeg;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan LastMeasuredAt;

    [DataField, AutoNetworkedField]
    public MapId LastMapId = MapId.Nullspace;

    [DataField, AutoNetworkedField]
    public EntityUid? LinkedMortar;

    [DataField, AutoNetworkedField]
    public SoundSpecifier? MeasureSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/rangefinder_ping.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? ToggleSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_click.ogg");
}

[Serializable, NetSerializable]
public enum DutyRangefinderUiKey : byte
{
    Key = 0,
}

[Serializable, NetSerializable]
public sealed class DutyRangefinderSetModeMessage : BoundUserInterfaceMessage
{
    public DutyRangefinderMode Mode;

    public DutyRangefinderSetModeMessage(DutyRangefinderMode mode)
    {
        Mode = mode;
    }
}

[Serializable, NetSerializable]
public sealed class DutyRangefinderRelayToMortarMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DutyRangefinderClearMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DutyRangefinderUiState : BoundUserInterfaceState
{
    public DutyRangefinderMode Mode;
    public bool CanDesignate;
    public float MaxRange;

    public bool HasMeasurement;
    public float TargetX;
    public float TargetY;
    public float Distance;
    public float AzimuthDeg;
    public float MeasuredAtSeconds;

    public bool HasLinkedMortar;
    public Vector2? LinkedMortarCoords;
}
