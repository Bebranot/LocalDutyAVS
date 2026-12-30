// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._Duty.Tank;
using Content.Server._Duty.Tank.Crew;
using Content.Server._Duty.Tank.Marks;
using Content.Server.Pointing.Components;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Marks;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.DragDrop;
using Content.Shared.Mobs;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Duty;

/// <summary>
/// _Duty: интеграционные тесты временной указки командира (Shift+СКМ, задача 1)
/// и вытаскивания человека наружу через точку выхода интерьера (задача 10).
/// </summary>
public sealed partial class DutyTankTests
{
    [SidedDependency(Side.Server)] private readonly PullingSystem _pullingSys = null!;
    [SidedDependency(Side.Server)] private readonly SharedStealthSystem _stealthSys = null!;

    /// <summary>
    /// Указка командира (Shift+СКМ) рассылается только экипажу своего танка, не спавнит мировую стрелку,
    /// не занимает слот постоянных меток, не запускает озвучку дальности, скрывает замаскированные цели
    /// и корректно чистится по истечении и удалении танка.
    /// </summary>
    [Test]
    public async Task CommanderPointingIsCrewOnlyAndDoesNotTouchMarks()
    {
        await SetUpTank();
        var sessions = await Server.AddDummySessions(4);
        var commanderSession = sessions[0];
        var gunnerSession = sessions[1];
        var outsiderSession = sessions[2];
        var otherTankSession = sessions[3];

        EntityUid gunner = default;
        EntityUid otherTank = default;
        EntityUid otherCrew = default;
        EntityUid visibleTarget = default;
        EntityUid stealthTarget = default;

        await Server.WaitPost(() =>
        {
            Server.PlayerMan.SetAttachedEntity(commanderSession, _crew);

            gunner = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 0.5f, 3.0f));
            Server.PlayerMan.SetAttachedEntity(gunnerSession, gunner);

            var outsider = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 5.5f, 1.5f));
            Server.PlayerMan.SetAttachedEntity(outsiderSession, outsider);

            otherTank = SpawnReadyTankAt(12.5f, 0.5f);
            otherCrew = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 12.5f, 3.0f));
            Server.PlayerMan.SetAttachedEntity(otherTankSession, otherCrew);

            visibleTarget = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 6.5f, 0.5f));
            stealthTarget = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 4.5f, -1.5f));
            var stealth = SEntMan.EnsureComponent<StealthComponent>(stealthTarget);
            _stealthSys.SetVisibility(stealthTarget, 0.1f, stealth);

            SEntMan.SpawnEntity("WallSolid", new EntityCoordinates(_grid, 0.5f, 6.5f));
        });

        await BoardTank(gunner, _tank);
        await BoardTank(otherCrew, otherTank);
        await Sit("RMCSeatTankCommander");

        await Server.WaitPost(() =>
        {
            var gunnerSeat = FindSeatOnTank(_tank, "RMCSeatTankGunner");
            _transform.SetCoordinates(gunner, SEntMan.GetComponent<TransformComponent>(gunnerSeat).Coordinates);
            Assert.That(_buckle.TryBuckle(gunner, gunner, gunnerSeat), Is.True);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var targetCoords = new EntityCoordinates(_grid, 5.5f, 0.5f);
            var voice = SEntMan.EnsureComponent<DutyTankCrewVoiceComponent>(_tank);
            var initialUtterance = voice.UtteranceId;

            // Валидная указка по открытой точке снаружи.
            var handled = _marks.TryCrewPoint(commanderSession, targetCoords, EntityUid.Invalid, out var succeeded);
            Assert.That(handled, Is.True);
            Assert.That(succeeded, Is.True);

            // Нет мировой PointingArrow в PVS, нет постоянной метки и нет озвучки дальности.
            var arrowQuery = SEntMan.AllEntityQueryEnumerator<PointingArrowComponent>();
            Assert.That(arrowQuery.MoveNext(out _), Is.False, "Указка командира не должна спавнить мировую стрелку.");
            Assert.That(SEntMan.HasComponent<DutyTankMarksComponent>(_tank), Is.False,
                "Shift+СКМ не должна ставить постоянную метку или занимать её слот.");
            Assert.That(voice.UtteranceId, Is.EqualTo(initialUtterance),
                "Shift+СКМ не должна запускать голосовой доклад дальности.");

            var ptr = SEntMan.GetComponent<DutyTankPointerComponent>(_tank);
            Assert.That(ptr.Pointers.Count, Is.EqualTo(1));
            Assert.That(ptr.Pointers.TryGetValue(_crew, out var commanderPtr), Is.True);
            Assert.That(ptr.Recipients, Contains.Item(commanderSession));
            Assert.That(ptr.Recipients, Contains.Item(gunnerSession));
            Assert.That(ptr.Recipients, Does.Not.Contain(outsiderSession));
            Assert.That(ptr.Recipients, Does.Not.Contain(otherTankSession));
            Assert.That(float.IsFinite(commanderPtr.RelativeAngleRad), Is.True);
            Assert.That(commanderPtr.SenderRole, Is.EqualTo(DutyTankCrewRole.Commander));

            // Повторная указка по видимой сущности заменяет предыдущую без дублирования.
            var visibleCoords = SEntMan.GetComponent<TransformComponent>(visibleTarget).Coordinates;
            Assert.That(_marks.TryCrewPoint(commanderSession, visibleCoords, visibleTarget, out var entityOk), Is.True);
            Assert.That(entityOk, Is.True);
            Assert.That(ptr.Pointers.Count, Is.EqualTo(1));
            Assert.That(ptr.Pointers[_crew].TargetEntity, Is.EqualTo(visibleTarget));
            Assert.That(ptr.Pointers[_crew].TargetName, Is.Not.Null.And.Not.Empty);

            // Указка на замаскированную цель отклоняется без утечки имени/сущности.
            var stealthCoords = SEntMan.GetComponent<TransformComponent>(stealthTarget).Coordinates;
            Assert.That(_marks.TryCrewPoint(commanderSession, stealthCoords, stealthTarget, out var stealthOk), Is.True);
            Assert.That(stealthOk, Is.False);
            Assert.That(ptr.Pointers[_crew].TargetEntity, Is.EqualTo(visibleTarget));

            // Указка за стеной или вне дальности отклоняется.
            var behindWall = new EntityCoordinates(_grid, 0.5f, 10.5f);
            Assert.That(_marks.TryCrewPoint(commanderSession, behindWall, EntityUid.Invalid, out var occludedOk), Is.True);
            Assert.That(occludedOk, Is.False);
            var tooFar = new EntityCoordinates(_grid, 80f, 80f);
            Assert.That(_marks.TryCrewPoint(commanderSession, tooFar, EntityUid.Invalid, out var farOk), Is.True);
            Assert.That(farOk, Is.False);

            // При внешнем обзоре клик по интерьеру отклоняется (без смешивания карт).
            var interiorCoords = SEntMan.GetComponent<TransformComponent>(_crew).Coordinates;
            Assert.That(_marks.TryCrewPoint(commanderSession, interiorCoords, EntityUid.Invalid, out var interiorWhileOutsideOk), Is.True);
            Assert.That(interiorWhileOutsideOk, Is.False);

            // При виде из салона клик по интерьеру оставляется стандартной системе указания,
            // а поддельный клик по внешней карте отклоняется без проекции.
            var eyeSys = SEntMan.System<SharedEyeSystem>();
            var eye = SEntMan.GetComponent<EyeComponent>(_crew);
            var prevTarget = eye.Target;
            var hasToggle = SEntMan.TryGetComponent<VehicleViewToggleComponent>(_crew, out var toggle);
            var toggledViaEvent = false;
            try
            {
                if (hasToggle && toggle!.IsOutside)
                {
                    var toggleEv = new VehicleToggleViewActionEvent { Performer = _crew };
                    SEntMan.EventBus.RaiseLocalEvent(_crew, toggleEv);
                    toggledViaEvent = true;
                }
                else
                {
                    eyeSys.SetTarget(_crew, null, eye);
                }

                Assert.That(_marks.TryCrewPoint(commanderSession, interiorCoords, EntityUid.Invalid, out _), Is.False);
                Assert.That(_marks.TryCrewPoint(commanderSession, targetCoords, EntityUid.Invalid, out var exteriorWhileInsideOk), Is.True);
                Assert.That(exteriorWhileInsideOk, Is.False);
            }
            finally
            {
                if (toggledViaEvent)
                {
                    var restoreEv = new VehicleToggleViewActionEvent { Performer = _crew };
                    SEntMan.EventBus.RaiseLocalEvent(_crew, restoreEv);
                }
                else
                {
                    eyeSys.SetTarget(_crew, prevTarget, eye);
                }
            }

            // Одновременная указка наводчика не затирает указку командира и не запускает озвучку дальности.
            Assert.That(_marks.TryCrewPoint(gunnerSession, targetCoords, EntityUid.Invalid, out var gunnerOk), Is.True);
            Assert.That(gunnerOk, Is.True);
            Assert.That(ptr.Pointers.Count, Is.EqualTo(2));
            Assert.That(ptr.Pointers[_crew].TargetEntity, Is.EqualTo(visibleTarget));
            Assert.That(ptr.Pointers[gunner].SenderRole, Is.EqualTo(DutyTankCrewRole.Gunner));
            Assert.That(voice.UtteranceId, Is.EqualTo(initialUtterance),
                "Shift+СКМ наводчика не должна запускать голосовой доклад дальности.");

            // Постоянные метки СКМ остаются строго командирскими.
            SendMarkRequest(gunnerSession, targetCoords);
            Assert.That(SEntMan.HasComponent<DutyTankMarksComponent>(_tank), Is.False,
                "Наводчик не должен ставить постоянную метку СКМ.");

            // Обычная метка СКМ командира продолжает работать независимо.
            SendMarkRequest(commanderSession, targetCoords);
            Assert.That(SEntMan.GetComponent<DutyTankMarksComponent>(_tank).Marks.Count, Is.EqualTo(1));
        });

        // После истечения срока жизни указка автоматически снимается.
        await RunSeconds((float) SharedDutyTankMarksSystem.PointerLifetime.TotalSeconds + 1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<DutyTankPointerComponent>(_tank), Is.False,
                "Истёкшая указка должна удаляться.");
            Assert.That(SEntMan.GetComponent<DutyTankMarksComponent>(_tank).Marks.Count, Is.EqualTo(1),
                "Истечение указки не должно трогать постоянную метку.");
        });

        // Повторная указка корректно чистится при удалении танка.
        await Server.WaitPost(() =>
        {
            _marks.TryCrewPoint(commanderSession, new EntityCoordinates(_grid, 5.5f, 0.5f), EntityUid.Invalid, out _);
            Assert.That(SEntMan.HasComponent<DutyTankPointerComponent>(_tank), Is.True);
            SEntMan.DeleteEntity(_tank);
        });
        await RunTicksSync(2);
    }

    /// <summary>
    /// Перетаскивание человека на выход интерьера вытаскивает именно его (а не тащащего),
    /// рвёт тягу, отстёгивает пристёгнутого пострадавшего, отклоняет не-людей и пассажиров чужой машины
    /// и уважает заваренный люк.
    /// </summary>
    [Test]
    public async Task DraggingOccupantOntoExitExtractsDraggedAndKeepsDraggerInside()
    {
        await SetUpTank();
        EntityUid exit = default;
        EntityUid victim = default;
        EntityUid crate = default;
        EntityUid otherTank = default;
        EntityUid otherVictim = default;
        EntityUid nearbySeat = default;

        await Server.WaitPost(() =>
        {
            exit = Seat("VehicleExitArea");
            var exitCoords = SEntMan.GetComponent<TransformComponent>(exit).Coordinates;
            _transform.SetCoordinates(_crew, exitCoords.Offset(new Vector2(0.4f, 0f)));

            victim = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 0.5f, 2.9f));
            crate = SEntMan.SpawnEntity("CrateGenericSteel", exitCoords.Offset(new Vector2(0.6f, 0.2f)));

            otherTank = SpawnReadyTankAt(14.5f, 0.5f);
            otherVictim = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_grid, 14.5f, 3.0f));
        });

        await BoardTank(victim, _tank);
        await BoardTank(otherVictim, otherTank);

        await Server.WaitPost(() =>
        {
            var exitCoords = SEntMan.GetComponent<TransformComponent>(exit).Coordinates;
            _transform.SetCoordinates(victim, exitCoords.Offset(new Vector2(0.8f, 0f)));
        });

        // 1. Проверка CanDropTarget: человек своей машины разрешён, предмет и пассажир чужой машины — нет.
        await Server.WaitAssertion(() =>
        {
            var canDropVictim = new CanDropTargetEvent(_crew, victim);
            SEntMan.EventBus.RaiseLocalEvent(exit, ref canDropVictim);
            Assert.That(canDropVictim.Handled && canDropVictim.CanDrop, Is.True, "Валидного пассажира можно вытащить.");

            var canDropCrate = new CanDropTargetEvent(_crew, crate);
            SEntMan.EventBus.RaiseLocalEvent(exit, ref canDropCrate);
            Assert.That(canDropCrate.CanDrop, Is.False, "Не-человека нельзя вытаскивать как пассажира.");

            var canDropOther = new CanDropTargetEvent(_crew, otherVictim);
            SEntMan.EventBus.RaiseLocalEvent(exit, ref canDropOther);
            Assert.That(canDropOther.CanDrop, Is.False, "Пассажира чужой техники нельзя вытащить через этот выход.");

            // Начинаем тягу victim -> dragger.
            Assert.That(_pullingSys.TryStartPull(_crew, victim), Is.True);

            var dropEv = new DragDropTargetEvent(_crew, victim);
            SEntMan.EventBus.RaiseLocalEvent(exit, ref dropEv);
            Assert.That(dropEv.Handled, Is.True);
        });

        await RunSeconds(3f);

        await Server.WaitAssertion(() =>
        {
            var exteriorMap = SEntMan.GetComponent<TransformComponent>(_tank).MapID;
            var interiorMap = SEntMan.GetComponent<VehicleInteriorComponent>(_tank).MapId;

            Assert.That(SEntMan.GetComponent<TransformComponent>(victim).MapID, Is.EqualTo(exteriorMap),
                "Перетаскиваемый человек должен оказаться снаружи.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(_crew).MapID, Is.EqualTo(interiorMap),
                "Вытаскивающий должен остаться внутри.");
            Assert.That(SEntMan.HasComponent<VehicleInteriorOccupantComponent>(victim), Is.False,
                "У вышедшего не должен оставаться компонент пассажира.");
            Assert.That(SEntMan.GetComponent<VehicleInteriorComponent>(_tank).Passengers, Does.Not.Contain(victim));
            Assert.That(SEntMan.GetComponent<VehicleInteriorComponent>(_tank).Passengers, Contains.Item(_crew));
            Assert.That(SEntMan.GetComponent<PullerComponent>(_crew).Pulling, Is.Null,
                "Межкартовая тяга должна быть разорвана.");
        });

        // 2. Пострадавший без сознания, пристёгнутый к креслу рядом с выходом: отстёгивается и вытаскивается.
        await BoardTank(victim, _tank);
        await Server.WaitPost(() =>
        {
            var exitCoords = SEntMan.GetComponent<TransformComponent>(exit).Coordinates;
            nearbySeat = SEntMan.SpawnEntity("RMCSeatTankGunner", exitCoords.Offset(new Vector2(0.7f, 0f)));
            _transform.SetCoordinates(victim, SEntMan.GetComponent<TransformComponent>(nearbySeat).Coordinates);
            Assert.That(_buckle.TryBuckle(victim, victim, nearbySeat), Is.True);
            _mobState.ChangeMobState(victim, MobState.Critical);
        });
        await RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            var dropEv = new DragDropTargetEvent(_crew, victim);
            SEntMan.EventBus.RaiseLocalEvent(exit, ref dropEv);
            Assert.That(dropEv.Handled, Is.True);
        });
        await RunSeconds(3f);

        await Server.WaitAssertion(() =>
        {
            var exteriorMap = SEntMan.GetComponent<TransformComponent>(_tank).MapID;
            Assert.That(SEntMan.GetComponent<TransformComponent>(victim).MapID, Is.EqualTo(exteriorMap),
                "Пострадавший из кресла должен оказаться снаружи.");
            Assert.That(SEntMan.GetComponent<BuckleComponent>(victim).Buckled, Is.False,
                "Пострадавший должен быть отстёгнут от кресла.");
            Assert.That(SEntMan.GetComponent<StrapComponent>(nearbySeat).BuckledEntities, Is.Empty);
            Assert.That(SEntMan.HasComponent<VehicleWeaponsOperatorComponent>(victim), Is.False,
                "Роль оператора оружия должна очиститься при отстёгивании.");
        });

        // 3. Заваренный люк блокирует вытаскивание.
        await Server.WaitPost(() => _mobState.ChangeMobState(victim, MobState.Alive));
        await BoardTank(victim, _tank);
        await Server.WaitPost(() =>
        {
            var exitCoords = SEntMan.GetComponent<TransformComponent>(exit).Coordinates;
            _transform.SetCoordinates(victim, exitCoords.Offset(new Vector2(0.7f, 0f)));
            SEntMan.GetComponent<DutyTankHatchComponent>(_tank).Welded = true;

            var dropEv = new DragDropTargetEvent(_crew, victim);
            SEntMan.EventBus.RaiseLocalEvent(exit, ref dropEv);
        });
        await RunSeconds(3f);

        await Server.WaitAssertion(() =>
        {
            var interiorMap = SEntMan.GetComponent<VehicleInteriorComponent>(_tank).MapId;
            Assert.That(SEntMan.GetComponent<TransformComponent>(victim).MapID, Is.EqualTo(interiorMap),
                "Через заваренный люк вытаскивать нельзя.");
        });
    }
}
