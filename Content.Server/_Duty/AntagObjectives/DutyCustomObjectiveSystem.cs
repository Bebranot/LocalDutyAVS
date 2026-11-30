// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.AntagObjectives;
using Content.Shared.Objectives.Components;

namespace Content.Server._Duty.AntagObjectives;

public sealed class DutyCustomObjectiveSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DutyCustomObjectiveComponent, ObjectiveGetProgressEvent>(OnGetProgress);
    }

    private void OnGetProgress(Entity<DutyCustomObjectiveComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        // Без ручной отметки своё задание считается невыполненным: проверить его коду нечем.
        args.Progress ??= 0f;
    }
}
