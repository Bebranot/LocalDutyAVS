// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Duty;

/// <summary>_Duty: авторитетный цикл автомата заряжания Т-90М, события с CycleId и проверка тайминга (QTE).</summary>
public sealed partial class DutyTankTests
{
    [SidedDependency(Side.Server)] private readonly DutyTankAutoloaderSystem _autoloader = null!;

    private void SelectWeapon(EntityUid seat, EntityUid weapon)
    {
        var msg = new VehicleWeaponsSelectMessage(SEntMan.GetNetEntity(weapon))
        {
            Actor = _crew,
            UiKey = VehicleWeaponsUiKey.Key,
        };
        SEntMan.EventBus.RaiseLocalEvent(seat, msg);
    }

    private async Task<(EntityUid Turret, DutyTankAutoloaderComponent Auto, EntityUid Ap, EntityUid He, EntityUid Pkt, EntityUid Seat)> SetupPoweredGunnerAndAmmo()
    {
        await StartTank();
        await RunTicksSync(2);

        EntityUid turret = default, ap = default, he = default, pkt = default, seat = default;
        DutyTankAutoloaderComponent auto = null!;

        await Server.WaitAssertion(() =>
        {
            turret = FindProto(_tank, "DutyHardpointT90Turret");
            ap = FindProto(_tank, "DutyHardpointT90CannonAPFSDS");
            he = FindProto(_tank, "DutyHardpointT90CannonHEFrag");
            pkt = FindProto(_tank, "DutyHardpointT90PKT");
            seat = Seat("RMCSeatTankGunner");

            Assert.That(turret.IsValid(), Is.True, "Башня не найдена.");
            Assert.That(ap.IsValid(), Is.True, "БПС хардпоинт не найден.");
            Assert.That(he.IsValid(), Is.True, "ОФС хардпоинт не найден.");
            Assert.That(pkt.IsValid(), Is.True, "ПКТМ не найден.");

            _gun.SetBallisticUnspawned((ap, SEntMan.GetComponent<BallisticAmmoProviderComponent>(ap)), 4);
            _gun.SetBallisticUnspawned((he, SEntMan.GetComponent<BallisticAmmoProviderComponent>(he)), 4);
            _gun.SetBallisticUnspawned((pkt, SEntMan.GetComponent<BallisticAmmoProviderComponent>(pkt)), 50);

            _combat.SetInCombatMode(_crew, true);
            auto = SEntMan.GetComponent<DutyTankAutoloaderComponent>(turret);
        });

        return (turret, auto, ap, he, pkt, seat);
    }

    private void FireCannon(EntityUid cannon)
    {
        Assert.That(_turret.TryGetBarrelWorldRotation(cannon, out var rotation), Is.True);
        var tankMap = _transform.GetMapCoordinates(_tank);
        var target = new MapCoordinates(tankMap.Position + rotation.ToWorldVec() * 10f, tankMap.MapId);
        var gun = (cannon, SEntMan.GetComponent<GunComponent>(cannon));
        Assert.That(_gun.AttemptShoot(_crew, gun, _transform.ToCoordinates(target)), Is.True, "Выстрел из заряженного орудия должен пройти.");
    }

    /// <summary>
    /// Заводское заряжание не запускает цикл (CycleId=0); выстрел начинает цикл 1; смена снаряда
    /// отменяет цикл 1 с Superseded и запускает цикл 2; досыл и готовность завершают цикл 2.
    /// </summary>
    [Test]
    public async Task AutoloaderEventsCarryCycleIdAndCancelOnSupersede()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        var (_, auto, ap, he, _, seat) = await SetupPoweredGunnerAndAmmo();
        await Server.WaitPost(() => SelectWeapon(seat, ap));
        await RunTicksSync(4);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.ChamberedSlot, Is.EqualTo(ap), "Первый снаряд должен быть заряжен с завода.");
            Assert.That(auto.CycleId, Is.EqualTo(0u), "Заводское заряжание не должно запускать цикл АЗ.");
            Assert.That(auto.LoadingTarget, Is.Null);

            FireCannon(ap);
            Assert.That(auto.CycleId, Is.EqualTo(1u));
            Assert.That(auto.LoadMode, Is.EqualTo(DutyTankAutoloaderMode.Normal));
            Assert.That(auto.LoadingTarget, Is.EqualTo(ap));
            Assert.That(auto.ChamberedSlot, Is.Null);

            // Смена типа во время перезарядки отменяет цикл 1 и открывает цикл 2.
            SelectWeapon(seat, he);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.LastCancelledCycleId, Is.EqualTo(1u));
            Assert.That(auto.LastCancelledCannon, Is.EqualTo(ap));
            Assert.That(auto.LastCancelReason, Is.EqualTo(DutyTankLoadCancelReason.Superseded));

            Assert.That(auto.CycleId, Is.EqualTo(2u));
            Assert.That(auto.ChamberedSlot, Is.Null);
            Assert.That(auto.LoadingTarget, Is.EqualTo(he));
            Assert.That(_autoloader.TryGetWeaponLoaderState(he, out var state), Is.True);
            Assert.That(state.IsLoading, Is.True);
            Assert.That(state.IsChambered, Is.False);
            Assert.That(state.CycleId, Is.EqualTo(2u));
        });

        await RunSeconds(10.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.ChamberedSlot, Is.EqualTo(he));
            Assert.That(auto.LoadingTarget, Is.Null);
            Assert.That(auto.RamPlayed, Is.True);
            Assert.That(auto.CycleId, Is.EqualTo(2u));
        });
    }

    /// <summary>Успешное нажатие в окно QTE сокращает LoadEnd ровно на 0.5 с, тратит попытку один раз и доходит до готовности без лишних задержек.</summary>
    [Test]
    public async Task AutoloaderQteSuccessShortensByExactHalfSecondAndSingleAttempt()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        var (turret, auto, ap, _, _, seat) = await SetupPoweredGunnerAndAmmo();
        await Server.WaitPost(() =>
        {
            // Сокращаем базовое время для быстрого, но честного теста с окном QTE.
            auto.SameTypeTime = 3.0f;
            SelectWeapon(seat, ap);
        });
        await RunTicksSync(3);

        var originalLoadEnd = TimeSpan.Zero;
        uint cycleId = 0;

        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            cycleId = auto.CycleId;
            originalLoadEnd = auto.LoadEnd;
            Assert.That(auto.LoadMode, Is.EqualTo(DutyTankAutoloaderMode.Normal));
            Assert.That(auto.QteActive, Is.True);
            Assert.That(auto.QteWindowStart, Is.GreaterThan(auto.LoadStart));
            Assert.That(auto.QteWindowEnd, Is.LessThan(auto.LoadEnd - DutyTankAutoloaderComponent.QteBonusDuration));
        });

        // Ждём попадания времени в окно QTE.
        var waitToWindow = 0f;
        await Server.WaitPost(() =>
        {
            var midpoint = auto.QteWindowStart + (auto.QteWindowEnd - auto.QteWindowStart) * 0.5;
            waitToWindow = (float) Math.Max(0.0, (midpoint - _serverTiming.CurTime).TotalSeconds);
        });
        await RunSeconds(waitToWindow);

        await Server.WaitAssertion(() =>
        {
            var ok = _autoloader.TryAttemptQte((turret, auto), _crew, cycleId, pingMs: 0, out var result);
            Assert.That(ok, Is.True);
            Assert.That(result, Is.EqualTo(DutyTankQteResult.Success));
            Assert.That(auto.QteAttempted, Is.True);
            Assert.That(auto.QteActive, Is.False);
            Assert.That(auto.QteBonusApplied, Is.True);
            Assert.That(auto.LoadEnd, Is.EqualTo(originalLoadEnd - DutyTankAutoloaderComponent.QteBonusDuration));

            // Повторная попытка в тот же цикл должна быть отклонена.
            var second = _autoloader.TryAttemptQte((turret, auto), _crew, cycleId, pingMs: 0, out var secondResult);
            Assert.That(second, Is.False);
            Assert.That(secondResult, Is.EqualTo(DutyTankQteResult.None));
            Assert.That(auto.LoadEnd, Is.EqualTo(originalLoadEnd - DutyTankAutoloaderComponent.QteBonusDuration));
        });

        var remaining = 0f;
        await Server.WaitPost(() =>
            remaining = (float) Math.Max(0.0, (auto.LoadEnd - _serverTiming.CurTime).TotalSeconds) + 0.1f);
        await RunSeconds(remaining);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.ChamberedSlot, Is.EqualTo(ap));
            Assert.That(auto.LoadingTarget, Is.Null);
            Assert.That(auto.QteSucceeded, Is.True);
            Assert.That(auto.CycleId, Is.EqualTo(cycleId));
        });
    }

    /// <summary>Промах не даёт штрафа; граничное нажатие под реалистичным пингом засчитывается, а запредельный пинг ограничен.</summary>
    [Test]
    public async Task AutoloaderQteMissHasNoPenaltyAndLatencyCompensationHandlesBoundaries()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        var (turret, auto, ap, _, _, seat) = await SetupPoweredGunnerAndAmmo();
        await Server.WaitPost(() =>
        {
            auto.SameTypeTime = 3.0f;
            SelectWeapon(seat, ap);
        });
        await RunTicksSync(3);

        // 1. Промах слишком рано — без штрафа.
        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            Assert.That(auto.LoadMode, Is.EqualTo(DutyTankAutoloaderMode.Normal));
            var originalEnd = auto.LoadEnd;
            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId, pingMs: 0, out var res), Is.True);
            Assert.That(res, Is.EqualTo(DutyTankQteResult.Miss));
            Assert.That(auto.QteBonusApplied, Is.False);
            Assert.That(auto.LoadEnd, Is.EqualTo(originalEnd));
        });

        await RunSeconds(3.2f);

        // 2. Попадание сразу за правым краем при реалистичном RTT 120 мс (60 мс в одну сторону).
        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            // Сдвигаем начало цикла вместе с окном, чтобы проверка LoadStart <= effectiveTime отражала реальный цикл.
            auto.LoadStart = _serverTiming.CurTime - TimeSpan.FromMilliseconds(1000);
            auto.QteWindowStart = _serverTiming.CurTime - TimeSpan.FromMilliseconds(500);
            auto.QteWindowEnd = _serverTiming.CurTime - TimeSpan.FromMilliseconds(60);
            var originalEnd = auto.LoadEnd;

            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId, pingMs: 120, out var res), Is.True);
            Assert.That(res, Is.EqualTo(DutyTankQteResult.Success));
            Assert.That(auto.LoadEnd, Is.EqualTo(originalEnd - DutyTankAutoloaderComponent.QteBonusDuration));
        });

        await RunSeconds(3.2f);

        // 3. Чрезмерный пинг (500 мс) обрезается до MaxLatencyCompensation (150 мс) и не спасает опоздание на 260 мс.
        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            auto.LoadStart = _serverTiming.CurTime - TimeSpan.FromMilliseconds(1500);
            auto.QteWindowStart = _serverTiming.CurTime - TimeSpan.FromMilliseconds(800);
            auto.QteWindowEnd = _serverTiming.CurTime - TimeSpan.FromMilliseconds(260);
            var originalEnd = auto.LoadEnd;

            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId, pingMs: 500, out var res), Is.True);
            Assert.That(res, Is.EqualTo(DutyTankQteResult.Miss));
            Assert.That(auto.LoadEnd, Is.EqualTo(originalEnd));
        });
    }

    /// <summary>Заработанный бонус -0.5 с сохраняется при повреждении и ремонте узла АЗ ровно один раз (идемпотентно).</summary>
    [Test]
    public async Task AutoloaderQteBonusPreservedAcrossModeRescale()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        var (turret, auto, ap, _, _, seat) = await SetupPoweredGunnerAndAmmo();
        await Server.WaitPost(() => SelectWeapon(seat, ap));
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            Assert.That(auto.LoadMode, Is.EqualTo(DutyTankAutoloaderMode.Normal));
            auto.QteWindowStart = _serverTiming.CurTime - TimeSpan.FromMilliseconds(200);
            auto.QteWindowEnd = _serverTiming.CurTime + TimeSpan.FromMilliseconds(400);

            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId, pingMs: 0, out var res), Is.True);
            Assert.That(res, Is.EqualTo(DutyTankQteResult.Success));
            Assert.That(auto.QteBonusApplied, Is.True);

            // Повреждаем АЗ ниже 50 %: режим меняется Normal -> Damaged (x1.6).
            _modules.SetHealth(_tank, DutyTankModule.Autoloader, DutyTankModulesComponent.MaxHealth * 0.3f);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.LoadMode, Is.EqualTo(DutyTankAutoloaderMode.Damaged));
            Assert.That(auto.QteBonusApplied, Is.True);
            Assert.That(auto.QteAttempted, Is.True);

            var expectedDamagedDuration = TimeSpan.FromSeconds(auto.SameTypeTime * auto.DamagedMultiplier)
                                          - DutyTankAutoloaderComponent.QteBonusDuration;
            Assert.That((auto.LoadEnd - auto.LoadStart - expectedDamagedDuration).TotalMilliseconds,
                Is.InRange(-5.0, 5.0),
                "После повреждения АЗ длительность должна оставаться ровно на 0.5 с короче базовой Damaged.");

            // Чиним обратно: Damaged -> Normal. Бонус -0.5 с снова ровно один раз.
            _modules.SetHealth(_tank, DutyTankModule.Autoloader, DutyTankModulesComponent.MaxHealth);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.LoadMode, Is.EqualTo(DutyTankAutoloaderMode.Normal));
            var expectedNormalDuration = TimeSpan.FromSeconds(auto.SameTypeTime)
                                         - DutyTankAutoloaderComponent.QteBonusDuration;
            Assert.That((auto.LoadEnd - auto.LoadStart - expectedNormalDuration).TotalMilliseconds,
                Is.InRange(-5.0, 5.0),
                "После ремонта АЗ бонус QTE -0.5 с должен сохраниться ровно один раз.");
        });
    }

    /// <summary>Неавторизованный оператор (не в бою, другое оружие, неверный CycleId) не может потратить попытку QTE.</summary>
    [Test]
    public async Task AutoloaderQteRejectsUnauthorizedOperator()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        var (turret, auto, ap, _, pkt, seat) = await SetupPoweredGunnerAndAmmo();
        await Server.WaitPost(() => SelectWeapon(seat, ap));
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            auto.QteWindowStart = _serverTiming.CurTime - TimeSpan.FromMilliseconds(200);
            auto.QteWindowEnd = _serverTiming.CurTime + TimeSpan.FromMilliseconds(500);

            // Неверный CycleId.
            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId + 99, pingMs: 0, out _), Is.False);
            Assert.That(auto.QteAttempted, Is.False);

            // Выход из боевого режима.
            _combat.SetInCombatMode(_crew, false);
            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId, pingMs: 0, out _), Is.False);
            Assert.That(auto.QteAttempted, Is.False);

            // Переключение на спаренный ПКТМ.
            _combat.SetInCombatMode(_crew, true);
            SelectWeapon(seat, pkt);
            Assert.That(_autoloader.TryAttemptQte((turret, auto), _crew, auto.CycleId, pingMs: 0, out _), Is.False);
            Assert.That(auto.QteAttempted, Is.False);
        });
    }

    /// <summary>Опустошение БК во время заряжания и снятие хардпоинта отменяют цикл с точной причиной отмены.</summary>
    [Test]
    public async Task AutoloaderCancelOnRemovedHardpointAndNoAmmo()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        var (_, auto, ap, he, _, seat) = await SetupPoweredGunnerAndAmmo();
        await Server.WaitPost(() =>
        {
            auto.SameTypeTime = 2.0f;
            auto.ChangeTypeTime = 2.0f;
            SelectWeapon(seat, ap);
        });
        await RunTicksSync(3);

        // 1. БК опустел до завершения цикла -> LoadCancelled(NoAmmo), без зарядки в казённик.
        uint firstCycleId = 0;
        await Server.WaitAssertion(() =>
        {
            FireCannon(ap);
            firstCycleId = auto.CycleId;
            _gun.SetBallisticUnspawned((ap, SEntMan.GetComponent<BallisticAmmoProviderComponent>(ap)), 0);
        });
        await RunSeconds(2.3f);

        uint secondCycleId = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.ChamberedSlot, Is.Null);
            Assert.That(auto.LoadingTarget, Is.Null);
            Assert.That(auto.QteActive, Is.False);
            Assert.That(auto.LastCancelledCycleId, Is.EqualTo(firstCycleId));
            Assert.That(auto.LastCancelReason, Is.EqualTo(DutyTankLoadCancelReason.NoAmmo));

            // 2. Удаление заряжающегося хардпоинта -> LoadCancelled(WeaponRemoved).
            SelectWeapon(seat, he);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.LoadingTarget, Is.EqualTo(he));
            secondCycleId = auto.CycleId;
            SEntMan.DeleteEntity(he);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(auto.LoadingTarget, Is.Null);
            Assert.That(auto.QteActive, Is.False);
            Assert.That(auto.LastCancelledCycleId, Is.EqualTo(secondCycleId));
            Assert.That(auto.LastCancelReason, Is.EqualTo(DutyTankLoadCancelReason.WeaponRemoved));
        });
    }
}
