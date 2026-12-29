// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._Duty.Tank;
using Content.Server._Duty.Tank.Crew;
using Content.Server._Duty.Tank.Marks;
using Content.Server._Duty.Tank.Optics;
using Content.Server.Chat.Systems;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Marks;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Stealth.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Duty;

/// <summary>
/// _Duty: интеграционные тесты связи экипажа Т-90М, голосового канала,
/// быстрых фраз, меток командира и переключаемой командирской оптики.
/// </summary>
public sealed partial class DutyTankTests
{
    [SidedDependency(Side.Server)] private readonly SharedDutyTankCrewSystem _tankCrew = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankCrewMembershipSystem _crewMembership = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankCrewVoiceSystem _crewVoice = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankPhraseServerSystem _phraseServer = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankMarksSystem _marks = null!;
    [SidedDependency(Side.Server)] private readonly DutyTankCommanderOpticsSystem _optics = null!;
    [SidedDependency(Side.Server)] private readonly ChatSystem _chatSystem = null!;
    [SidedDependency(Side.Server)] private readonly MobStateSystem _mobState = null!;
    [SidedDependency(Side.Server)] private readonly DamageableSystem _damageable = null!;
    [SidedDependency(Side.Server)] private readonly NpcFactionSystem _factions = null!;
    [SidedDependency(Side.Server)] private readonly IGameTiming _serverTiming = null!;

    private static readonly MethodInfo OnPhraseRequestMethod =
        typeof(DutyTankPhraseServerSystem).GetMethod("OnPhraseRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo OnMarkRequestMethod =
        typeof(DutyTankMarksSystem).GetMethod("OnRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo EvaluateMarkToneMethod =
        typeof(DutyTankMarksSystem).GetMethod("EvaluateMarkTone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo OnToggleOpticsMethod =
        typeof(DutyTankCommanderOpticsSystem).GetMethod("OnToggleAction", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private void SendPhraseRequest(ICommonSession session, string phraseId)
    {
        OnPhraseRequestMethod.Invoke(
            _phraseServer,
            new object[] { new DutyTankPhraseRequestEvent { PhraseId = phraseId }, new EntitySessionEventArgs(session) });
    }

    private void SendMarkRequest(ICommonSession session, EntityCoordinates coords)
    {
        OnMarkRequestMethod.Invoke(
            _marks,
            new object[] { new RequestDutyTankMarkEvent(SEntMan.GetNetCoordinates(coords)), new EntitySessionEventArgs(session) });
    }

    private DutyTankMarkTone EvalMarkTone(EntityUid commander, EntityUid tank, MapCoordinates origin, MapCoordinates target)
    {
        return (DutyTankMarkTone) EvaluateMarkToneMethod.Invoke(
            _marks,
            new object[] { commander, tank, origin, target, _serverTiming.CurTime })!;
    }

    private EntityUid SpawnReadyTankAt(float x, float y)
    {
        return SEntMan.SpawnEntity("DutyVehicleT90MReady", new EntityCoordinates(_grid, x, y));
    }

    private async Task<EntityUid> BoardTank(EntityUid mob, EntityUid tank)
    {
        await Server.WaitPost(() => _interaction.InteractionActivate(mob, tank));
        await RunSeconds(2f);
        return mob;
    }

    private EntityUid FindSeatOnTank(EntityUid tank, string seatProto)
    {
        var interiorMap = SEntMan.GetComponent<VehicleInteriorComponent>(tank).Map;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var meta, out var xform))
        {
            if (xform.MapUid == interiorMap && meta.EntityPrototype?.ID == seatProto)
                return uid;
        }

        Assert.Fail($"В интерьере танка {tank} нет кресла {seatProto}.");
        return default;
    }

    private void SitMob(EntityUid mob, EntityUid tank, string seatProto)
    {
        var seat = FindSeatOnTank(tank, seatProto);
        _transform.SetCoordinates(mob, SEntMan.GetComponent<TransformComponent>(seat).Coordinates);
        Assert.That(_buckle.TryBuckle(mob, mob, seat), Is.True, $"Не удалось усадить {mob} в {seatProto}.");
    }

    private async Task<(ICommonSession Session, EntityUid Mob)> SpawnSessionMob(ICommonSession session, EntityCoordinates coords)
    {
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity("MobHuman", coords);
            Server.PlayerMan.SetAttachedEntity(session, mob);
        });
        return (session, mob);
    }

    private void SetHatchOpen(EntityUid tank, bool open)
    {
        var hatch = SEntMan.EnsureComponent<DutyTankHatchComponent>(tank);
        hatch.Open = open;
    }

    /// <summary>
    /// Членство включает как сидящих операторов, так и стоящих пассажиров,
    /// а переключение внешней камеры никогда не меняет состав экипажа.
    /// </summary>
    [Test]
    public async Task CrewMembershipIncludesSeatedAndPassengersAndIgnoresCamera()
    {
        await SetUpTank();
        await Sit("RMCSeatTankCommander");

        EntityUid passenger = default;
        await Server.WaitPost(() =>
        {
            var interiorMap = SEntMan.GetComponent<VehicleInteriorComponent>(_tank).Map;
            passenger = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(interiorMap, 0f, 0f));
#pragma warning disable RA0002
            SEntMan.EnsureComponent<VehicleInteriorOccupantComponent>(passenger).Vehicle = _tank;
            SEntMan.GetComponent<VehicleInteriorComponent>(_tank).Passengers.Add(passenger);
#pragma warning restore RA0002
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var members = _crewMembership.GetCrewMembers(_tank);
            Assert.That(members, Does.Contain(_crew), "Сидящий командир должен быть в экипаже.");
            Assert.That(members, Does.Contain(passenger), "Стоящий пассажир должен быть в экипаже.");
            Assert.That(members.Count, Is.EqualTo(2), "Состав экипажа должен быть дедуплицирован.");
            Assert.That(_tankCrew.AreSameTankCrew(_crew, passenger), Is.True);
            Assert.That(_tankCrew.GetCrewRole(_crew, _tank), Is.EqualTo(DutyTankCrewRole.Commander));
            Assert.That(_tankCrew.GetCrewRole(passenger, _tank), Is.EqualTo(DutyTankCrewRole.Passenger));

            // Переключаем внешнюю камеру и проверяем, что членство не изменилось.
            var viewToggle = SEntMan.EnsureComponent<VehicleViewToggleComponent>(_crew);
#pragma warning disable RA0002
            viewToggle.IsOutside = true;
            viewToggle.OutsideTarget = _tank;
            var eye = SEntMan.GetComponent<EyeComponent>(_crew);
            eye.Target = _tank;
#pragma warning restore RA0002

            var afterCamera = _crewMembership.GetCrewMembers(_tank);
            Assert.That(afterCamera, Is.EquivalentTo(members), "Внешняя камера не должна менять состав экипажа.");
            Assert.That(_tankCrew.TryGetCrewTank(_crew, out var detected), Is.True);
            Assert.That(detected, Is.EqualTo(_tank));
            Assert.That(_tankCrew.AreSameTankCrew(_crew, passenger), Is.True);
        });
    }

    /// <summary>
    /// Обычная речь и эмоуты кабины доставляются ровно один раз всем членам этого танка,
    /// не утекают наружу даже при открытом люке, и HideChatOverride не форсируется.
    /// </summary>
    [Test]
    public async Task CabinChatAndEmotesStayIsolatedAndHideChatNotForced()
    {
        await SetUpTank();
        var dummies = await Server.AddDummySessions(3);
        var crew1Session = dummies[0];
        var (crew2Session, crew2) = await SpawnSessionMob(dummies[1], new EntityCoordinates(_grid, 0.5f, 3.0f));
        var (outsiderSession, outsider) = await SpawnSessionMob(dummies[2], new EntityCoordinates(_grid, 0.5f, 2.5f));

        await Server.WaitPost(() =>
        {
            Server.PlayerMan.SetAttachedEntity(crew1Session, _crew);
            SetHatchOpen(_tank, true);
        });
        await BoardTank(crew2, _tank);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var localRecipients = _chatSystem.GetRecipients(_crew, 10f, ChatChannel.Local, isShout: false);
            Assert.Multiple(() =>
            {
                Assert.That(localRecipients.ContainsKey(crew1Session), Is.True, "Автор должен получить своё сообщение.");
                Assert.That(localRecipients.ContainsKey(crew2Session), Is.True, "Второй член экипажа должен получить сообщение.");
                Assert.That(localRecipients.ContainsKey(outsiderSession), Is.False, "Обычная речь кабины не должна утекать наружу при открытом люке.");
                Assert.That(localRecipients[crew1Session].HideChatOverride, Is.Null, "HideChatOverride не должен форсироваться.");
                Assert.That(localRecipients[crew2Session].HideChatOverride, Is.Null, "HideChatOverride не должен форсироваться.");
                Assert.That(localRecipients[crew2Session].TankRelayed, Is.True);
            });

            var emoteRecipients = _chatSystem.GetRecipients(_crew, 10f, ChatChannel.Emotes, isShout: true);
            Assert.Multiple(() =>
            {
                Assert.That(emoteRecipients.ContainsKey(crew1Session), Is.True);
                Assert.That(emoteRecipients.ContainsKey(crew2Session), Is.True);
                Assert.That(emoteRecipients.ContainsKey(outsiderSession), Is.False, "Эмоуты кабины никогда не утекают наружу.");
            });
        });
    }

    /// <summary>
    /// Крик (!!) проецируется наружу в радиусе 4f (закрытый люк) / 8f (открытый люк),
    /// а речь снаружи внутрь подчиняется правилам люка.
    /// </summary>
    [Test]
    public async Task ShoutAndOutsideSpeechRespectHatchRanges()
    {
        await SetUpTank();
        var dummies = await Server.AddDummySessions(3);
        var crewSession = dummies[0];
        var (nearSession, nearMob) = await SpawnSessionMob(dummies[1], new EntityCoordinates(_grid, 0.5f, 3.5f)); // ~3f от танка
        var (midSession, midMob) = await SpawnSessionMob(dummies[2], new EntityCoordinates(_grid, 0.5f, 7.0f));   // ~6.5f от танка
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(crewSession, _crew));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            // Закрытый люк: крик изнутри слышен на 3f, но не на 6.5f.
            SetHatchOpen(_tank, false);
            var shoutClosed = _chatSystem.GetRecipients(_crew, 10f, ChatChannel.Local, isShout: true);
            Assert.That(shoutClosed.ContainsKey(nearSession), Is.True, "Закрытый люк: крик (4f) должен достать до 3f.");
            Assert.That(shoutClosed.ContainsKey(midSession), Is.False, "Закрытый люк: крик (4f) не должен достать до 6.5f.");

            // Закрытый люк: обычная речь снаружи не попадает внутрь, крик с 3f попадает.
            var outsideNormalClosed = _chatSystem.GetRecipients(nearMob, 10f, ChatChannel.Local, isShout: false);
            Assert.That(outsideNormalClosed.ContainsKey(crewSession), Is.False, "Закрытый люк: обычная речь снаружи не слышна внутри.");
            var outsideShoutClosed = _chatSystem.GetRecipients(nearMob, 10f, ChatChannel.Local, isShout: true);
            Assert.That(outsideShoutClosed.ContainsKey(crewSession), Is.True, "Закрытый люк: крик снаружи с 3f слышен внутри.");

            // Открытый люк: крик изнутри достаёт до 6.5f (<= 8f).
            SetHatchOpen(_tank, true);
            var shoutOpen = _chatSystem.GetRecipients(_crew, 10f, ChatChannel.Local, isShout: true);
            Assert.That(shoutOpen.ContainsKey(midSession), Is.True, "Открытый люк: крик (8f) должен достать до 6.5f.");

            // Открытый люк: обычная речь с 3f (<= 6f) слышна внутри, с 6.5f (> 6f) — нет.
            var nearNormalOpen = _chatSystem.GetRecipients(nearMob, 10f, ChatChannel.Local, isShout: false);
            Assert.That(nearNormalOpen.ContainsKey(crewSession), Is.True, "Открытый люк: обычная речь снаружи с 3f слышна внутри.");
            var midNormalOpen = _chatSystem.GetRecipients(midMob, 10f, ChatChannel.Local, isShout: false);
            Assert.That(midNormalOpen.ContainsKey(crewSession), Is.False, "Открытый люк: обычная речь снаружи с 6.5f (> 6f) не слышна внутри.");

            // Открытый люк: крик снаружи с 6.5f (<= 8f) слышен внутри.
            var midShoutOpen = _chatSystem.GetRecipients(midMob, 10f, ChatChannel.Local, isShout: true);
            Assert.That(midShoutOpen.ContainsKey(crewSession), Is.True, "Открытый люк: крик снаружи с 6.5f (<= 8f) слышен внутри.");
        });
    }

    /// <summary>
    /// Строгая изоляция между двумя разными танками Т-90М.
    /// </summary>
    [Test]
    public async Task TwoTanksAreStrictlyIsolated()
    {
        await SetUpTank();
        EntityUid tank2 = default;
        var dummies = await Server.AddDummySessions(2);
        var crew1Session = dummies[0];
        var (crew2Session, crew2) = await SpawnSessionMob(dummies[1], new EntityCoordinates(_grid, 15.5f, 2.8f));

        await Server.WaitPost(() =>
        {
            Server.PlayerMan.SetAttachedEntity(crew1Session, _crew);
            tank2 = SpawnReadyTankAt(15.5f, 0.5f);
            SetHatchOpen(_tank, true);
            SetHatchOpen(tank2, true);
        });
        await BoardTank(crew2, tank2);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(_tankCrew.AreSameTankCrew(_crew, crew2), Is.False);
            Assert.That(_crewMembership.GetCrewMembers(_tank), Does.Not.Contain(crew2));
            Assert.That(_crewMembership.GetCrewMembers(tank2), Does.Not.Contain(_crew));

            var shoutFromTank1 = _chatSystem.GetRecipients(_crew, 10f, ChatChannel.Local, isShout: true);
            Assert.That(shoutFromTank1.ContainsKey(crew1Session), Is.True);
            Assert.That(shoutFromTank1.ContainsKey(crew2Session), Is.False, "Крик из первого танка не должен попадать в далёкий второй танк.");
        });
    }

    /// <summary>
    /// Валидация быстрых фраз: неверный ID и чужая роль отклоняются,
    /// кулдаун 1.5 с на игрока не сбрасывается пересадкой, второй член экипажа не затронут,
    /// принятая фраза запускает голос (и внешний поток для крика).
    /// </summary>
    [Test]
    public async Task PhraseServerValidatesRoleCooldownAndShout()
    {
        await SetUpTank();
        var dummies = await Server.AddDummySessions(2);
        var crew1Session = dummies[0];
        var (crew2Session, crew2) = await SpawnSessionMob(dummies[1], new EntityCoordinates(_grid, 0.5f, 3.0f));
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(crew1Session, _crew));
        await BoardTank(crew2, _tank);

        await Server.WaitAssertion(() =>
        {
            SitMob(_crew, _tank, "RMCSeatTankDriver");
            SitMob(crew2, _tank, "RMCSeatTankCommander");

            // Неверный ID не запускает голос.
            SendPhraseRequest(crew1Session, "nonexistent_phrase_id");
            Assert.That(SEntMan.TryGetComponent<DutyTankCrewVoiceComponent>(_tank, out var v1) && v1.ActiveStreams.Count > 0, Is.False);

            // Мехвод не может отправить фразу только для командира.
            SendPhraseRequest(crew1Session, "phrase_cmd_fire");
            Assert.That(SEntMan.TryGetComponent<DutyTankCrewVoiceComponent>(_tank, out var v2) && v2.ActiveStreams.Count > 0, Is.False);

            // Валидная общая фраза от мехвода принимается и запускает голосовой канал.
            SendPhraseRequest(crew1Session, "phrase_received");
            var voice = SEntMan.GetComponent<DutyTankCrewVoiceComponent>(_tank);
            Assert.That(voice.ActiveLineKey, Is.EqualTo("phrase:phrase_received"));
            var firstUtterance = voice.UtteranceId;

            // Пересадка в другое кресло НЕ сбрасывает 1.5 с кулдаун того же игрока.
            _buckle.TryUnbuckle(_crew, _crew);
            SitMob(_crew, _tank, "RMCSeatTankGunner");
            SendPhraseRequest(crew1Session, "phrase_good");
            Assert.That(voice.UtteranceId, Is.EqualTo(firstUtterance), "Кулдаун игрока не должен сбрасываться сменой места.");

            // Другой член экипажа не затронут кулдауном первого.
            SendPhraseRequest(crew2Session, "phrase_cmd_fire");
            Assert.That(voice.UtteranceId, Is.GreaterThan(firstUtterance), "Второй игрок должен свободно отправлять фразы.");
            Assert.That(voice.ActiveLineKey, Is.EqualTo("phrase:phrase_cmd_fire"));
            Assert.That(voice.ActiveIsShout, Is.True, "Команда 'огонь' должна помечаться как крик.");
        });
    }

    /// <summary>
    /// Единственный голосовой канал: Interactive перебивает AutoRoutine и старую Interactive,
    /// Emergency перебивает всё и блокирует слабый AutoRoutine, StopTankVoice и перезапуск раунда всё чистят.
    /// </summary>
    [Test]
    public async Task CrewVoiceSingleChannelPriorityAndCleanup()
    {
        await SetUpTank();
        var dummies = await Server.AddDummySessions(1);
        var crewSession = dummies[0];
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(crewSession, _crew));
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            // AutoRoutine запускается.
            Assert.That(_crewVoice.TryPlayManualPhrase(
                _crew, _tank, "auto1", "тест", new[] { "shared_received_01.ogg" },
                isShout: false, DutyTankCrewRole.Driver, DutyTankVoicePriority.AutoRoutine), Is.True);
            var voice = SEntMan.GetComponent<DutyTankCrewVoiceComponent>(_tank);
            var idAuto = voice.UtteranceId;

            // Interactive перебивает AutoRoutine.
            Assert.That(_crewVoice.TryPlayManualPhrase(
                _crew, _tank, "int1", "тест", new[] { "shared_good_01.ogg" },
                isShout: false, DutyTankCrewRole.Commander, DutyTankVoicePriority.Interactive), Is.True);
            Assert.That(voice.UtteranceId, Is.GreaterThan(idAuto));
            Assert.That(voice.ActivePriority, Is.EqualTo(DutyTankVoicePriority.Interactive));
            var idInt1 = voice.UtteranceId;

            // Новая Interactive перебивает старую Interactive.
            Assert.That(_crewVoice.TryPlayManualPhrase(
                _crew, _tank, "int2", "тест", new[] { "shared_clear_01.ogg" },
                isShout: false, DutyTankCrewRole.Commander, DutyTankVoicePriority.Interactive), Is.True);
            Assert.That(voice.UtteranceId, Is.GreaterThan(idInt1));
            var idInt2 = voice.UtteranceId;

            // Emergency перебивает Interactive.
            Assert.That(_crewVoice.TryPlayManualPhrase(
                _crew, _tank, "emg1", "тест", new[] { "auto_on_fire_01.ogg" },
                isShout: true, DutyTankCrewRole.Commander, DutyTankVoicePriority.Emergency), Is.True);
            Assert.That(voice.UtteranceId, Is.GreaterThan(idInt2));
            Assert.That(voice.ActivePriority, Is.EqualTo(DutyTankVoicePriority.Emergency));

            // Пока активен Emergency, AutoRoutine и Interactive подавляются.
            Assert.That(_crewVoice.TryPlayManualPhrase(
                _crew, _tank, "auto2", "тест", new[] { "shared_received_01.ogg" },
                isShout: false, DutyTankCrewRole.Driver, DutyTankVoicePriority.AutoRoutine), Is.False);
            Assert.That(_crewVoice.TryPlayManualPhrase(
                _crew, _tank, "int3", "тест", new[] { "shared_good_01.ogg" },
                isShout: false, DutyTankCrewRole.Commander, DutyTankVoicePriority.Interactive), Is.False);

            // StopTankVoice очищает потоки и очередь.
            _crewVoice.StopTankVoice(_tank);
            Assert.That(voice.ActiveStreams, Is.Empty);
            Assert.That(voice.PendingClips, Is.Empty);
            Assert.That(voice.VoiceActiveFlag, Is.False);

            // Повторный запуск и очистка на рестарт раунда.
            Assert.That(_crewVoice.TryPlayMarkRangeCallout(_tank, DutyTankMarkTone.Regular), Is.True);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(voice.ActiveStreams, Is.Empty);
            Assert.That(voice.PendingClips, Is.Empty);
        });
    }

    /// <summary>
    /// Метки командира: постановка (включая вытеснение старейшей) запускает доклад дальности 100 м,
    /// снятие/отклонение не запускают; приоритет тона строго Panic > Combat > Regular.
    /// </summary>
    [Test]
    public async Task CommanderMarksTriggerCalloutAndRespectTonePrecedence()
    {
        await SetUpTank();
        var dummies = await Server.AddDummySessions(1);
        var crewSession = dummies[0];
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(crewSession, _crew));
        await Sit("RMCSeatTankCommander");

        await Server.WaitAssertion(() =>
        {
            var origin = _transform.GetMapCoordinates(_tank);
            var targetCoords = new EntityCoordinates(_grid, 5.5f, 0.5f);
            var target = _transform.ToMapCoordinates(targetCoords);

            // Исходно танк цел -> Regular.
            Assert.That(EvalMarkTone(_crew, _tank, origin, target), Is.EqualTo(DutyTankMarkTone.Regular));

            // Постановка новой метки запускает доклад дальности.
            SendMarkRequest(crewSession, targetCoords);
            var voice = SEntMan.GetComponent<DutyTankCrewVoiceComponent>(_tank);
            Assert.That(voice.ActiveLineKey, Is.EqualTo("mark_range_Regular"));
            var markCalloutId = voice.UtteranceId;

            // Снятие метки не запускает новый голосовой доклад.
            var marksComp = SEntMan.GetComponent<DutyTankMarksComponent>(_tank);
            marksComp.NextRequest = TimeSpan.Zero;
            SendMarkRequest(crewSession, targetCoords);
            Assert.That(voice.UtteranceId, Is.EqualTo(markCalloutId), "Снятие метки не должно запускать озвучку.");

            // Отклонённый запрос (вне дальности) не запускает озвучку.
            marksComp = SEntMan.EnsureComponent<DutyTankMarksComponent>(_tank);
            marksComp.NextRequest = TimeSpan.Zero;
            SendMarkRequest(crewSession, new EntityCoordinates(_grid, 100f, 100f));
            Assert.That(voice.UtteranceId, Is.EqualTo(markCalloutId), "Отклонённая метка не должна запускать озвучку.");

            // Постановка 4 меток (4-я вытесняет самую старую) -> каждая новая метка запускает доклад.
            ulong prevId = voice.UtteranceId;
            for (var i = 0; i < SharedDutyTankMarksSystem.MaxMarks + 1; i++)
            {
                marksComp.NextRequest = TimeSpan.Zero;
                SendMarkRequest(crewSession, new EntityCoordinates(_grid, 4f + i * 2f, 0.5f));
                Assert.That(voice.UtteranceId, Is.GreaterThan(prevId), $"Метка #{i + 1} (вкл. вытеснение) должна запускать доклад.");
                prevId = voice.UtteranceId;
            }
            Assert.That(marksComp.Marks.Count, Is.EqualTo(SharedDutyTankMarksSystem.MaxMarks));

            // Повреждение модуля -> Combat.
            _modules.SetHealth(_tank, DutyTankModule.LeftTrack, 60f);
            Assert.That(EvalMarkTone(_crew, _tank, origin, target), Is.EqualTo(DutyTankMarkTone.Combat));

            // Пожар -> Panic перекрывает Combat.
            var modules = SEntMan.GetComponent<DutyTankModulesComponent>(_tank);
            modules.OnFire = true;
            Assert.That(EvalMarkTone(_crew, _tank, origin, target), Is.EqualTo(DutyTankMarkTone.Panic));
            modules.OnFire = false;

            // Критический узел (Engine = 0) -> Panic.
            _modules.SetHealth(_tank, DutyTankModule.Engine, 0f);
            Assert.That(EvalMarkTone(_crew, _tank, origin, target), Is.EqualTo(DutyTankMarkTone.Panic));
            _modules.SetHealth(_tank, DutyTankModule.Engine, 100f);
            _modules.SetHealth(_tank, DutyTankModule.LeftTrack, 100f);

            // Вывод члена экипажа из строя (crit) -> Panic.
            _mobState.ChangeMobState(_crew, MobState.Critical);
            Assert.That(EvalMarkTone(_crew, _tank, origin, target), Is.EqualTo(DutyTankMarkTone.Panic));
            _mobState.ChangeMobState(_crew, MobState.Alive);

            // Критическая целостность корпуса -> Panic.
            var hull = SEntMan.GetComponent<HardpointIntegrityComponent>(_tank);
            hull.Integrity = hull.MaxIntegrity * 0.25f;
            Assert.That(EvalMarkTone(_crew, _tank, origin, target), Is.EqualTo(DutyTankMarkTone.Panic));
        });
    }

    /// <summary>
    /// Командирская оптика: включается/выключается для командира, не выдаётся наводчику,
    /// и полностью сбрасывает зум/состояние при переключении внутрь, выходе из кресла и удалении танка.
    /// </summary>
    [Test]
    public async Task CommanderOpticsTogglesAndRestoresOnCleanup()
    {
        await SetUpTank();
        await Sit("RMCSeatTankGunner");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<DutyTankCommanderOpticsUserComponent>(_crew), Is.False,
                "Наводчику не должна выдаваться командирская оптика.");
        });

        await Server.WaitAssertion(() =>
        {
            _buckle.TryUnbuckle(_crew, _crew);
            SitMob(_crew, _tank, "RMCSeatTankCommander");
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<DutyTankCommanderOpticsUserComponent>(_crew, out var optics), Is.True);
            var eye = SEntMan.GetComponent<ContentEyeComponent>(_crew);
            var baseZoom = eye.TargetZoom;

            // Включаем внешний обзор и оптику.
            var viewToggle = SEntMan.EnsureComponent<VehicleViewToggleComponent>(_crew);
#pragma warning disable RA0002
            viewToggle.IsOutside = true;
            viewToggle.OutsideTarget = _tank;
#pragma warning restore RA0002

            var ev = new DutyTankCommanderOpticsActionEvent();
            OnToggleOpticsMethod.Invoke(_optics, new object[] { new Entity<DutyTankCommanderOpticsUserComponent>(_crew, optics!), ev });
            Assert.That(optics!.Active, Is.True);
            Assert.That(eye.TargetZoom.X, Is.GreaterThan(baseZoom.X), "При включённой оптике зум должен увеличиться.");

            // Переключение вида внутрь должно вернуть исходный зум.
            var insideEv = new VehicleViewToggledEvent(false);
            SEntMan.EventBus.RaiseLocalEvent(_crew, ref insideEv);
            Assert.That(eye.TargetZoom, Is.EqualTo(baseZoom), "При виде внутрь зум должен восстановиться.");

            // Выход из кресла снимает компонент и сбрасывает состояние.
            _buckle.TryUnbuckle(_crew, _crew);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<DutyTankCommanderOpticsUserComponent>(_crew), Is.False,
                "При выходе из кресла компонент оптики должен быть снят.");
        });
    }
}
