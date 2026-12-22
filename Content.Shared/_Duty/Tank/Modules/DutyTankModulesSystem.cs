// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Tank.Modules;

/// <summary>Единственная точка чтения и изменения узлов танка.</summary>
public sealed partial class DutyTankModulesSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Электроника, которую глушит ЭМИ. Дизель, трансмиссия и гусеницы — механика, им ЭМИ нипочём.</summary>
    public static readonly DutyTankModule[] EmpModules =
    {
        DutyTankModule.Battery,
        DutyTankModule.TurretDrive,
        DutyTankModule.Autoloader,
    };

    /// <summary>Узел сейчас заглушён ЭМИ. Единая точка: IsWorking и GetFraction берут ответ отсюда.</summary>
    public bool IsEmpDisabled(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        if (!Resolve(tank, ref comp, false) || _timing.CurTime >= comp.EmpUntil)
            return false;

        return Array.IndexOf(EmpModules, module) >= 0;
    }

    /// <summary>Заглушить электронику на <paramref name="duration"/>; более короткий импульс уже идущий не сокращает.</summary>
    public void ApplyEmp(EntityUid tank, TimeSpan duration, DutyTankModulesComponent? comp = null)
    {
        if (_net.IsClient || !Resolve(tank, ref comp, false))
            return;

        var until = _timing.CurTime + duration;
        if (until <= comp.EmpUntil)
            return;

        comp.EmpUntil = until;
        Dirty(tank, comp);
    }

    public float GetHealth(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        if (!Resolve(tank, ref comp, false))
            return DutyTankModulesComponent.MaxHealth;

        return comp.Health.TryGetValue(module, out var health) ? health : DutyTankModulesComponent.MaxHealth;
    }

    /// <summary>Здоровье > 0 и узел не заглушён ЭМИ. GetHealth при этом остаётся «честным»: ремонт и урон работают с ним.</summary>
    public bool IsWorking(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        return GetHealth(tank, module, comp) > 0f && !IsEmpDisabled(tank, module, comp);
    }

    /// <summary>Доля здоровья 0..1.</summary>
    public float GetFraction(EntityUid tank, DutyTankModule module, DutyTankModulesComponent? comp = null)
    {
        if (IsEmpDisabled(tank, module, comp))
            return 0f;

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
