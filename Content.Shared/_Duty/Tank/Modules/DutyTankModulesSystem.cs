// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Network;

namespace Content.Shared._Duty.Tank.Modules;

/// <summary>Единственная точка чтения и изменения узлов танка.</summary>
public sealed partial class DutyTankModulesSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;

    public float GetHealth(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        if (!Resolve(tank, ref comp, false))
            return DutyTankModulesComponent.MaxHealth;

        return comp.Health.TryGetValue(module, out var health) ? health : DutyTankModulesComponent.MaxHealth;
    }

    public bool IsWorking(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        return GetHealth(tank, module, comp) > 0f;
    }

    /// <summary>Доля здоровья 0..1.</summary>
    public float GetFraction(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        return GetHealth(tank, module, comp) / DutyTankModulesComponent.MaxHealth;
    }

    public void SetHealth(EntityUid tank, DutyTankModule module, float value, DutyTankModulesComponent? comp = null)
    {
        if (_net.IsClient || !Resolve(tank, ref comp, false))
            return;

        var old = GetHealth(tank, module, comp);
        value = Math.Clamp(value, 0f, DutyTankModulesComponent.MaxHealth);
        if (MathF.Abs(old - value) < 0.0001f)
            return;

        comp.Health[module] = value;
        Dirty(tank, comp);

        var ev = new DutyTankModuleChangedEvent(tank, module, old, value);
        RaiseLocalEvent(tank, ref ev, true);
    }

    public void Damage(EntityUid tank, DutyTankModule module, float amount, DutyTankModulesComponent? comp = null)
    {
        if (amount > 0f && Resolve(tank, ref comp, false))
            SetHealth(tank, module, GetHealth(tank, module, comp) - amount, comp);
    }

    public void Repair(EntityUid tank, DutyTankModule module, float amount, DutyTankModulesComponent? comp = null)
    {
        if (amount > 0f && Resolve(tank, ref comp, false))
            SetHealth(tank, module, GetHealth(tank, module, comp) + amount, comp);
    }

    public void SetFire(EntityUid tank, bool onFire, DutyTankModulesComponent? comp = null)
    {
        if (_net.IsClient || !Resolve(tank, ref comp, false) || comp.OnFire == onFire)
            return;

        comp.OnFire = onFire;
        Dirty(tank, comp);

        var ev = new DutyTankFireChangedEvent(tank, onFire);
        RaiseLocalEvent(tank, ref ev, true);
    }
}
