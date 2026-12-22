// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Duty.Tank.Boombox;

/// <summary>
/// Джукбокс, чью музыку из салона танка слышно и снаружи — глухо, через броню.
/// Только маркер: сведение звука делает клиент по <see cref="DutyTankBoomboxStateComponent"/>.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankBoomboxComponent : Component;
