// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.Vehicle.Components;

namespace Content.Shared._Duty.Tank.Crew;

/// <summary>
/// Роль члена экипажа внутри танка Т-90М.
/// </summary>
public enum DutyTankCrewRole : byte
{
    Passenger = 0,
    Commander = 1,
    Gunner = 2,
    Driver = 3,
}

/// <summary>
/// Общая для клиента и сервера проверка принадлежности к экипажу Т-90М и ролей.
/// Принадлежность определяется только физическим нахождением внутри интерьера или в кресле танка,
/// а не активной камерой, прицелом или вьюпортом.
/// </summary>
public sealed class SharedDutyTankCrewSystem : EntitySystem
{
    /// <summary>Дальность крика (!!) наружу из танка при закрытом люке.</summary>
    public const float ClosedHatchShoutOutRange = 4f;

    /// <summary>Дальность крика (!!) наружу из танка при открытом люке.</summary>
    public const float OpenHatchShoutOutRange = 8f;

    /// <summary>Дальность обычной речи снаружи внутрь танка при открытом люке.</summary>
    public const float OpenHatchOutsideSpeechRange = 6f;

    /// <summary>Дальность крика (!!) снаружи внутрь танка при открытом люке.</summary>
    public const float OpenHatchOutsideShoutRange = 8f;

    /// <summary>Дальность крика (!!) снаружи внутрь танка при закрытом люке.</summary>
    public const float ClosedHatchOutsideShoutRange = 4f;

    /// <summary>
    /// Крик экипажа — реплика, заканчивающаяся минимум двумя восклицательными знаками подряд после TrimEnd().
    /// Одиночный '!' и '!!' в середине предложения криком не считаются.
    /// </summary>
    public static bool IsCrewShout(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return false;

        var trimmed = message.TrimEnd();
        return trimmed.Length >= 2 && trimmed[^1] == '!' && trimmed[^2] == '!';
    }

    /// <summary>
    /// Ограничиваем новые правила связи и экипажа только танками семейства Т-90М,
    /// не затрагивая прочую технику RMC.
    /// </summary>
    public bool IsTankScoped(EntityUid tank)
    {
        if (!tank.Valid || TerminatingOrDeleted(tank))
            return false;

        return HasComp<DutyTankDriveComponent>(tank) || HasComp<DutyTankAudioComponent>(tank);
    }

    /// <summary>
    /// Возвращает танк Т-90М, в котором физически находится пользователь (в интерьере или пристёгнут к креслу).
    /// Переключение внешней камеры, прицела или вьюпорта членство не меняет.
    /// </summary>
    public bool TryGetCrewTank(EntityUid user, out EntityUid tank)
    {
        tank = EntityUid.Invalid;

        if (!user.Valid || TerminatingOrDeleted(user))
            return false;

        if (TryComp<VehicleInteriorOccupantComponent>(user, out var occupant) &&
            IsTankScoped(occupant.Vehicle))
        {
            tank = occupant.Vehicle;
            return true;
        }

        if (TryComp<VehicleWeaponsOperatorComponent>(user, out var weaponsOp) &&
            weaponsOp.Vehicle is { } weaponsVehicle &&
            IsTankScoped(weaponsVehicle))
        {
            tank = weaponsVehicle;
            return true;
        }

        if (TryComp<VehicleOperatorComponent>(user, out var vehicleOp) &&
            vehicleOp.Vehicle is { } operatedVehicle &&
            IsTankScoped(operatedVehicle))
        {
            tank = operatedVehicle;
            return true;
        }

        if (TryComp<BuckleComponent>(user, out var buckle) &&
            buckle.BuckledTo is { } seat &&
            seat.Valid &&
            !TerminatingOrDeleted(seat))
        {
            var mapUid = Transform(seat).MapUid;
            if (mapUid is { Valid: true } &&
                TryComp<VehicleInteriorLinkComponent>(mapUid.Value, out var link) &&
                IsTankScoped(link.Vehicle))
            {
                tank = link.Vehicle;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Определяет текущую роль пользователя в указанном танке Т-90М.
    /// </summary>
    public DutyTankCrewRole GetCrewRole(EntityUid user, EntityUid tank)
    {
        if (!IsTankScoped(tank) || !TryGetCrewTank(user, out var userTank) || userTank != tank)
            return DutyTankCrewRole.Passenger;

        if (TryComp<BuckleComponent>(user, out var buckle) &&
            buckle.BuckledTo is { } seat &&
            seat.Valid &&
            !TerminatingOrDeleted(seat))
        {
            if (HasComp<VehicleDriverSeatComponent>(seat))
                return DutyTankCrewRole.Driver;

            if (TryComp<VehicleWeaponsSeatComponent>(seat, out var weaponsSeat))
            {
                return weaponsSeat.IsPrimaryOperatorSeat
                    ? DutyTankCrewRole.Gunner
                    : DutyTankCrewRole.Commander;
            }
        }

        if (TryComp<VehicleOperatorComponent>(user, out var vehicleOp) && vehicleOp.Vehicle == tank)
            return DutyTankCrewRole.Driver;

        return DutyTankCrewRole.Passenger;
    }

    /// <summary>
    /// Истина, если обе сущности физически относятся к экипажу одного и того же танка Т-90М.
    /// </summary>
    public bool AreSameTankCrew(EntityUid first, EntityUid second)
    {
        return TryGetCrewTank(first, out var firstTank) &&
               TryGetCrewTank(second, out var secondTank) &&
               firstTank == secondTank;
    }
}
