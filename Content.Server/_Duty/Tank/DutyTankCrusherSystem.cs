// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Physics;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank;

/// <summary>
/// Давит мобов под движущимся танком. Отдельно от столкновений GridVehicleMover: лежащих тот пропускает,
/// а под гусеницами как раз лежат.
/// </summary>
public sealed class DutyTankCrusherSystem : EntitySystem
{
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly TransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly TimeSpan Knockdown = TimeSpan.FromSeconds(1.5);

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly List<EntityUid> _expired = new();

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DutyTankCrusherComponent, GridVehicleMoverComponent, FixturesComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crusher, out var mover, out var fixtures, out var xform))
        {
            if (now < crusher.NextCrush)
                continue;

            crusher.NextCrush = now + crusher.Interval;

            // Выход из салона отслеживаем и на стоянке: вылезший в тот же шаг, когда танк тронулся, тоже под защитой.
            TrackExits((uid, crusher), now);

            if (MathF.Abs(mover.CurrentSpeed) < crusher.MinSpeed)
                continue;

            Crush((uid, crusher), fixtures, xform, MathF.Abs(mover.CurrentSpeed));
        }
    }

    /// <summary>Кто был в салоне на прошлом шаге и пропал сейчас, получает иммунитет к давке.</summary>
    private void TrackExits(Entity<DutyTankCrusherComponent> tank, TimeSpan now)
    {
        var comp = tank.Comp;

        if (comp.ExitImmunity.Count > 0)
        {
            _expired.Clear();
            foreach (var (uid, until) in comp.ExitImmunity)
            {
                if (now >= until || TerminatingOrDeleted(uid))
                    _expired.Add(uid);
            }

            foreach (var uid in _expired)
            {
                comp.ExitImmunity.Remove(uid);
            }
        }

        if (!TryComp(tank, out VehicleInteriorComponent? interior))
            return;

        // Access-анализатор разрешает только чтение поля чужого компонента, поэтому берём ссылку в локальную.
        var passengers = interior.Passengers;
        var until2 = now + TimeSpan.FromSeconds(comp.ExitImmunitySeconds);
        foreach (var prev in comp.PrevPassengers)
        {
            if (!passengers.Contains(prev))
                comp.ExitImmunity[prev] = until2;
        }

        comp.PrevPassengers.Clear();
        foreach (var passenger in passengers)
        {
            comp.PrevPassengers.Add(passenger);
        }
    }

    private void Crush(Entity<DutyTankCrusherComponent> tank, FixturesComponent fixtures, TransformComponent xform, float speed)
    {
        var first = true;
        var hull = Box2.Empty;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            var aabb = fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
            hull = first ? aabb : hull.Union(aabb);
            first = false;
        }

        if (first)
            return;

        hull = hull.Enlarged(tank.Comp.Margin);
        var (pos, rot) = _transform.GetWorldPositionRotation(xform);
        var driver = CompOrNull<VehicleComponent>(tank)?.Operator;

        // На ходу моб под корпусом недолго: шагов давки выходит меньше, поэтому бьём сильнее.
        var damage = tank.Comp.Damage * MathF.Max(1f, speed / 3f);

        _mobs.Clear();
        _lookup.GetEntitiesInRange(xform.MapID, pos, MathF.Max(hull.Width, hull.Height), _mobs, LookupFlags.Dynamic | LookupFlags.Sundries);
        foreach (var mob in _mobs)
        {
            if (_mobState.IsDead(mob, mob.Comp) || tank.Comp.ExitImmunity.ContainsKey(mob.Owner))
                continue;

            var local = (-rot).RotateVec(_transform.GetWorldPosition(mob) - pos);
            if (!hull.Contains(local))
                continue;

            _stun.TryKnockdown(mob.Owner, Knockdown);
            _damageable.TryChangeDamage(mob.Owner, damage, origin: driver);

            if (TerminatingOrDeleted(mob) || _mobState.IsDead(mob))
                _audio.PlayPvs(tank.Comp.KillSound, xform.Coordinates);
        }
    }
}
