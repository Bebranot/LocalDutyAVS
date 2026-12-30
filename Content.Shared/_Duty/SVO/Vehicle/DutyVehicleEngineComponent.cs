// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.SVO.Vehicle;

[Serializable, NetSerializable]
public enum DutyVehicleEngineState : byte
{
    Off,
    Cranking,
    Running,
}

/// <summary>
/// Упрощённый автомобильный двигатель для колёсного транспорта (зажигание, стартёр, ручник, фары, топливо, температура).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyVehicleEngineComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool IgnitionOn;

    [DataField, AutoNetworkedField]
    public bool HeadlightsOn;

    [DataField, AutoNetworkedField]
    public DutyVehicleEngineState State = DutyVehicleEngineState.Off;

    [DataField, AutoNetworkedField]
    public float BatteryCharge = 1f;

    [DataField, AutoNetworkedField]
    public float CoolantTemp = 20f;

    [DataField, AutoNetworkedField]
    public float Fuel = 120f;

    [DataField, AutoNetworkedField]
    public float FuelMax = 120f;

    [DataField, AutoNetworkedField]
    public float PowerFactor = 1f;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan CrankEnd;

    [DataField, AutoNetworkedField]
    public string? Fault;

    // --- Настройка ---

    [DataField]
    public string FuelSolution = "fuel";

    [DataField]
    public float CrankTime = 1.1f;

    [DataField]
    public float IdleFuelRate = 0.015f;

    [DataField]
    public float FullFuelRate = 0.08f;

    [DataField]
    public float NormalTemp = 88f;

    [DataField]
    public float OverheatTemp = 108f;

    [DataField]
    public float MaxTemp = 122f;

    // --- Только сервер ---

    [ViewVariables]
    public TimeSpan NextUpdate;

    [ViewVariables]
    public int StaleUpdates;

    [ViewVariables]
    public (int Flags, int Temp, int Fuel, int Batt, int Power, string? Fault) Sent;

    public bool EngineRunning => State == DutyVehicleEngineState.Running;
}

/// <summary>Двигатель заглох под нагрузкой (на стороне сервера).</summary>
[ByRefEvent]
public readonly record struct DutyVehicleStalledEvent;

/// <summary>Удар машины на скорости.</summary>
[ByRefEvent]
public readonly record struct DutyVehicleCrashedEvent(float Speed, System.Numerics.Vector2 WorldDirection);
