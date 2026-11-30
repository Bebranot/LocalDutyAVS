// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Duty.AntagObjectives;

/// <summary>
/// Маркер цели, текст которой написал админ в панели заданий. Проверить её автоматически нечем,
/// поэтому прогресс 0, пока админ не отметит результат (<see cref="DutyObjectiveOverrideComponent"/>).
/// В Shared, чтобы прототип грузился и на клиенте без записи в игнор-списке.
/// </summary>
[RegisterComponent]
public sealed partial class DutyCustomObjectiveComponent : Component;
