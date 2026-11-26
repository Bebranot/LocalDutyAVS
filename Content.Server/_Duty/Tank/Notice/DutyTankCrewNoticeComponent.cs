// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Engine;

namespace Content.Server._Duty.Tank.Notice;

/// <summary>
/// Что экипажу уже сказано про этот танк. Подсказки идут по переходам состояния (завёлся, прогрелся, сел аккумулятор),
/// а не каждый тик, поэтому нужно помнить прошлое состояние. Только сервер, вешается сам.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankCrewNoticeComponent : Component
{
    public DutyTankEngineState LastState = DutyTankEngineState.Off;
    public string? LastFault;
    public bool AutoStarting;
    public bool Warm;
    public bool Overheat;
    public bool FuelLow;
    public bool BatteryLow;
    public bool TdaCold;

    /// <summary>Когда снова можно повторить подсказку с этим ключом.</summary>
    public readonly Dictionary<string, TimeSpan> Cooldowns = new();
}
