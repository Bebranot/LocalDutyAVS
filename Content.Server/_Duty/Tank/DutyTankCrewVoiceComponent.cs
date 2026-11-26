// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Duty.Tank;

/// <summary>
/// Состояние реплик экипажа: кулдауны и замеры движения. Добавляет система сама, в прототип не нужен.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankCrewVoiceComponent : Component
{
    /// <summary>Общий кулдаун: экипаж не тараторит.</summary>
    [ViewVariables]
    public TimeSpan NextAny;

    /// <summary>Когда реплику можно повторить.</summary>
    [ViewVariables]
    public Dictionary<string, TimeSpan> NextLine = new();

    [ViewVariables]
    public TimeSpan NextPoll;

    /// <summary>Сколько секунд танк стоит на месте.</summary>
    [ViewVariables]
    public float StandTime;

    [ViewVariables]
    public float LastSpeed;

    /// <summary>Танк уверенно ехал (скорость выше 1) и ещё не остановился: по нему играет «остановились».</summary>
    [ViewVariables]
    public bool WasMoving;

    /// <summary>Чередуем «наводчик, готов» двух вариантов, чтобы не надоедало.</summary>
    [ViewVariables]
    public bool ReadyAlt;

    /// <summary>«Броня пробита» уже прозвучала; сбрасывается, когда корпус отремонтировали выше порога.</summary>
    [ViewVariables]
    public bool ArmorBreachedSaid;

    /// <summary>«Покинуть машину» уже прозвучало; сбрасывается после ремонта.</summary>
    [ViewVariables]
    public bool BailOutSaid;
}
