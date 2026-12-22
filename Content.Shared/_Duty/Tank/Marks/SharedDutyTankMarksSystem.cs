// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;

namespace Content.Shared._Duty.Tank.Marks;

/// <summary>
/// Общая для клиента и сервера проверка «сидит ли игрок на месте командира».
/// Клиент по ней решает, перехватывать ли СКМ, сервер — принимать ли запрос; правило должно совпадать.
/// </summary>
public abstract class SharedDutyTankMarksSystem : EntitySystem
{
    public const int MaxMarks = 3;
    public const float MaxRange = 30f;
    public const float RemoveRadius = 0.75f;
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Командир — тот, кто пристёгнут к оружейному месту, которое не основное (это наводчик) и не место мехвода
    /// (у мехвода тоже есть VehicleWeaponsSeat для вспомогательных узлов).
    /// </summary>
    public bool TryGetCommanderTank(EntityUid user, out EntityUid tank)
    {
        tank = EntityUid.Invalid;

        if (!TryComp(user, out BuckleComponent? buckle) || buckle.BuckledTo is not { } seat)
            return false;

        if (!TryComp(seat, out VehicleWeaponsSeatComponent? weaponsSeat) ||
            weaponsSeat.IsPrimaryOperatorSeat ||
            HasComp<VehicleDriverSeatComponent>(seat))
        {
            return false;
        }

        if (!TryComp(user, out VehicleWeaponsOperatorComponent? op) ||
            op.Vehicle is not { } vehicle ||
            TerminatingOrDeleted(vehicle) ||
            !HasComp<VehicleEnterComponent>(vehicle))
        {
            return false;
        }

        tank = vehicle;
        return true;
    }
}
