// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Notice;
using Content.Shared._Duty.Tank.Marks;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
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
/// Событий входа/выхода из танка у RMC нет, а подписки на компонент пассажира уже заняты VehicleSystem,
/// поэтому смену состава ловим опросом раз в полсекунды — танков с метками единицы.
/// </summary>
public sealed class DutyTankMarksSystem : SharedDutyTankMarksSystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DutyTankCrewNoticeSystem _notice = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan NoticeCooldown = TimeSpan.FromSeconds(1);

    private static readonly SoundSpecifier PlaceSound =
        new SoundPathSpecifier("/Audio/Effects/double_beep.ogg", AudioParams.Default.WithVolume(-4f));

    private static readonly SoundSpecifier RemoveSound =
        new SoundPathSpecifier("/Audio/Machines/quickbeep.ogg", AudioParams.Default.WithVolume(-6f));

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<VehicleInteriorComponent> _interiorQuery;

    private readonly List<ICommonSession> _crew = new();
    private readonly HashSet<NetUserId> _hinted = new();
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();

        _actorQuery = GetEntityQuery<ActorComponent>();
        _interiorQuery = GetEntityQuery<VehicleInteriorComponent>();

        SubscribeNetworkEvent<RequestDutyTankMarkEvent>(OnRequest);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _hinted.Clear();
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

        // СКМ по существующей метке — снять её, а не ставить рядом вторую.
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
        PlayToCrew(PlaceSound);

        var distance = (int) MathF.Round(offset.Length());
        var hour = ClockHour(offset, _transform.GetWorldRotation(tank));
        _notice.NotifyCrew(tank, "duty-tank-marks-placed", NoticeCooldown,
            ("number", number), ("distance", distance), ("hour", hour));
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

    /// <summary>Сессии всех, кто сейчас внутри танка (без ксеносов — это враги, а не экипаж). Результат в <see cref="_crew"/>.</summary>
    private void CollectCrew(EntityUid tank)
    {
        _crew.Clear();
        if (!_interiorQuery.TryComp(tank, out var interior))
            return;

        foreach (var passenger in interior.Passengers)
        {
            if (_actorQuery.TryComp(passenger, out var actor))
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
