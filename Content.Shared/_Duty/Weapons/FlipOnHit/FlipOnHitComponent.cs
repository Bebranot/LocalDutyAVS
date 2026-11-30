// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Weapons.FlipOnHit;

/// <summary>
/// Попадание этим оружием в моба крутит цель сальто. Перенесено из ADT, где компонент удалили
/// в Mass Refact (#3734), — у нас его использует Дециматор.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class FlipOnHitComponent : Component;
