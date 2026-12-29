// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Duty;

public sealed partial class DutyTankTests
{
    [SidedDependency(Side.Server)] private readonly SharedActionsSystem _selectorActions = null!;

    private int CountHardpointActions(EntityUid user)
    {
        return _selectorActions.GetActions(user).Count(pair => SEntMan.HasComponent<VehicleHardpointActionComponent>(pair.Owner));
    }

    /// <summary>
    /// У наводчика и командира Т-90М нет лишних действий выбора снарядов на панели 1–9,
    /// а уже созданные ранее действия удаляются при посадке/обновлении.
    /// </summary>
    [Test]
    public async Task T90MWeaponsSeatsSuppressAndCleanHotbarActions()
    {
        await SetUpTank();

        await Server.WaitAssertion(() =>
        {
            EntityUid? stray = null;
            Assert.That(_selectorActions.AddAction(_crew, ref stray, "ActionVehicleSelectHardpoint"), Is.True);
            Assert.That(stray, Is.Not.Null);
            SEntMan.EnsureComponent<VehicleHardpointActionComponent>(stray!.Value);
            Assert.That(CountHardpointActions(_crew), Is.EqualTo(1));
        });

        await Sit("RMCSeatTankGunner");

        await Server.WaitAssertion(() =>
        {
            var seat = Seat("RMCSeatTankGunner");
            var seatComp = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(seat);
            Assert.That(seatComp.AllowHotbarSelection, Is.False);
            Assert.That(CountHardpointActions(_crew), Is.Zero, "У наводчика не должно быть действий выбора оружия на 1–9.");
        });

        await Server.WaitAssertion(() => Assert.That(_buckle.TryUnbuckle(_crew, _crew), Is.True));
        await Sit("RMCSeatTankCommander");

        await Server.WaitAssertion(() =>
        {
            var seat = Seat("RMCSeatTankCommander");
            var seatComp = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(seat);
            Assert.That(seatComp.AllowHotbarSelection, Is.False);
            Assert.That(CountHardpointActions(_crew), Is.Zero, "У командира не должно быть действий выбора оружия на 1–9.");
        });
    }

    /// <summary>
    /// UI различает выбранный (запрошенный) тип снаряда и снаряд, реально находящийся в казённике,
    /// а также передаёт отдельные короткие русские имена и спрайты для БОПС/ОФС/КС/ПКТМ/Корд.
    /// </summary>
    [Test]
    public async Task T90MWeaponsUiDistinguishesSelectedFromChambered()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        EntityUid apfsds = default;
        EntityUid hefrag = default;
        EntityUid seat = default;

        await Server.WaitAssertion(() =>
        {
            seat = Seat("RMCSeatTankGunner");
            apfsds = FindProto(_tank, "DutyHardpointT90CannonAPFSDS");
            hefrag = FindProto(_tank, "DutyHardpointT90CannonHEFrag");
            var heat = FindProto(_tank, "DutyHardpointT90CannonHEAT");
            var pkt = FindProto(_tank, "DutyHardpointT90PKT");

            _gun.SetBallisticUnspawned((apfsds, SEntMan.GetComponent<BallisticAmmoProviderComponent>(apfsds)), 4);
            _gun.SetBallisticUnspawned((hefrag, SEntMan.GetComponent<BallisticAmmoProviderComponent>(hefrag)), 4);
            _gun.SetBallisticUnspawned((heat, SEntMan.GetComponent<BallisticAmmoProviderComponent>(heat)), 3);

            var selectApfsds = new VehicleWeaponsSelectMessage(SEntMan.GetNetEntity(apfsds), keepSelected: true)
            {
                Actor = _crew,
                UiKey = VehicleWeaponsUiKey.Key,
            };
            SEntMan.EventBus.RaiseLocalEvent(seat, selectApfsds);

            var ui = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(seat).Ui;
            var iconStates = ui.Hardpoints
                .Where(h => !string.IsNullOrEmpty(h.IconState))
                .Select(h => h.IconState!)
                .ToList();
            Assert.That(iconStates, Has.Count.GreaterThanOrEqualTo(4));
            Assert.That(iconStates.Distinct().Count(), Is.EqualTo(iconStates.Count), "Оружие и снаряды должны иметь разные иконки.");

            var apEntry = ui.Hardpoints.First(h => h.MountedEntity == SEntMan.GetNetEntity(apfsds));
            Assert.That(apEntry.ShortName, Is.EqualTo(_loc.GetString("duty-tank-weapons-short-apfsds")));
            var pktEntry = ui.Hardpoints.First(h => h.MountedEntity == SEntMan.GetNetEntity(pkt));
            Assert.That(pktEntry.ShortName, Is.EqualTo(_loc.GetString("duty-tank-weapons-short-pkt")));
        });

        await RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            var ui = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(seat).Ui;
            Assert.That(ui.ChamberedWeapon, Is.EqualTo(SEntMan.GetNetEntity(apfsds)), "Первый тип должен быть сразу в стволе.");

            var selectHe = new VehicleWeaponsSelectMessage(SEntMan.GetNetEntity(hefrag), keepSelected: true)
            {
                Actor = _crew,
                UiKey = VehicleWeaponsUiKey.Key,
            };
            SEntMan.EventBus.RaiseLocalEvent(seat, selectHe);
        });

        await RunSeconds(0.6f);

        await Server.WaitAssertion(() =>
        {
            var ui = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(seat).Ui;
            var heNet = SEntMan.GetNetEntity(hefrag);
            var heEntry = ui.Hardpoints.First(h => h.MountedEntity == heNet);

            Assert.That(heEntry.Selected, Is.True);
            Assert.That(heEntry.IsLoadingTarget, Is.True, "ОФС должен быть отмечен как заряжающийся.");
            Assert.That(heEntry.IsChambered, Is.False, "ОФС не должен считаться в стволе до конца заряжания.");
            Assert.That(ui.ChamberedWeapon, Is.Null, "Во время смены типа казённик должен отображаться пустым.");
        });
    }

    /// <summary>
    /// Повторный клик в боевом селекторе (keepSelected = true) не сбрасывает активное оружие.
    /// </summary>
    [Test]
    public async Task T90MWeaponsSelectKeepSelectedPreventsDeselect()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        await Server.WaitAssertion(() =>
        {
            var seat = Seat("RMCSeatTankGunner");
            var apfsds = FindProto(_tank, "DutyHardpointT90CannonAPFSDS");
            var msg = new VehicleWeaponsSelectMessage(SEntMan.GetNetEntity(apfsds), keepSelected: true)
            {
                Actor = _crew,
                UiKey = VehicleWeaponsUiKey.Key,
            };

            SEntMan.EventBus.RaiseLocalEvent(seat, msg);
            SEntMan.EventBus.RaiseLocalEvent(seat, msg);

            Assert.That(_gun.TryGetGun(_crew, out var selected), Is.True);
            Assert.That(selected.Owner, Is.EqualTo(apfsds));
        });
    }

    /// <summary>
    /// Вставание с места сбрасывает выбор оператора; разрушение корпуса блокирует выбор и отражается в UI.
    /// </summary>
    [Test]
    public async Task T90MWeaponsUiClearsOnUnstrapAndHullDestruction()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        EntityUid seat = default;
        EntityUid apfsds = default;

        await Server.WaitAssertion(() =>
        {
            seat = Seat("RMCSeatTankGunner");
            apfsds = FindProto(_tank, "DutyHardpointT90CannonAPFSDS");
            var msg = new VehicleWeaponsSelectMessage(SEntMan.GetNetEntity(apfsds), keepSelected: true)
            {
                Actor = _crew,
                UiKey = VehicleWeaponsUiKey.Key,
            };
            SEntMan.EventBus.RaiseLocalEvent(seat, msg);
            Assert.That(_gun.TryGetGun(_crew, out _), Is.True);

            var hull = SEntMan.GetComponent<HardpointIntegrityComponent>(_tank);
            hull.Integrity = 0f;

            SEntMan.EventBus.RaiseLocalEvent(seat, msg);
            var ui = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(seat).Ui;
            Assert.That(ui.HullDestroyed, Is.True);
            Assert.That(ui.CanOperate, Is.False);
            Assert.That(_gun.TryGetGun(_crew, out _), Is.False, "При разрушенном корпусе выбор оружия должен очищаться.");

            Assert.That(_buckle.TryUnbuckle(_crew, _crew), Is.True);
        });

        // RemCompDeferred<VehicleWeaponsOperatorComponent> выполняется в конце тика.
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<VehicleWeaponsOperatorComponent>(_crew), Is.False);
            Assert.That(_ui.IsUiOpen(seat, VehicleWeaponsUiKey.Key, _crew), Is.False);
        });
    }
}
