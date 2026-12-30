// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.Ghost.Components;

namespace Content.Shared._Duty.Tank.Marks;

/// <summary>
/// Общие для клиента и сервера проверки прав танка:
/// - <see cref="TryGetCommanderTank"/> — строго командир (постоянные метки СКМ, номера 1–3, голосовой доклад);
/// - <see cref="TryGetCrewPointerTank"/> — любой допустимый член экипажа Т-90М (временная указка Shift+СКМ).
/// </summary>
public abstract class SharedDutyTankMarksSystem : EntitySystem
{
    public const int MaxMarks = 3;
    public const int MaxPointers = 6;
    public const float MaxRange = 30f;
    public const float RemoveRadius = 0.75f;
    public const float PointerMaxRange = MaxRange;
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan PointerLifetime = TimeSpan.FromSeconds(4);

    [Dependency] protected SharedDutyTankCrewSystem Crew = default!;

    /// <summary>Направление «на N часов» от носа корпуса: 12 — прямо по курсу, 3 — справа.</summary>
    public static int ClockHour(Vector2 offset, Angle hull)
    {
        var relative = (offset.ToWorldAngle() - hull).Degrees;
        var hour = (int) Math.Round(-relative / 30.0);
        hour = ((hour % 12) + 12) % 12;
        return hour == 0 ? 12 : hour;
    }

    /// <summary>
    /// Командир — тот, кто пристёгнут к оружейному месту, которое не основное (это наводчик) и не место мехвода
    /// (у мехвода тоже есть VehicleWeaponsSeat для вспомогательных узлов).
    /// Используется для постоянных меток СКМ и их голосовых докладов.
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

    /// <summary>
    /// Право на временную указку Shift+СКМ: командир, наводчик, мехвод или стоящий пассажир
    /// внутри танка Т-90М (призраки и враждебные ксеносы исключены).
    /// </summary>
    public bool TryGetCrewPointerTank(EntityUid user, out EntityUid tank, out DutyTankCrewRole role)
    {
        tank = EntityUid.Invalid;
        role = DutyTankCrewRole.Passenger;

        if (!user.Valid || TerminatingOrDeleted(user) || HasComp<GhostComponent>(user))
            return false;

        if (TryComp<VehicleInteriorOccupantComponent>(user, out var occupant) && occupant.IsXeno)
            return false;

        if (!Crew.TryGetCrewTank(user, out tank))
            return false;

        role = Crew.GetCrewRole(user, tank);
        return true;
    }
}
