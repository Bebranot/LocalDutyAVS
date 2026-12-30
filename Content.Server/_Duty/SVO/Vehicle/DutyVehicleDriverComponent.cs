// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

namespace Content.Server._Duty.SVO.Vehicle;

/// <summary>Выданные действия и привязка водителя к креслу/машине (только сервер).</summary>
[RegisterComponent]
public sealed partial class DutyVehicleDriverComponent : Component
{
    [ViewVariables]
    public EntityUid Seat;

    [ViewVariables]
    public EntityUid Vehicle;

    [ViewVariables]
    public List<EntityUid> Actions = new();
}
