// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Popups;
using Content.Shared.Tools.Components;

namespace Content.Shared._RMC14.Vehicle;

// _Duty: замена RMCRepairableSystem.UseFuel — ремонт брони танка жжёт топливо обычной ванильной сварки.
public sealed partial class HardpointSystem
{
    [Dependency] private readonly SharedSolutionContainerSystem _dutySolution = default!;
    [Dependency] private readonly ItemToggleSystem _dutyToggle = default!;

    /// <summary>Машина, к которой прикручена деталь (башня, колесо); null — деталь не на машине.</summary>
    public EntityUid? DutyGetVehicleFromPart(EntityUid part)
    {
        return GetVehicleFromPart(part);
    }

    /// <summary>Доля прочности рамы 0..1; false, если у машины нет прочности.</summary>
    public bool DutyTryGetFrameFraction(EntityUid vehicle, out float fraction)
    {
        fraction = 1f;
        if (!TryComp(vehicle, out HardpointIntegrityComponent? integrity) || integrity.MaxIntegrity <= 0f)
            return false;

        fraction = Math.Clamp(integrity.Integrity / integrity.MaxIntegrity, 0f, 1f);
        return true;
    }

    /// <summary>
    /// Полевой ремонт рамы ремкомплектом (Content.Server/_Duty/Tank/Repair): не выше <paramref name="capFraction"/>
    /// и не с нуля — разбитую раму поднимает только сварка. Возвращает, сколько прочности реально добавлено.
    /// </summary>
    public float DutyRepairFrame(EntityUid vehicle, float amount, float capFraction)
    {
        if (_net.IsClient || amount <= 0f
            || !TryComp(vehicle, out HardpointIntegrityComponent? integrity) || integrity.MaxIntegrity <= 0f)
            return 0f;

        var cap = integrity.MaxIntegrity * capFraction;
        var previous = integrity.Integrity;
        if (previous <= 0f || previous >= cap)
            return 0f;

        integrity.Integrity = MathF.Min(cap, previous + amount);

        Dirty(vehicle, integrity);
        UpdateFrameDamageAppearance(vehicle, integrity);
        RaiseIntegrityChanged(vehicle);
        RefreshCanRun(vehicle);
        RefreshSupportModifiers(vehicle);
        UpdateHardpointUi(vehicle);
        _spotlight.RefreshVehicleSpotlight(vehicle);
        _weapons.RefreshSeatGunnerViews(vehicle);
        _weapons.RefreshVehicleWeaponsUi(vehicle);

        return integrity.Integrity - previous;
    }

    private bool UseWelderFuel(EntityUid tool, EntityUid user, FixedPoint2 fuelUsed, bool attempt = false)
    {
        if (!TryComp(tool, out WelderComponent? welder))
            return false;

        if (!_dutyToggle.IsActivated(tool))
        {
            _popup.PopupEntity(Loc.GetString("welder-component-welder-not-lit-message"), user, user, PopupType.SmallCaution);
            return false;
        }

        if (!_dutySolution.TryGetSolution(tool, welder.FuelSolutionName, out var solutionEnt, out var solution))
            return false;

        if (solution.GetTotalPrototypeQuantity(welder.FuelReagent) < fuelUsed)
        {
            _popup.PopupEntity(Loc.GetString("welder-component-no-fuel-message"), user, user, PopupType.SmallCaution);
            return false;
        }

        if (!attempt && _net.IsServer)
            _dutySolution.RemoveReagent(solutionEnt.Value, welder.FuelReagent, fuelUsed);

        return true;
    }
}
