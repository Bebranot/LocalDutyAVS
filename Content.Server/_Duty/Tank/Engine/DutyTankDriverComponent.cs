// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Duty.Tank.Engine;

/// <summary>Сидящий за рычагами: какие действия ему выданы и каким танком он правит. Живёт, пока он в кресле.</summary>
[RegisterComponent]
public sealed partial class DutyTankDriverComponent : Component
{
    [ViewVariables]
    public EntityUid Seat;

    [ViewVariables]
    public EntityUid Tank;

    [ViewVariables]
    public List<EntityUid> Actions = new();
}
