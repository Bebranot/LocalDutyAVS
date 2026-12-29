// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Duty;

public sealed partial class DutyTankTests
{
    [SidedDependency(Side.Server)] private readonly DutyTankModulesSystem _tankModules = null!;

    private static readonly ProtoId<DamageTypePrototype> TestPiercingType = "Piercing";

    /// <summary>
    /// Пуля с исходным уроном &lt; 35 рикошетит/гасится с нулевым уроном и помечается от повторных коллизий,
    /// а пуля с уроном ровно 35 проходит в модель бронирования.
    /// </summary>
    [Test]
    public async Task T90MSmallArmsThresholdRicochetsBelow35AndPassesAt35()
    {
        await SetUpTank();

        await Server.WaitAssertion(() =>
        {
            var damageComp = SEntMan.GetComponent<DutyTankDamageComponent>(_tank);
            var modulesComp = SEntMan.GetComponent<DutyTankModulesComponent>(_tank);
            var initialHull = SEntMan.GetComponent<HardpointIntegrityComponent>(_tank).Integrity;
            var tankMap = _transform.GetMapCoordinates(_tank);

            // 34 урона -> обязательный рикошет с нулевым уроном
            var lightBullet = SEntMan.SpawnEntity("BulletLightRifle", new MapCoordinates(tankMap.Position + new System.Numerics.Vector2(0f, -1.6f), tankMap.MapId));
            var lightProj = SEntMan.GetComponent<ProjectileComponent>(lightBullet);
            lightProj.Damage = new DamageSpecifier(_proto.Index(TestPiercingType), FixedPoint2.New(34));

            var lightEv = new ProjectileReflectAttemptEvent(lightBullet, lightProj, false);
            SEntMan.EventBus.RaiseLocalEvent(_tank, ref lightEv);

            Assert.That(lightEv.Cancelled, Is.True, "Пуля с 34 урона должна рикошетить/останавливаться.");
            Assert.That(SEntMan.GetComponent<HardpointIntegrityComponent>(_tank).Integrity, Is.EqualTo(initialHull));
            var frontRelikt = damageComp.ReliktSectorCharge.TryGetValue(DutyTankArmorSector.Front, out var charge)
                ? charge
                : DutyTankDamageComponent.MaxReliktSectorCharge;
            Assert.That(frontRelikt, Is.EqualTo(DutyTankDamageComponent.MaxReliktSectorCharge));

            foreach (var module in System.Enum.GetValues<DutyTankModule>())
            {
                Assert.That(_tankModules.GetHealth(_tank, module, modulesComp), Is.EqualTo(100f));
            }

            // 35 урона -> проходит порог в модель брони (не отклоняется правилом стрелкового оружия)
            var heavyBullet = SEntMan.SpawnEntity("BulletLightRifle", new MapCoordinates(tankMap.Position + new System.Numerics.Vector2(0f, -1.6f), tankMap.MapId));
            var heavyProj = SEntMan.GetComponent<ProjectileComponent>(heavyBullet);
            heavyProj.Damage = new DamageSpecifier(_proto.Index(TestPiercingType), FixedPoint2.New(35));

            var heavyEv = new ProjectileReflectAttemptEvent(heavyBullet, heavyProj, false);
            SEntMan.EventBus.RaiseLocalEvent(_tank, ref heavyEv);

            Assert.That(heavyEv.Cancelled, Is.False, "Пуля с 35 урона должна попадать в модель брони.");
        });
    }

    /// <summary>
    /// У мехвода нет компонента/интерфейса выбора вооружения, а в списке наводчика отсутствуют каток, броня и корпус башни.
    /// </summary>
    [Test]
    public async Task T90MDriverHasNoWeaponsUiAndSelectorExcludesWheel()
    {
        await SetUpTank();

        await Server.WaitAssertion(() =>
        {
            var driverSeat = Seat("RMCSeatTankDriver");
            Assert.That(SEntMan.HasComponent<VehicleWeaponsSeatComponent>(driverSeat), Is.False,
                "У кресла мехвода не должно быть VehicleWeaponsSeatComponent.");

            Assert.That(_ui.HasUi(driverSeat, VehicleWeaponsUiKey.Key), Is.False,
                "У кресла мехвода не должно быть VehicleWeaponsUiKey.");
        });

        await Sit("RMCSeatTankGunner");

        await Server.WaitAssertion(() =>
        {
            var gunnerSeat = Seat("RMCSeatTankGunner");
            var seatComp = SEntMan.GetComponent<VehicleWeaponsSeatComponent>(gunnerSeat);
            var types = seatComp.Ui.Hardpoints.Select(h => h.HardpointType).ToList();

            Assert.That(types, Does.Not.Contain("HardpointTypeWheel"), "Каток/гусеницы не должны попадать в селектор.");
            Assert.That(types, Does.Not.Contain("HardpointTypeArmor"), "ДЗ Реликт не должна попадать в селектор.");
            Assert.That(types, Does.Not.Contain("HardpointTypeTurret"), "Корпус башни не должен попадать в селектор.");
            Assert.That(seatComp.Ui.Hardpoints.Count, Is.EqualTo(5), "Ожидались 3 типа 125мм, ПКТМ и Корд.");
        });
    }

    /// <summary>
    /// Выстрел 125мм выбрасывает один реальный поддон снаружи танка (не в интерьере),
    /// а отказ автомата заряжания не запускает детонацию/cook-off БК.
    /// </summary>
    [Test]
    public async Task T90MStubEjectsOutsideAndAutoloaderFailureDoesNotCookOff()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        EntityUid cannon = default;
        MapId tankMapId = default;
        MapId interiorMapId = default;

        await Server.WaitAssertion(() =>
        {
            tankMapId = SEntMan.GetComponent<TransformComponent>(_tank).MapID;
            interiorMapId = SEntMan.GetComponent<TransformComponent>(_crew).MapID;

            cannon = FindProto(_tank, "DutyHardpointT90CannonAPFSDS");
            var msg = new VehicleWeaponsSelectMessage(SEntMan.GetNetEntity(cannon))
            {
                Actor = _crew,
                UiKey = VehicleWeaponsUiKey.Key,
            };
            SEntMan.EventBus.RaiseLocalEvent(Seat("RMCSeatTankGunner"), msg);
            _combat.SetInCombatMode(_crew, true);
            _gun.SetBallisticUnspawned((cannon, SEntMan.GetComponent<BallisticAmmoProviderComponent>(cannon)), 3);

            Assert.That(_turret.TryGetBarrelWorldRotation(cannon, out var rotation), Is.True);
            var tankPos = _transform.GetMapCoordinates(_tank);
            var target = new MapCoordinates(tankPos.Position + rotation.ToWorldVec() * 12f, tankPos.MapId);
            Assert.That(_gun.AttemptShoot(_crew, (cannon, SEntMan.GetComponent<GunComponent>(cannon)), _transform.ToCoordinates(target)), Is.True);
        });

        // Ждём дольше StubDelay (1.1с) + максимального времени полёта поддона (~0.63с)
        await RunSeconds(2.1f);

        await Server.WaitAssertion(() =>
        {
            var stubs = new System.Collections.Generic.List<(MapId Map, float Dist)>();
            var tankWorld = _transform.GetWorldPosition(_tank);
            var q = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (q.MoveNext(out var uid, out var meta, out var xform))
            {
                if (meta.EntityPrototype?.ID != "DutyTankSpentStub125")
                    continue;

                stubs.Add((xform.MapID, (_transform.GetWorldPosition(uid) - tankWorld).Length()));
            }

            Assert.That(stubs.Count, Is.EqualTo(1), "После одного выстрела 125мм должен появиться ровно один поддон.");
            Assert.That(stubs[0].Map, Is.EqualTo(tankMapId), "Поддон должен оказаться на внешней карте танка.");
            Assert.That(stubs[0].Map, Is.Not.EqualTo(interiorMapId), "Поддон не должен спавниться в интерьере.");
            Assert.That(stubs[0].Dist, Is.GreaterThan(1.0f), "Поддон должен улететь за пределы корпуса.");

            // Поломка АЗ отдельно от боеукладки: cook-off не начинается.
            var modules = SEntMan.GetComponent<DutyTankModulesComponent>(_tank);
            _tankModules.Damage(_tank, DutyTankModule.Autoloader, 100f, modules);
            Assert.That(modules.CookOffActive, Is.False, "Отказ АЗ не должен запускать возгорание БК.");
            Assert.That(_mobState.IsAlive(_crew), Is.True, "Экипаж должен оставаться жив.");
        });
    }
}
