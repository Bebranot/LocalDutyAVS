// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Movement;

/// <summary>
/// Маркер: на сущности действует модификатор скорости, который считается только на сервере
/// (подписчик <c>RefreshMovementSpeedModifiersEvent</c> живёт в Content.Server). Клиент при предсказании
/// пересчитал бы скорость без него и разошёлся бы с сервером — откаты позиции, «телепорты».
/// Пока маркер висит, клиент не пересчитывает модификаторы сам и берёт значения из состояния сервера.
/// Ставит и снимает <c>DutyServerSpeedAuthoritySystem</c> на сервере.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyServerSpeedAuthorityComponent : Component;
