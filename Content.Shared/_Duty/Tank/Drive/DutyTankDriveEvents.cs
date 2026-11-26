// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace Content.Shared._Duty.Tank.Drive;

/// <summary>Двигатель заглох под нагрузкой. Поднимается на танке, только сервер.</summary>
[ByRefEvent]
public readonly record struct DutyTankStalledEvent;

/// <summary>Танк упёрся в непробиваемое. Поднимается на танке, только сервер, один раз за удар.</summary>
/// <param name="Speed">Скорость до удара, клеток/с, со знаком.</param>
/// <param name="Direction">Мировое направление движения.</param>
[ByRefEvent]
public readonly record struct DutyTankCrashedEvent(float Speed, Vector2 Direction);
