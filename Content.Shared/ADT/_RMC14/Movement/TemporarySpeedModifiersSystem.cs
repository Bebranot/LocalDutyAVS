using Content.Shared.Movement.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Movement;

public sealed class TemporarySpeedModifiersSystem : EntitySystem
{
    [Dependency] private MovementSpeedModifierSystem _movementSpeedSystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    // _Duty: переиспользуемый список истёкших модификаторов (вместо new List на каждую сущность каждый тик)
    private readonly List<(TimeSpan ExpiresAt, float Walk, float Sprint)> _toRemove = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<TemporarySpeedModifiersComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovement);
    }

    private void OnRefreshMovement(Entity<TemporarySpeedModifiersComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        foreach (var modifier in ent.Comp.Modifiers)
        {
            if (modifier.ExpiresAt <= _timing.CurTime)
                continue;

            args.ModifySpeed(modifier.Walk, modifier.Sprint);
        }
    }

    public override void Update(float frameTime)
    {
        var time = _timing.CurTime;
        var speedModsQuery = EntityQueryEnumerator<TemporarySpeedModifiersComponent>();

        while (speedModsQuery.MoveNext(out var uid, out var speedModsComponent))
        {
            // _Duty-start: переиспользуем один список; без истёкших модификаторов выходим, не дёргая пересчёт скорости каждый тик
            _toRemove.Clear();

            foreach (var modifier in speedModsComponent.Modifiers)
            {
                if (modifier.ExpiresAt > time)
                    continue;

                _toRemove.Add(modifier);
            }

            if (_toRemove.Count == 0)
            {
                if (speedModsComponent.Modifiers.Count <= 0)
                {
                    RemCompDeferred<TemporarySpeedModifiersComponent>(uid);
                    _movementSpeedSystem.RefreshMovementSpeedModifiers(uid);
                }

                continue;
            }

            foreach (var modifier in _toRemove)
            {
                speedModsComponent.Modifiers.Remove(modifier);
            }

            Dirty(uid, speedModsComponent);
            // _Duty-end

            if (speedModsComponent.Modifiers.Count <= 0)
                RemCompDeferred<TemporarySpeedModifiersComponent>(uid);

            _movementSpeedSystem.RefreshMovementSpeedModifiers(uid);
        }
    }

    public void ModifySpeed(EntityUid entUid, List<TemporarySpeedModifierSet> modifiers)
    {
        if (_netManager.IsClient)
            return;

        var comp = EnsureComp<TemporarySpeedModifiersComponent>(entUid);

        foreach (var modifier in modifiers)
        {
            comp.Modifiers.Add((_timing.CurTime + modifier.Duration, modifier.Walk, modifier.Sprint));
        }

        // _Duty: раньше новый модификатор применялся пересчётом на следующем тике Update; теперь Update пересчитывает только при истечении
        _movementSpeedSystem.RefreshMovementSpeedModifiers(entUid);
    }
}
