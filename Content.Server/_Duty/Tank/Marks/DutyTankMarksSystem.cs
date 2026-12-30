// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Crew;
using Content.Server._Duty.Tank.Notice;
using Content.Server.Pointing.Components;
using Content.Shared.ADT.Hallucinations.Components;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Marks;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Marks;

/// <summary>
/// Метки командира танка (СКМ) и временная указка (Shift+СКМ): принимает запросы,
/// хранит до трёх постоянных меток и одну временную указку и рассылает их только экипажу.
/// На каждую новую метку выбирает достоверный тон через <see cref="DutyTankCombatStateSystem"/>
/// без утечки скрытых целей и запускает голосовой доклад дальности (100 м).
/// </summary>
public sealed class DutyTankMarksSystem : SharedDutyTankMarksSystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DutyTankCombatStateSystem _combatState = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private DutyTankCrewMembershipSystem _crewMembership = default!;
    [Dependency] private DutyTankCrewVoiceSystem _crewVoice = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private DutyTankCrewNoticeSystem _notice = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan NoticeCooldown = TimeSpan.FromSeconds(1);

    private const float CombatThreatRadius = 6f;
    private const float MinVisibleStealth = 0.5f;

    private static readonly SoundSpecifier RemoveSound =
        new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/mark_remove.ogg", AudioParams.Default.WithVolume(-6f));

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<EyeComponent> _eyeQuery;
    private EntityQuery<NpcFactionMemberComponent> _factionQuery;
    private EntityQuery<StealthComponent> _stealthQuery;
    private EntityQuery<VisibilityComponent> _visibilityQuery;

    private readonly HashSet<EntityUid> _crewMembers = new();
    private readonly List<EntityUid> _staleSenders = new();
    private readonly List<ICommonSession> _crew = new();
    private readonly List<ICommonSession> _departed = new();
    private readonly HashSet<NetUserId> _hinted = new();
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();

        _actorQuery = GetEntityQuery<ActorComponent>();
        _eyeQuery = GetEntityQuery<EyeComponent>();
        _factionQuery = GetEntityQuery<NpcFactionMemberComponent>();
        _stealthQuery = GetEntityQuery<StealthComponent>();
        _visibilityQuery = GetEntityQuery<VisibilityComponent>();

        SubscribeNetworkEvent<RequestDutyTankMarkEvent>(OnRequest);
        SubscribeLocalEvent<DutyTankPointerComponent, ComponentShutdown>(OnPointerShutdown);
        SubscribeLocalEvent<DutyTankPointerComponent, EntParentChangedMessage>(OnPointerTankParentChanged);
        SubscribeLocalEvent<DutyTankPointerComponent, EntityTerminatingEvent>(OnPointerTankTerminating);
        SubscribeLocalEvent<DutyTankMarksComponent, EntityTerminatingEvent>(OnMarksTankTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _hinted.Clear();
    }

    private void OnPointerShutdown(Entity<DutyTankPointerComponent> ent, ref ComponentShutdown args)
    {
        BroadcastPointerClear(ent.Owner, ent.Comp.Recipients);
    }

    private void OnPointerTankParentChanged(Entity<DutyTankPointerComponent> ent, ref EntParentChangedMessage args)
    {
        var currentMap = Transform(ent.Owner).MapUid ?? EntityUid.Invalid;
        if (currentMap == ent.Comp.TankMap)
            return;

        ClearPointer(ent.Owner, ent.Comp);
    }

    private void OnPointerTankTerminating(Entity<DutyTankPointerComponent> ent, ref EntityTerminatingEvent args)
    {
        ClearPointer(ent.Owner, ent.Comp);
    }

    private void OnMarksTankTerminating(Entity<DutyTankMarksComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.Recipients.Count > 0)
        {
            RaiseNetworkEvent(
                new DutyTankMarksUpdateEvent(GetNetEntity(ent.Owner), new List<DutyTankMarkData>()),
                Filter.Empty().AddPlayers(ent.Comp.Recipients));
        }

        ent.Comp.Marks.Clear();
        ent.Comp.Recipients.Clear();
    }

    /// <summary>
    /// Перехватывает Shift+СКМ (и глагол «Указать») любого допустимого члена экипажа Т-90М
    /// (командир, наводчик, мехвод, стоящий пассажир) и проверяет его фактическую точку обзора.
    /// Не занимает слоты постоянных меток командира и не запускает голосовые доклады дальности.
    /// Возвращает <c>true</c>, если попытка обработана логикой танка (принята или отклонена с попапом),
    /// чтобы обычное «Указать» не спавнило дубль стрелки и не проецировало координаты между картами.
    /// </summary>
    public bool TryCrewPoint(
        ICommonSession session,
        EntityCoordinates coordsPointed,
        EntityUid pointed,
        out bool succeeded)
    {
        succeeded = false;

        if (session.AttachedEntity is not { } user || !TryGetCrewPointerTank(user, out var tank, out var role))
            return false;

        if (!coordsPointed.IsValid(EntityManager))
            return false;

        _crewMembers.Clear();
        _crewMembership.GetCrewMembers(tank, _crewMembers);
        if (!_crewMembers.Contains(user) || !_mobState.IsAlive(user))
            return false;

        var target = _transform.ToMapCoordinates(coordsPointed);
        var origin = _transform.GetMapCoordinates(tank);
        var userMapId = _transform.GetMapId(user);

        if (target.MapId == MapId.Nullspace || origin.MapId == MapId.Nullspace)
        {
            _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
            return true;
        }

        var isViewingTankExterior = IsViewingTankExterior(user, tank, userMapId, origin.MapId);

        // Клик по интерьеру: при виде из салона оставляем стандартному «Указать»; при внешнем обзоре не смешиваем карты.
        if (target.MapId == userMapId)
        {
            if (!isViewingTankExterior)
                return false;

            _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
            return true;
        }

        // Запрещаем проецировать внешние координаты из салона или с чужой карты/наблюдения.
        if (target.MapId != origin.MapId || !isViewingTankExterior)
        {
            _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
            return true;
        }

        if (Transform(tank).MapUid is not { } map)
            return true;

        EntityUid? targetEntity = null;
        string? targetName = null;
        var hasPointedEntity = pointed.Valid;

        if (hasPointedEntity)
        {
            if (TerminatingOrDeleted(pointed) ||
                pointed == tank ||
                HasComp<PointingArrowComponent>(pointed) ||
                HasComp<HallucinationComponent>(pointed) ||
                _container.IsEntityInContainer(pointed))
            {
                return true;
            }

            var entityCoords = _transform.GetMapCoordinates(pointed);
            if (entityCoords.MapId != origin.MapId)
                return true;

            if (!IsVisuallyExposed(pointed))
            {
                _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
                return true;
            }

            if (_visibilityQuery.TryComp(pointed, out var targetVis) &&
                _eyeQuery.TryComp(user, out var userEye) &&
                (userEye.VisibilityMask & targetVis.Layer) == 0)
            {
                _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
                return true;
            }

            target = entityCoords;
            targetEntity = pointed;
            targetName = Identity.Name(pointed, EntityManager);
        }

        var offset = target.Position - origin.Position;
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y) || offset.LengthSquared() > PointerMaxRange * PointerMaxRange)
        {
            _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
            return true;
        }

        var ignorePointed = hasPointedEntity ? pointed : EntityUid.Invalid;
        if (!_examine.InRangeUnOccluded(
                origin,
                target,
                PointerMaxRange,
                uid => uid == tank || uid == ignorePointed || _crewMembers.Contains(uid)))
        {
            _popup.PopupEntity(Loc.GetString("pointing-system-try-point-cannot-reach"), user, user);
            return true;
        }

        var now = _timing.CurTime;
        var hull = _transform.GetWorldRotation(tank);
        var relativeAngle = (float) (-(offset.ToWorldAngle() - hull)).Theta;
        var hour = ClockHour(offset, hull);
        var distanceMeters = (int) Math.Round(offset.Length());

        var comp = EnsureComp<DutyTankPointerComponent>(tank);
        comp.TankMap = map;
        PrunePointers(comp, now);

        // Повторный Shift+СКМ от того же игрока заменяет его предыдущую указку, не создавая дублей.
        comp.Pointers[user] = new DutyTankPointer(
            user,
            role,
            GetSenderLabel(user, role),
            map,
            target.Position,
            targetEntity,
            hour,
            distanceMeters,
            relativeAngle,
            now,
            now + PointerLifetime,
            targetName);

        EnforcePointerLimit(comp);
        SendPointersToCrew(tank, comp);
        succeeded = true;
        return true;
    }

    /// <summary>
    /// Проверяет, что глаз игрока сейчас реально направлен на внешнюю карту своего танка
    /// (через место экипажа, оптику или иллюминатор), а не остаётся внутри салона или на другой технике.
    /// </summary>
    private bool IsViewingTankExterior(EntityUid user, EntityUid tank, MapId userMapId, MapId tankMapId)
    {
        if (tankMapId == MapId.Nullspace || tankMapId == userMapId)
            return false;

        if (!_eyeQuery.TryComp(user, out var eye))
            return false;

        if (TryComp<VehicleViewToggleComponent>(user, out var toggle) && !toggle.IsOutside)
            return false;

        if (eye.Target is not { } eyeTarget || !eyeTarget.Valid || TerminatingOrDeleted(eyeTarget))
            return false;

        if (HasComp<VehicleEnterComponent>(eyeTarget) && eyeTarget != tank)
            return false;

        return _transform.GetMapId(eyeTarget) == tankMapId;
    }

    private string GetSenderLabel(EntityUid user, DutyTankCrewRole role)
    {
        switch (role)
        {
            case DutyTankCrewRole.Commander:
                return "Командир";
            case DutyTankCrewRole.Gunner:
                return "Наводчик";
            case DutyTankCrewRole.Driver:
                return "Мехвод";
            default:
                var name = Identity.Name(user, EntityManager).Trim();
                if (string.IsNullOrEmpty(name))
                    return "Пассажир";

                return name.Length > 20 ? name[..20].TrimEnd() : name;
        }
    }

    private static void EnforcePointerLimit(DutyTankPointerComponent comp)
    {
        while (comp.Pointers.Count > MaxPointers)
        {
            EntityUid? oldest = null;
            var oldestTime = TimeSpan.MaxValue;
            var oldestIsCommander = true;

            foreach (var (sender, pointer) in comp.Pointers)
            {
                var isCommander = pointer.SenderRole == DutyTankCrewRole.Commander;
                // При переполнении сначала вытесняем самую старую не-командирскую указку.
                if (oldest == null ||
                    (oldestIsCommander && !isCommander) ||
                    (oldestIsCommander == isCommander && pointer.StartedAt < oldestTime))
                {
                    oldest = sender;
                    oldestTime = pointer.StartedAt;
                    oldestIsCommander = isCommander;
                }
            }

            if (oldest == null)
                break;

            comp.Pointers.Remove(oldest.Value);
        }
    }

    private bool PrunePointers(DutyTankPointerComponent comp, TimeSpan now)
    {
        _staleSenders.Clear();
        foreach (var (sender, pointer) in comp.Pointers)
        {
            if (now >= pointer.ExpiresAt ||
                !Exists(sender) ||
                TerminatingOrDeleted(sender) ||
                !_crewMembers.Contains(sender) ||
                !_mobState.IsAlive(sender))
            {
                _staleSenders.Add(sender);
            }
        }

        foreach (var sender in _staleSenders)
            comp.Pointers.Remove(sender);

        return _staleSenders.Count > 0;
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
    /// через общий серверный оценщик <see cref="DutyTankCombatStateSystem"/>
    /// и проверку видимых угроз (без утечки скрытых/невидимых сущностей).
    /// </summary>
    private DutyTankMarkTone EvaluateMarkTone(
        EntityUid commander,
        EntityUid tank,
        MapCoordinates origin,
        MapCoordinates target,
        TimeSpan now)
    {
        _crewMembers.Clear();
        _crewMembership.GetCrewMembers(tank, _crewMembers);

        var hasVisibleHostile = HasVisibleHostileNear(commander, tank, origin, target);
        return _combatState.EvaluateState(tank, hasVisibleHostile, now);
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

    private void SendPointersToCrew(EntityUid tank, DutyTankPointerComponent comp)
    {
        if (comp.Pointers.Count == 0)
        {
            ClearPointer(tank, comp);
            return;
        }

        CollectCrew(tank);

        _departed.Clear();
        foreach (var oldSession in comp.Recipients)
        {
            if (!_crew.Contains(oldSession))
                _departed.Add(oldSession);
        }

        if (_departed.Count > 0)
            BroadcastPointerClear(tank, _departed);

        comp.Recipients.Clear();
        foreach (var session in _crew)
            comp.Recipients.Add(session);

        if (_crew.Count == 0)
            return;

        var data = new List<DutyTankPointerData>(comp.Pointers.Count);
        foreach (var pointer in comp.Pointers.Values)
        {
            data.Add(new DutyTankPointerData(
                GetNetEntity(pointer.Sender),
                pointer.SenderRole,
                pointer.SenderName,
                GetNetCoordinates(new EntityCoordinates(pointer.Map, pointer.Position)),
                pointer.TargetEntity is { } target ? GetNetEntity(target) : null,
                pointer.Hour,
                pointer.DistanceMeters,
                pointer.RelativeAngleRad,
                pointer.StartedAt,
                pointer.ExpiresAt,
                pointer.TargetName));
        }

        RaiseNetworkEvent(new DutyTankPointerUpdateEvent(GetNetEntity(tank), data), Filter.Empty().AddPlayers(_crew));
    }

    private void ClearPointer(EntityUid tank, DutyTankPointerComponent comp)
    {
        comp.Pointers.Clear();
        if (comp.Recipients.Count > 0)
            BroadcastPointerClear(tank, comp.Recipients);

        comp.Recipients.Clear();
    }

    private void BroadcastPointerClear(EntityUid tank, IEnumerable<ICommonSession> recipients)
    {
        var filter = Filter.Empty().AddPlayers(recipients);
        if (filter.Count == 0)
            return;

        RaiseNetworkEvent(new DutyTankPointerUpdateEvent(GetNetEntity(tank), new List<DutyTankPointerData>()), filter);
    }

    private bool PointerCrewChanged(DutyTankPointerComponent comp)
    {
        if (comp.Recipients.Count != _crew.Count)
            return true;

        foreach (var session in _crew)
        {
            if (!comp.Recipients.Contains(session))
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

        var pointerQuery = EntityQueryEnumerator<DutyTankPointerComponent>();
        while (pointerQuery.MoveNext(out var uid, out var pointerComp))
        {
            var currentMap = Transform(uid).MapUid ?? EntityUid.Invalid;
            if (currentMap != pointerComp.TankMap || TerminatingOrDeleted(uid))
            {
                ClearPointer(uid, pointerComp);
                RemCompDeferred<DutyTankPointerComponent>(uid);
                continue;
            }

            // Ушедшему из экипажа шлём явную очистку, вошедшему — актуальные указки; указки ушедших/погибших снимаем.
            CollectCrew(uid);
            var pruned = PrunePointers(pointerComp, now);
            if (pointerComp.Pointers.Count == 0)
            {
                ClearPointer(uid, pointerComp);
                RemCompDeferred<DutyTankPointerComponent>(uid);
                continue;
            }

            if (pruned || PointerCrewChanged(pointerComp))
                SendPointersToCrew(uid, pointerComp);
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
