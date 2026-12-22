// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Modules;
using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Engine;

/// <summary>Место мехвода: на нём висит щиток приборов и отсюда выдаются действия.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankDriverSeatComponent : Component
{
    [DataField]
    public List<EntProtoId> Actions = new();
}

[Serializable, NetSerializable]
public enum DutyTankDriverUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum DutyTankSwitch : byte
{
    Battery,
    FuelValve,
    FuelPump,
    OilPump,
    Heater,
    Apu,
    Tda,
    ParkingBrake,
    ManualGearbox,
}

[Serializable, NetSerializable]
public enum DutyTankButton : byte
{
    StartElectric,
    StartAir,
    StartCombined,
    AutoStart,
    Stop,
    GearUp,
    GearDown,
    Extinguisher,

    /// <summary>Пуск/останов одной кнопкой (действие на хотбаре).</summary>
    ToggleEngine,
    ToggleParkingBrake,
    ToggleGearbox,
    ToggleTda,
    OpenPanel,
}

[Serializable, NetSerializable]
public sealed class DutyTankSwitchMessage(DutyTankSwitch @switch, bool on) : BoundUserInterfaceMessage
{
    public readonly DutyTankSwitch Switch = @switch;
    public readonly bool On = on;
}

[Serializable, NetSerializable]
public sealed class DutyTankButtonMessage(DutyTankButton button) : BoundUserInterfaceMessage
{
    public readonly DutyTankButton Button = button;
}

/// <summary>Снимок приборов, 5 раз в секунду пока щиток открыт.</summary>
[Serializable, NetSerializable]
public sealed class DutyTankDriverUiState : BoundUserInterfaceState
{
    public DutyTankEngineState Engine;
    public bool AutoStarting;
    public bool Powered;
    public bool BatteryOn;
    public bool FuelValveOpen;
    public bool FuelPumpOn;
    public bool OilPumpOn;
    public bool HeaterOn;
    public bool ApuOn;
    public bool TdaOn;
    public bool TdaActive;
    public bool ParkingBrake;
    public bool ManualGearbox;
    public bool OverchargeActive;

    /// <summary>-1..7.</summary>
    public int Gear;
    public float Rpm;
    public float MaxRpm;
    public float SpeedKmh;
    public float BatteryCharge;
    public float AirPressure;
    public float FuelPressure;
    public float OilPressure;
    public float CoolantTemp;
    public float Fuel;
    public float FuelMax;
    public float PowerFactor;
    public Dictionary<DutyTankModule, float> Modules = new();
    public bool OnFire;
    public int ExtinguisherCharges;

    /// <summary>Ключ локали причины отказа или null.</summary>
    public string? Fault;
}

/// <summary>Действие мехвода с хотбара.</summary>
public sealed partial class DutyTankDriverActionEvent : InstantActionEvent
{
    [DataField(required: true)]
    public DutyTankButton Button;
}
