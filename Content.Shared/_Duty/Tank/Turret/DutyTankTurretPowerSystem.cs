// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>Питание приводов башни и автомата заряжания: общий ответ для привода, АЗ и клиента.</summary>
public sealed partial class DutyTankTurretPowerSystem : EntitySystem
{
    [Dependency] private DutyTankModulesSystem _modules = default!;

    /// <summary>Есть бортовая сеть и узел работает. Без DutyTankEngineComponent считаем, что питание есть.</summary>
    public bool IsPowered(EntityUid tank, DutyTankModule module)
    {
        if (TryComp(tank, out DutyTankEngineComponent? engine) && !engine.Powered)
            return false;

        return _modules.IsWorking(tank, module);
    }

    /// <summary>Доля здоровья узла 0..1.</summary>
    public float GetFraction(EntityUid tank, DutyTankModule module)
    {
        return _modules.GetFraction(tank, module);
    }
}
