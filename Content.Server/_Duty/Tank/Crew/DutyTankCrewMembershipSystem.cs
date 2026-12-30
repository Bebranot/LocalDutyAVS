// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;

namespace Content.Server._Duty.Tank.Crew;

/// <summary>
/// Серверный источник истины по составу экипажа Т-90М.
/// Объединяет всех пассажиров из интерьера танка и всех, кто пристёгнут к креслам на карте интерьера.
/// Не зависит от активной камеры, вьюпорта или цели глаза игрока.
/// </summary>
public sealed class DutyTankCrewMembershipSystem : EntitySystem
{
    [Dependency] private readonly SharedDutyTankCrewSystem _crew = default!;

    /// <summary>
    /// Возвращает дедуплицированный набор членов экипажа указанного танка.
    /// </summary>
    public HashSet<EntityUid> GetCrewMembers(EntityUid tank)
    {
        var members = new HashSet<EntityUid>();
        GetCrewMembers(tank, members);
        return members;
    }

    /// <summary>
    /// Заполняет переданный набор дедуплицированным списком членов экипажа указанного танка.
    /// </summary>
    public void GetCrewMembers(EntityUid tank, HashSet<EntityUid> outMembers)
    {
        if (!_crew.IsTankScoped(tank))
            return;

        if (!TryComp<VehicleInteriorComponent>(tank, out var interior))
            return;

        if (!interior.Map.Valid || TerminatingOrDeleted(interior.Map))
            return;

        foreach (var passenger in interior.Passengers)
        {
            if (!passenger.Valid || TerminatingOrDeleted(passenger))
                continue;

            // Исключаем устаревшие записи о пассажирах, физически уже покинувших карту интерьера, и враждебных ксеносов.
            if (Transform(passenger).MapUid != interior.Map)
                continue;

            if (TryComp<VehicleInteriorOccupantComponent>(passenger, out var occupant) && occupant.IsXeno)
                continue;

            outMembers.Add(passenger);
        }

        var straps = EntityQueryEnumerator<StrapComponent, TransformComponent>();
        while (straps.MoveNext(out _, out var strap, out var xform))
        {
            if (xform.MapUid != interior.Map)
                continue;

            foreach (var buckled in strap.BuckledEntities)
            {
                if (!buckled.Valid || TerminatingOrDeleted(buckled))
                    continue;

                if (TryComp<VehicleInteriorOccupantComponent>(buckled, out var occupant) && occupant.IsXeno)
                    continue;

                outMembers.Add(buckled);
            }
        }
    }
}
