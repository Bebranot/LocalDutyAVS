// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Duty.AntagObjectives;

/// <summary>
/// Вешается на сущность цели, когда админ вручную отметил её выполненной/проваленной.
/// Читается в <c>SharedObjectivesSystem.GetProgress</c> раньше систем условий: подписка на
/// ObjectiveGetProgressEvent тут не годится — пришлось бы перебивать порядок с тремя десятками систем.
/// Не сетевой: прогресс клиенту и так уходит готовым <c>ObjectiveInfo</c> с сервера.
/// </summary>
[RegisterComponent]
public sealed partial class DutyObjectiveOverrideComponent : Component
{
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public DutyObjectiveForcedState State = DutyObjectiveForcedState.None;
}
