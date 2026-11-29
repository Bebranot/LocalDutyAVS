// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Cyberware;

/// <summary>
/// Имплант встаёт только сотруднику указанных отделов: печать прошивается под личный номер,
/// у чужого организма прошивка не проходит рукопожатие. Без этого украденный из СБ набор
/// «Нейро-печати командования» превращался бы в готовый ключ от всей станции.
/// Проверяет Content.Server/_Duty/Cyberware/DutyCyberDepartmentRestrictionSystem.
/// </summary>
[RegisterComponent]
public sealed partial class DutyCyberDepartmentRestrictionComponent : Component
{
    [DataField(required: true)]
    public List<ProtoId<DepartmentPrototype>> Departments = new();

    [DataField]
    public LocId DeniedReason = "duty-cyber-department-denied";
}
