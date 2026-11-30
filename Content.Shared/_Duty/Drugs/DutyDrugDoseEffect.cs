// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.EntityEffects;

namespace Content.Shared._Duty.Drugs;

/// <summary>
/// Эффект реагента: каждый тик метаболизма добавляет «нагрузку» по классам веществ.
/// Ставится в YAML реагента вместо старого радужного <c>SeeingRainbow</c>:
/// <code>
/// - !type:DutyDrugDose
///   classes:
///     Opioid: 0.25
/// </code>
/// Вклад умножается на scale эффекта, поэтому большая доза даёт более сильное состояние.
/// Обрабатывается на сервере (<c>Content.Server._Duty.Drugs</c>).
/// </summary>
public sealed partial class DutyDrugDose : EntityEffectBase<DutyDrugDose>
{
    /// <summary>Вклад в нагрузку каждого класса за один тик метаболизма при scale = 1.</summary>
    [DataField]
    public Dictionary<DutyDrugClass, float> Classes = new();

    /// <summary>
    /// Антагонист (галоперидол): вместо добавления снижает нагрузку перечисленных классов
    /// на их значение. Если <see cref="Classes"/> пуст — гасит психоделики и диссоциативы.
    /// </summary>
    [DataField]
    public bool Clear;
}
