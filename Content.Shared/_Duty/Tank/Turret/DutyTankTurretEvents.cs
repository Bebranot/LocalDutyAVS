// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>Пушка танка выстрелила. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonFiredEvent(EntityUid Tank, EntityUid Cannon);

/// <summary>Автомат заряжания дослал снаряд этого хардпоинта. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonLoadedEvent(EntityUid Tank, EntityUid Cannon);

/// <summary>Автомат заряжания начал заряжать этот хардпоинт (смена или досыл типа). Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonLoadingEvent(EntityUid Tank, EntityUid Cannon);

/// <summary>Автомат заряжания начал досыл снаряда в казённик. Поднимается broadcast, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankCannonRammingEvent(EntityUid Tank, EntityUid Cannon);
