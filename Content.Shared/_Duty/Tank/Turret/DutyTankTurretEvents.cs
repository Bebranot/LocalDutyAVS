// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>Причина отмены текущего цикла автомата заряжания.</summary>
[Serializable, NetSerializable]
public enum DutyTankLoadCancelReason : byte
{
    Superseded = 0,
    WeaponRemoved = 1,
    NoAmmo = 2,
    TurretDetached = 3,
}

/// <summary>Режим расчёта длительности заряжания автомата заряжания.</summary>
[Serializable, NetSerializable]
public enum DutyTankAutoloaderMode : byte
{
    /// <summary>Нет бортового питания или узел Autoloader сломан / под ЭМИ: досыл вручную.</summary>
    Manual = 0,

    /// <summary>Штатный автомат заряжания.</summary>
    Normal = 1,

    /// <summary>Узел Autoloader ниже 50 % прочности.</summary>
    Damaged = 2,
}

/// <summary>Итог проверки тайминга (QTE) в текущем цикле заряжания.</summary>
[Serializable, NetSerializable]
public enum DutyTankQteResult : byte
{
    None = 0,
    Success = 1,
    Miss = 2,
}

/// <summary>Снимок состояния автомата заряжания относительно конкретного пушечного хардпоинта.</summary>
public readonly record struct DutyTankAutoloaderWeaponState(
    bool IsMainCannon,
    EntityUid TurretUid,
    EntityUid? ChamberedSlot,
    EntityUid? LoadingTarget,
    EntityUid? LastType,
    bool IsChambered,
    bool IsLoading,
    uint CycleId,
    TimeSpan LoadStart,
    TimeSpan LoadEnd,
    DutyTankAutoloaderMode Mode,
    bool QteActive,
    bool QteAttempted,
    bool QteSucceeded,
    bool QteBonusApplied,
    DutyTankQteResult QteResult);

/// <summary>Пушка танка выстрелила. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonFiredEvent(
    EntityUid Tank,
    EntityUid Cannon,
    uint CycleId = 0);

/// <summary>Автомат заряжания дослал снаряд этого хардпоинта. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonLoadedEvent(
    EntityUid Tank,
    EntityUid Cannon,
    uint CycleId = 0,
    bool QteSucceeded = false);

/// <summary>Автомат заряжания начал заряжать этот хардпоинт (смена или досыл типа). Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonLoadingEvent(
    EntityUid Tank,
    EntityUid Cannon,
    uint CycleId = 0,
    bool IsTypeChange = false,
    DutyTankAutoloaderMode Mode = DutyTankAutoloaderMode.Normal,
    TimeSpan Duration = default);

/// <summary>Автомат заряжания начал досыл снаряда в казённик. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonRammingEvent(
    EntityUid Tank,
    EntityUid Cannon,
    uint CycleId = 0);

/// <summary>Автомат заряжания отменил или прервал текущий цикл заряжания. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonLoadCancelledEvent(
    EntityUid Tank,
    EntityUid Cannon,
    uint CycleId,
    DutyTankLoadCancelReason Reason);

/// <summary>
/// Запрос клиента на попытку ускорения заряжания (QTE) нажатием ЛКМ.
/// Клиент не передаёт ни время, ни результат, ни длительность — решение принимает только сервер.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankAutoloaderQteAttemptEvent : EntityEventArgs
{
    public NetEntity Turret;
    public uint CycleId;

    public DutyTankAutoloaderQteAttemptEvent(NetEntity turret, uint cycleId)
    {
        Turret = turret;
        CycleId = cycleId;
    }
}

/// <summary>Авторитетный ответ сервера на попытку QTE для мгновенной обратной связи у оператора.</summary>
[Serializable, NetSerializable]
public sealed class DutyTankAutoloaderQteResultEvent : EntityEventArgs
{
    public NetEntity Turret;
    public uint CycleId;
    public DutyTankQteResult Result;
    public TimeSpan LoadEnd;

    public DutyTankAutoloaderQteResultEvent(NetEntity turret, uint cycleId, DutyTankQteResult result, TimeSpan loadEnd)
    {
        Turret = turret;
        CycleId = cycleId;
        Result = result;
        LoadEnd = loadEnd;
    }
}
