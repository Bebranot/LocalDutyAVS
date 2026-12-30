// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.SVO.Vehicle;

/// <summary>Водительское место колёсного транспорта: хранит список действий хотбара и привязывает панель.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyVehicleDriverSeatComponent : Component
{
    [DataField]
    public List<EntProtoId> Actions = new();
}

[Serializable, NetSerializable]
public enum DutyVehicleDriverUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum DutyVehicleButton : byte
{
    ToggleEngine,
    ToggleParkingBrake,
    ToggleHeadlights,
    ToggleGearbox,
    GearUp,
    GearDown,
    Horn,
    OpenPanel,
}

[Serializable, NetSerializable]
public sealed class DutyVehicleButtonMessage(DutyVehicleButton button) : BoundUserInterfaceMessage
{
    public readonly DutyVehicleButton Button = button;
}

[Serializable, NetSerializable]
public sealed class DutyVehicleDriverUiState : BoundUserInterfaceState
{
    public DutyVehicleEngineState Engine;
    public bool IgnitionOn;
    public bool HeadlightsOn;
    public bool ParkingBrake;
    public bool ManualGearbox;
    public bool OverchargeActive;

    /// <summary>-1 задняя, 0 нейтраль, 1..5 вперёд.</summary>
    public int Gear;
    public float Rpm;
    public float MaxRpm;
    public float SpeedKmh;
    public float BatteryCharge;
    public float CoolantTemp;
    public float Fuel;
    public float FuelMax;
    public float PowerFactor;
    public float IntegrityRatio = 1f;
    public bool WheelsOk = true;
    public string? Fault;
}

public sealed partial class DutyVehicleDriverActionEvent : InstantActionEvent
{
    [DataField(required: true)]
    public DutyVehicleButton Button;
}
