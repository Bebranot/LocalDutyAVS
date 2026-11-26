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

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DutyTankCrusherComponent, GridVehicleMoverComponent, FixturesComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crusher, out var mover, out var fixtures, out var xform))
        {
            if (now < crusher.NextCrush || MathF.Abs(mover.CurrentSpeed) < crusher.MinSpeed)
                continue;

            crusher.NextCrush = now + crusher.Interval;
            Crush((uid, crusher), fixtures, xform, MathF.Abs(mover.CurrentSpeed));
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
            if (_mobState.IsDead(mob, mob.Comp))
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
