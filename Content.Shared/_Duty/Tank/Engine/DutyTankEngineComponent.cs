// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Engine;

[Serializable, NetSerializable]
public enum DutyTankEngineState : byte
{
    Off,
    Cranking,
    Running,
}

[Serializable, NetSerializable]
public enum DutyTankStarter : byte
{
    /// <summary>Стартёр-генератор от аккумуляторов.</summary>
    Electric,

    /// <summary>Сжатый воздух из баллонов — выручает при севших батареях.</summary>
    Air,

    /// <summary>Оба сразу: верный способ на холодную.</summary>
    Combined,
}

/// <summary>
/// В-92С2Ф и всё, без чего он не крутится: батареи, топливный кран, БЦН, МЗН, стартёр, баллоны, подогреватель.
/// Ведёт сервер (DutyTankEngineSystem), раз в 0.2 с. Клиенту поля нужны для предикта тяги, приборов и звука.
/// Здоровье двигателя лежит в DutyTankModulesComponent (модуль Engine), топливо — в растворе <see cref="FuelSolution"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyTankEngineComponent : Component
{
    // --- Тумблеры ---

    [DataField, AutoNetworkedField]
    public bool BatteryOn;

    [DataField, AutoNetworkedField]
    public bool FuelValveOpen;

    /// <summary>БЦН — подкачивающий топливный насос.</summary>
    [DataField, AutoNetworkedField]
    public bool FuelPumpOn;

    /// <summary>МЗН — маслозакачивающий насос: без него пуск «на сухую» съедает ресурс.</summary>
    [DataField, AutoNetworkedField]
    public bool OilPumpOn;

    /// <summary>Подогреватель: греет холодный двигатель, ест топливо и батарею.</summary>
    [DataField, AutoNetworkedField]
    public bool HeaterOn;

    /// <summary>ДГУ: заряжает батареи и питает башню при заглушенном дизеле.</summary>
    [DataField, AutoNetworkedField]
    public bool ApuOn;

    /// <summary>ТДА: впрыск топлива в выхлоп, дымовая завеса. Сам дым ставит отдельная система по <see cref="TdaActive"/>.</summary>
    [DataField, AutoNetworkedField]
    public bool TdaOn;

    // --- Состояние ---

    [DataField, AutoNetworkedField]
    public DutyTankEngineState State = DutyTankEngineState.Off;

    [DataField, AutoNetworkedField]
    public DutyTankStarter Starter;

    /// <summary>0..1.</summary>
    [DataField, AutoNetworkedField]
    public float BatteryCharge = 1f;

    /// <summary>Баллоны, кгс/см², 0..150.</summary>
    [DataField, AutoNetworkedField]
    public float AirPressure = 150f;

    /// <summary>кгс/см², рабочее ~0.6.</summary>
    [DataField, AutoNetworkedField]
    public float FuelPressure;

    /// <summary>кгс/см², рабочее 6..10; пуск разрешён от 2.</summary>
    [DataField, AutoNetworkedField]
    public float OilPressure;

    /// <summary>Охлаждающая жидкость, °C.</summary>
    [DataField, AutoNetworkedField]
    public float CoolantTemp = 20f;

    /// <summary>Множитель тяги: холодный, перегретый или битый двигатель тянет хуже.</summary>
    [DataField, AutoNetworkedField]
    public float PowerFactor = 1f;

    [DataField, AutoNetworkedField]
    public float Fuel;

    [DataField, AutoNetworkedField]
    public float FuelMax = 600f;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan CrankEnd;

    /// <summary>Идёт автоматический пуск.</summary>
    [DataField, AutoNetworkedField]
    public bool AutoStarting;

    /// <summary>Есть бортовая сеть: батарея включена и не пустая, либо крутится дизель/ДГУ. Нужна приводам башни, АЗ, приборам.</summary>
    [DataField, AutoNetworkedField]
    public bool Powered;

    /// <summary>ТДА реально дымит (горячий двигатель, есть топливо).</summary>
    [DataField, AutoNetworkedField]
    public bool TdaActive;

    /// <summary>Последняя причина неудачи (LocId) — для щитка.</summary>
    [DataField, AutoNetworkedField]
    public string? Fault;

    // --- Настройка ---

    [DataField]
    public string FuelSolution = "fuel";

    [DataField]
    public float IdleFuelRate = 0.05f;

    [DataField]
    public float FullFuelRate = 0.35f;

    [DataField]
    public float CrankTime = 2.2f;

    [DataField]
    public float ColdTemp = 50f;

    [DataField]
    public float NormalTemp = 85f;

    [DataField]
    public float OverheatTemp = 112f;

    [DataField]
    public float MaxTemp = 130f;

    // --- Только сервер ---

    [ViewVariables, AutoPausedField]
    public TimeSpan NextUpdate;

    /// <summary>Шаг автопуска.</summary>
    [ViewVariables]
    public int AutoStep;

    [ViewVariables, AutoPausedField]
    public TimeSpan AutoNext;

    /// <summary>До какого момента автопуск ждёт давления масла.</summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan AutoOilDeadline;

    [ViewVariables]
    public bool OverheatWarned;

    /// <summary>Недожжённые доли топлива: раствор считает сотыми, а расход мельче.</summary>
    [ViewVariables]
    public float FuelDebt;

    /// <summary>Накопленный износ двигателя: применяем к модулю пачкой, чтобы не спамить событиями и Dirty.</summary>
    [ViewVariables]
    public float PendingWear;

    /// <summary>Сколько опросов подряд значения отличаются от отправленного меньше порога: потом досылаем точные.</summary>
    [ViewVariables]
    public int StaleUpdates;

    /// <summary>Что ушло клиенту в прошлый раз: Dirty только при заметном сдвиге плавных значений.</summary>
    [ViewVariables]
    public DutyTankEngineSent Sent;

    public bool EngineRunning => State == DutyTankEngineState.Running;
}

/// <summary>Снимок сетевых полей двигателя на момент последнего Dirty из апдейта (только сервер, не сериализуется).</summary>
public struct DutyTankEngineSent
{
    public float Battery, Air, FuelPressure, OilPressure, Temp, Fuel, Power;
    public int Flags;
    public string? Fault;
}

public enum DutyTankEngineChangeReason : byte
{
    Normal,
    StartFailed,
    Stalled,
    NoFuel,
    Broken,
}

/// <summary>Двигатель сменил состояние. Поднимается на танке (broadcast), только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankEngineStateChangedEvent(
    EntityUid Tank,
    DutyTankEngineState Old,
    DutyTankEngineState New,
    DutyTankEngineChangeReason Reason);
