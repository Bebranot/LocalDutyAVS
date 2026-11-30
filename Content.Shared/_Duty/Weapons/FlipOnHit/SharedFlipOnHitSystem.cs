// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Weapons.FlipOnHit;

public abstract class SharedFlipOnHitSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private StandingStateSystem _standingState = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FlipOnHitComponent, MeleeHitEvent>(OnHit);
    }

    private void OnHit(Entity<FlipOnHitComponent> ent, ref MeleeHitEvent args)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        if (args.HitEntities.Count == 0)
            return;

        if (TryComp(ent, out ItemToggleComponent? itemToggle) && !itemToggle.Activated)
            return;

        if (_standingState.IsDown(args.User))
            return;

        foreach (var damaged in args.HitEntities)
        {
            if (!HasComp<MobStateComponent>(damaged))
                continue;

            PlayAnimation(damaged);
        }
    }

    protected abstract void PlayAnimation(EntityUid target);
}

[Serializable, NetSerializable]
public sealed class FlipOnHitEvent(NetEntity target) : EntityEventArgs
{
    public NetEntity Target = target;
}
