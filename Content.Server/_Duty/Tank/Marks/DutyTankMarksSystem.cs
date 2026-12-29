// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Crew;
using Content.Server._Duty.Tank.Notice;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Marks;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Damage.Components;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Marks;

/// <summary>
/// Метки командира танка: принимает запросы, хранит до трёх меток и рассылает их только экипажу.
/// На каждую новую метку выбирает достоверный тон (обычный / боевой / паника) без утечки скрытых целей
/// и запускает голосовой доклад дальности (100 м) через <see cref="DutyTankCrewVoiceSystem"/>.
/// </summary>
public sealed class DutyTankMarksSystem : SharedDutyTankMarksSystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DutyTankCrewMembershipSystem _crewMembership = default!;
    [Dependency] private DutyTankCrewVoiceSystem _crewVoice = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private DutyTankCrewNoticeSystem _notice = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan NoticeCooldown = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RecentHitDecay = TimeSpan.FromSeconds(20);

    private const float PanicHullFraction = 0.35f;
    private const float CombatHullFraction = 0.90f;
    private const float CombatModuleFraction = 0.90f;
    private const float CombatThreatRadius = 6f;
    private const float MinVisibleStealth = 0.5f;

    private static readonly SoundSpecifier RemoveSound =
        new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/mark_remove.ogg", AudioParams.Default.WithVolume(-6f));

    private static readonly DutyTankModule[] CriticalModules =
    {
        DutyTankModule.Engine,
        DutyTankModule.Autoloader,
        DutyTankModule.TurretDrive,
    };

    private static readonly DutyTankModule[] AllModules = Enum.GetValues<DutyTankModule>();

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<DamageableComponent> _damageQuery;
    private EntityQuery<NpcFactionMemberComponent> _factionQuery;
    private EntityQuery<StealthComponent> _stealthQuery;

    private readonly HashSet<EntityUid> _crewMembers = new();
    private readonly List<ICommonSession> _crew = new();
    private readonly HashSet<NetUserId> _hinted = new();
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();

        _actorQuery = GetEntityQuery<ActorComponent>();
        _damageQuery = GetEntityQuery<DamageableComponent>();
        _factionQuery = GetEntityQuery<NpcFactionMemberComponent>();
        _stealthQuery = GetEntityQuery<StealthComponent>();

        SubscribeNetworkEvent<RequestDutyTankMarkEvent>(OnRequest);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _hinted.Clear();
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        if (ev.New >= ev.Old)
            return;

        var tracker = EnsureComp<DutyTankMarksTrackerComponent>(ev.Tank);
        tracker.LastHitTime = _timing.CurTime;
    }

    private void OnRequest(RequestDutyTankMarkEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user || !TryGetCommanderTank(user, out var tank))
            return;

        var now = _timing.CurTime;
        var marks = EnsureComp<DutyTankMarksComponent>(tank);
        if (now < marks.NextRequest)
            return;

        marks.NextRequest = now + RequestCooldown;

        var coords = GetCoordinates(ev.Coordinates);
        if (!coords.IsValid(EntityManager))
            return;

        // Метка живёт на внешней карте: клик по интерьеру (командир переключил обзор внутрь) не считается.
        var target = _transform.ToMapCoordinates(coords);
        var origin = _transform.GetMapCoordinates(tank);
        if (target.MapId == MapId.Nullspace ||
            target.MapId != origin.MapId ||
            Transform(tank).MapUid is not { } map)
        {
            return;
        }

        // NaN от подделанного клиента прошёл бы проверку дальности (сравнения с NaN ложны).
        var offset = target.Position - origin.Position;
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y) || offset.LengthSquared() > MaxRange * MaxRange)
            return;

        PruneExpired(marks, now);

        // СКМ по существующей метке — снять её, а не ставить рядом вторую. Без голосового доклада.
        for (var i = 0; i < marks.Marks.Count; i++)
        {
            var mark = marks.Marks[i];
            if (mark.Map != map || Vector2.DistanceSquared(mark.Position, target.Position) > RemoveRadius * RemoveRadius)
                continue;

            marks.Marks.RemoveAt(i);
            SendToCrew(tank, marks);
            PlayToCrew(RemoveSound);
            return;
        }

        int number;
        if (marks.Marks.Count >= MaxMarks)
        {
            // Лимит: новая вытесняет самую старую и забирает её номер, чтобы подписи оставались 1–3.
            number = marks.Marks[0].Number;
            marks.Marks.RemoveAt(0);
        }
        else
        {
            number = FreeNumber(marks);
        }

        marks.Marks.Add(new DutyTankMark(number, map, target.Position, now + Lifetime));
        SendToCrew(tank, marks);

        var tone = EvaluateMarkTone(user, tank, origin, target, now);
        _crewVoice.TryPlayMarkRangeCallout(tank, tone);

        var hour = ClockHour(offset, _transform.GetWorldRotation(tank));
        _notice.NotifyCrew(tank, "duty-tank-marks-placed", NoticeCooldown,
            ("number", number), ("hour", hour));
    }

    /// <summary>
    /// Определяет эмоциональный тон доклада дальности (Panic > Combat > Regular)
    /// только по информации, доступной командиру (без скрытых/невидимых сущностей).
    /// </summary>
    private DutyTankMarkTone EvaluateMarkTone(
        EntityUid commander,
        EntityUid tank,
        MapCoordinates origin,
        MapCoordinates target,
        TimeSpan now)
    {
        var tracker = EnsureComp<DutyTankMarksTrackerComponent>(tank);
        UpdateHullHitTracker(tank, tracker, now);

        // --- Уровень Panic ---
        if (TryComp<DutyTankModulesComponent>(tank, out var modules))
        {
            if (modules.OnFire)
                return DutyTankMarkTone.Panic;

            foreach (var critical in CriticalModules)
            {
                if (!_modules.IsWorking(tank, critical, modules))
                    return DutyTankMarkTone.Panic;
            }
        }

        float? hullFraction = null;
        if (TryComp<HardpointIntegrityComponent>(tank, out var hull) && hull.MaxIntegrity > 0f)
        {
            hullFraction = hull.Integrity / hull.MaxIntegrity;
            if (hullFraction.Value < PanicHullFraction)
                return DutyTankMarkTone.Panic;
        }

        _crewMembers.Clear();
        _crewMembership.GetCrewMembers(tank, _crewMembers);

        var anyMinorCrewInjury = false;
        foreach (var member in _crewMembers)
        {
            if (_mobState.IsIncapacitated(member))
                return DutyTankMarkTone.Panic;

            if (_damageQuery.TryComp(member, out var dmg) && dmg.TotalDamage > 0)
                anyMinorCrewInjury = true;
        }

        // --- Уровень Combat ---
        if (hullFraction is { } frac && frac < CombatHullFraction)
            return DutyTankMarkTone.Combat;

        if (modules != null)
        {
            foreach (var module in AllModules)
            {
                if (_modules.GetFraction(tank, module, modules) < CombatModuleFraction)
                    return DutyTankMarkTone.Combat;
            }
        }

        if (anyMinorCrewInjury)
            return DutyTankMarkTone.Combat;

        if (tracker.LastHitTime is { } lastHit && now - lastHit <= RecentHitDecay)
            return DutyTankMarkTone.Combat;

        if (HasVisibleHostileNear(commander, tank, origin, target))
            return DutyTankMarkTone.Combat;

        return DutyTankMarkTone.Regular;
    }

    private void UpdateHullHitTracker(EntityUid tank, DutyTankMarksTrackerComponent tracker, TimeSpan now)
    {
        if (!TryComp<HardpointIntegrityComponent>(tank, out var hull) || hull.MaxIntegrity <= 0f)
            return;

        if (tracker.LastHullIntegrity is { } previous && hull.Integrity < previous - 0.01f)
            tracker.LastHitTime = now;

        tracker.LastHullIntegrity = hull.Integrity;
    }

    /// <summary>
    /// Проверяет наличие видимых враждебных мобов или враждебной техники вблизи метки.
    /// Не раскрывает невидимых/скрытных и перекрытых стенами целей.
    /// </summary>
    private bool HasVisibleHostileNear(
        EntityUid commander,
        EntityUid tank,
        MapCoordinates origin,
        MapCoordinates target)
    {
        var maxLosRange = MaxRange + CombatThreatRadius;
        foreach (var candidate in _lookup.GetEntitiesInRange(target, CombatThreatRadius, LookupFlags.Dynamic | LookupFlags.Sundries))
        {
            if (candidate == tank || candidate == commander || TerminatingOrDeleted(candidate))
                continue;

            var isHostile = IsVisibleHostileMob(commander, candidate) ||
                            IsVisibleHostileVehicle(commander, tank, candidate);
            if (!isHostile)
                continue;

            if (!IsVisuallyExposed(candidate))
                continue;

            var candidateCoords = _transform.GetMapCoordinates(candidate);
            if (candidateCoords.MapId != origin.MapId)
                continue;

            if (!_examine.InRangeUnOccluded(
                    origin,
                    candidateCoords,
                    maxLosRange,
                    uid => uid == tank || uid == candidate || _crewMembers.Contains(uid)))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private bool IsVisibleHostileMob(EntityUid commander, EntityUid candidate)
    {
        if (!_mobState.IsAlive(candidate))
            return false;

        return AreHostile(commander, candidate);
    }

    private bool IsVisibleHostileVehicle(EntityUid commander, EntityUid ownTank, EntityUid candidate)
    {
        if (candidate == ownTank || !HasComp<VehicleEnterComponent>(candidate))
            return false;

        if (AreHostile(commander, candidate))
            return true;

        // Не раскрываем скрытый экипаж другой техники, если её люк закрыт.
        if (!TryComp<DutyTankHatchComponent>(candidate, out var hatch) || !hatch.Open)
            return false;

        if (!TryComp<VehicleInteriorComponent>(candidate, out var interior))
            return false;

        foreach (var occupant in interior.Passengers)
        {
            if (occupant.Valid && !TerminatingOrDeleted(occupant) && _mobState.IsAlive(occupant) &&
                AreHostile(commander, occupant))
            {
                return true;
            }
        }

        return false;
    }

    private bool AreHostile(EntityUid observer, EntityUid target)
    {
        if (!_factionQuery.TryComp(observer, out var observerFaction) ||
            !_factionQuery.TryComp(target, out var targetFaction))
        {
            return false;
        }

        if (_factions.IsEntityFriendly((observer, observerFaction), (target, targetFaction)))
            return false;

        foreach (var faction in targetFaction.Factions)
        {
            if (_factions.IsFactionHostile(faction, (observer, observerFaction)))
                return true;
        }

        foreach (var faction in observerFaction.Factions)
        {
            if (_factions.IsFactionHostile(faction, (target, targetFaction)))
                return true;
        }

        return false;
    }

    private bool IsVisuallyExposed(EntityUid candidate)
    {
        if (!_stealthQuery.TryComp(candidate, out var stealth))
            return true;

        return _stealth.GetVisibility(candidate, stealth) >= MinVisibleStealth;
    }

    /// <summary>Направление «на N часов» от носа корпуса: 12 — прямо по курсу, 3 — справа.</summary>
    private static int ClockHour(Vector2 offset, Angle hull)
    {
        // Курс корпуса — hull.ToWorldVec() (так же считает дымовая завеса); углы растут против часовой,
        // а циферблат идёт по часовой, отсюда минус.
        var relative = (offset.ToWorldAngle() - hull).Degrees;
        var hour = (int) Math.Round(-relative / 30.0);
        hour = ((hour % 12) + 12) % 12;
        return hour == 0 ? 12 : hour;
    }

    private static int FreeNumber(DutyTankMarksComponent marks)
    {
        for (var number = 1; number <= MaxMarks; number++)
        {
            var taken = false;
            foreach (var mark in marks.Marks)
            {
                if (mark.Number != number)
                    continue;

                taken = true;
                break;
            }

            if (!taken)
                return number;
        }

        return MaxMarks;
    }

    private static bool PruneExpired(DutyTankMarksComponent marks, TimeSpan now)
    {
        var removed = false;
        for (var i = marks.Marks.Count - 1; i >= 0; i--)
        {
            if (marks.Marks[i].ExpiresAt > now)
                continue;

            marks.Marks.RemoveAt(i);
            removed = true;
        }

        return removed;
    }

    /// <summary>Сессии текущего экипажа танка через общий сервис членства. Результат в <see cref="_crew"/>.</summary>
    private void CollectCrew(EntityUid tank)
    {
        _crew.Clear();
        _crewMembers.Clear();
        _crewMembership.GetCrewMembers(tank, _crewMembers);

        foreach (var member in _crewMembers)
        {
            if (_actorQuery.TryComp(member, out var actor))
                _crew.Add(actor.PlayerSession);
        }
    }

    private void SendToCrew(EntityUid tank, DutyTankMarksComponent marks)
    {
        CollectCrew(tank);
        marks.Recipients.Clear();
        foreach (var session in _crew)
            marks.Recipients.Add(session);

        if (_crew.Count == 0)
            return;

        var data = new List<DutyTankMarkData>(marks.Marks.Count);
        foreach (var mark in marks.Marks)
        {
            var coords = GetNetCoordinates(new EntityCoordinates(mark.Map, mark.Position));
            data.Add(new DutyTankMarkData(mark.Number, coords, mark.ExpiresAt));
        }

        RaiseNetworkEvent(new DutyTankMarksUpdateEvent(GetNetEntity(tank), data), Filter.Empty().AddPlayers(_crew));
    }

    /// <summary>Звук без позиции: экипаж сидит в интерьере на другой карте, а слышать должен только он.</summary>
    private void PlayToCrew(SoundSpecifier sound)
    {
        if (_crew.Count == 0)
            return;

        _audio.PlayGlobal(sound, Filter.Empty().AddPlayers(_crew), false);
    }

    private bool CrewChanged(DutyTankMarksComponent marks)
    {
        if (marks.Recipients.Count != _crew.Count)
            return true;

        foreach (var session in _crew)
        {
            if (!marks.Recipients.Contains(session))
                return true;
        }

        return false;
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;

        var hullQuery = EntityQueryEnumerator<DutyTankMarksTrackerComponent, HardpointIntegrityComponent>();
        while (hullQuery.MoveNext(out var uid, out var tracker, out _))
            UpdateHullHitTracker(uid, tracker, now);

        var query = EntityQueryEnumerator<DutyTankMarksComponent>();
        while (query.MoveNext(out var uid, out var marks))
        {
            // Истёкшие клиент прячет сам по времени, слать ради них ничего не нужно.
            PruneExpired(marks, now);
            if (marks.Marks.Count == 0)
            {
                RemCompDeferred<DutyTankMarksComponent>(uid);
                continue;
            }

            // Вошёл новый член экипажа — дослать ему актуальные метки. Ушедший очистит их у себя сам.
            CollectCrew(uid);
            if (CrewChanged(marks))
                SendToCrew(uid, marks);
        }

        UpdateHints();
    }

    /// <summary>
    /// Разовая подсказка командиру. StrappedEvent на месте уже слушают VehicleWeaponsSystem и дымовая завеса,
    /// второй подписки на ту же пару быть не может, поэтому смотрим на сидящих операторов — их считанные единицы.
    /// </summary>
    private void UpdateHints()
    {
        var query = EntityQueryEnumerator<VehicleWeaponsOperatorComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out _, out var actor))
        {
            var userId = actor.PlayerSession.UserId;
            if (_hinted.Contains(userId) || !TryGetCommanderTank(uid, out _))
                continue;

            _hinted.Add(userId);
            _notice.NotifyOne(uid, "duty-tank-marks-hint");
        }
    }
}
