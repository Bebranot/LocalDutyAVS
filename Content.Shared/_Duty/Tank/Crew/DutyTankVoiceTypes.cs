// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Crew;

/// <summary>
/// Приоритет реплики в единственном голосовом канале танка Т-90М.
/// </summary>
[Serializable, NetSerializable]
public enum DutyTankVoicePriority : byte
{
    /// <summary>Обычные автоматические доклады (движение, зарядка, старт/стоп).</summary>
    AutoRoutine = 0,

    /// <summary>Ручные быстрые фразы экипажа и доклад дальности по метке командира.</summary>
    Interactive = 1,

    /// <summary>Аварийные доклады (пожар, пробитие, покинуть машину, критические поломки).</summary>
    Emergency = 2,
}

/// <summary>
/// Эмоциональный тон доклада дальности по метке командира.
/// </summary>
[Serializable, NetSerializable]
public enum DutyTankMarkTone : byte
{
    Regular = 0,
    Combat = 1,
    Panic = 2,
}
