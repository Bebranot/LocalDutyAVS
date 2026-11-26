// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Маркер пушечного хардпоинта, который заряжает автомат заряжания башни (<see cref="DutyTankAutoloaderComponent"/>).
/// Нужен, чтобы подписаться на выстрел со своей парой (компонент, событие).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankCannonComponent : Component
{
}
