// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.ADT.Sandevistan;
using Content.Shared._Duty.Movement;
using Content.Shared.ADT.Implants;
using Content.Shared.ADT.Janicart.Components;
using Content.Shared.ADT.Xenobiology.Components;
using Content.Shared.Movement.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Movement;

/// <summary>
/// Вешает <see cref="DutyServerSpeedAuthorityComponent"/> на сущности, у которых есть модификатор скорости,
/// посчитанный только сервером (подписчики <c>RefreshMovementSpeedModifiersEvent</c> в Content.Server),
/// и снимает, когда таких модификаторов не осталось.
/// Маркер отключает клиентское предсказание скорости целиком (в том числе спринта), поэтому ставим его
/// только тем, кого клиент реально предсказывает (сущность игрока, транспорт) и пока модификатор действует.
/// Периодический пересчёт вместо подписок на жизненный цикл компонентов: эти пары (компонент, событие)
/// уже заняты апстрим-системами, а вторая directed-подписка роняет сервер на старте.
/// </summary>
public sealed class DutyServerSpeedAuthoritySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.2);

    private TimeSpan _nextUpdate;
    private EntityQuery<MovementSpeedModifierComponent> _moveQuery;
    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<SandevistanUserComponent> _sandevistanQuery;
    private EntityQuery<SpeedBoostedComponent> _boostedQuery;
    private EntityQuery<SundownerShieldsComponent> _shieldsQuery;
    private EntityQuery<ADTJanicartUpgradeableComponent> _janicartQuery;
    private EntityQuery<SlimeComponent> _slimeQuery;

    private readonly List<EntityUid> _toRemove = new();

    public override void Initialize()
    {
        base.Initialize();

        _moveQuery = GetEntityQuery<MovementSpeedModifierComponent>();
        _actorQuery = GetEntityQuery<ActorComponent>();
        _sandevistanQuery = GetEntityQuery<SandevistanUserComponent>();
        _boostedQuery = GetEntityQuery<SpeedBoostedComponent>();
        _shieldsQuery = GetEntityQuery<SundownerShieldsComponent>();
        _janicartQuery = GetEntityQuery<ADTJanicartUpgradeableComponent>();
        _slimeQuery = GetEntityQuery<SlimeComponent>();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + Interval;

        var sandevistans = EntityQueryEnumerator<SandevistanUserComponent>();
        while (sandevistans.MoveNext(out var uid, out var sandevistan))
        {
            if (IsSandevistanSlowing(sandevistan, now))
                Mark(uid, actorOnly: true);
        }

        MarkAll(EntityQueryEnumerator<SpeedBoostedComponent>(), actorOnly: true);
        MarkAll(EntityQueryEnumerator<SundownerShieldsComponent>(), actorOnly: true);
        MarkAll(EntityQueryEnumerator<SlimeComponent>(), actorOnly: true);
        // Джаникарт — транспорт: им управляет игрок, а движение предсказывается на самой машине.
        MarkAll(EntityQueryEnumerator<ADTJanicartUpgradeableComponent>(), actorOnly: false);

        _toRemove.Clear();
        var marked = EntityQueryEnumerator<DutyServerSpeedAuthorityComponent>();
        while (marked.MoveNext(out var uid, out _))
        {
            if (!HasServerOnlyModifier(uid, now))
                _toRemove.Add(uid);
        }

        foreach (var uid in _toRemove)
        {
            RemComp<DutyServerSpeedAuthorityComponent>(uid);
        }
    }

    private void MarkAll<T>(EntityQueryEnumerator<T> query, bool actorOnly) where T : IComponent
    {
        while (query.MoveNext(out var uid, out _))
        {
            Mark(uid, actorOnly);
        }
    }

    private void Mark(EntityUid uid, bool actorOnly)
    {
        if (!_moveQuery.HasComp(uid))
            return;

        if (actorOnly && !_actorQuery.HasComp(uid))
            return;

        EnsureComp<DutyServerSpeedAuthorityComponent>(uid);
    }

    /// <summary>
    /// Та же логика, что в SandevistanSystem.OnRefreshSpeed: скорость меняется только в активной фазе и в откате.
    /// </summary>
    private static bool IsSandevistanSlowing(SandevistanUserComponent comp, TimeSpan now)
    {
        return comp.Active != null || comp.CrashUntil is { } crashUntil && now < crashUntil;
    }

    private bool HasServerOnlyModifier(EntityUid uid, TimeSpan now)
    {
        if (_janicartQuery.HasComp(uid))
            return true;

        if (!_actorQuery.HasComp(uid))
            return false;

        return _sandevistanQuery.TryComp(uid, out var sandevistan) && IsSandevistanSlowing(sandevistan, now)
               || _boostedQuery.HasComp(uid)
               || _shieldsQuery.HasComp(uid)
               || _slimeQuery.HasComp(uid);
    }
}
