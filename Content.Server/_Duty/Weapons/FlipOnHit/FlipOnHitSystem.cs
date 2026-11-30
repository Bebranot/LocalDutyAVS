// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Weapons.FlipOnHit;
using Robust.Shared.Player;

namespace Content.Server._Duty.Weapons.FlipOnHit;

public sealed class FlipOnHitSystem : SharedFlipOnHitSystem
{
    protected override void PlayAnimation(EntityUid target)
    {
        var filter = Filter.Pvs(target, entityManager: EntityManager);

        // Сам крутящийся игрок проигрывает анимацию в предсказании, второй раз ему её не шлём.
        if (TryComp<ActorComponent>(target, out var actor))
            filter.RemovePlayer(actor.PlayerSession);

        RaiseNetworkEvent(new FlipOnHitEvent(GetNetEntity(target)), filter);
    }
}
