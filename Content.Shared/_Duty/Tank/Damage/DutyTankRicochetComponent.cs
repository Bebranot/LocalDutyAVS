// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Physics.Events;

namespace Content.Shared._Duty.Tank.Damage;

/// <summary>
/// Пометка пули, срикошетившей от брони Т-90М: исключает повторное столкновение
/// с тем же танком и ограничивает число рикошетов.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyTankRicochetedComponent : Component
{
    /// <summary>Танк, от которого пуля уже отскочила (повторные коллизии игнорируются).</summary>
    [DataField, AutoNetworkedField]
    public EntityUid IgnoredTank;

    /// <summary>Сколько ещё рикошетов разрешено этой пуле.</summary>
    [DataField, AutoNetworkedField]
    public int BouncesRemaining;
}

/// <summary>
/// Общая система предотвращения повторных столкновений срикошетившей пули с тем же танком.
/// </summary>
public sealed class SharedDutyTankRicochetSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankRicochetedComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(Entity<DutyTankRicochetedComponent> ent, ref PreventCollideEvent args)
    {
        if (args.Cancelled)
            return;

        if (ent.Comp.IgnoredTank.IsValid() && args.OtherEntity == ent.Comp.IgnoredTank)
            args.Cancelled = true;
    }
}
