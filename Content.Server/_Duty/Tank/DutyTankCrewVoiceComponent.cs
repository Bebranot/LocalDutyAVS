// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using Content.Shared.Mobs;

namespace Content.Server._Duty.Tank;

/// <summary>
/// Состояние единственного голосового канала экипажа танка: активные потоки, очередь клипов,
/// приоритет, кулдауны автодокладов и замеры движения.
/// Добавляется системой автоматически, в прототип не требуется.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankCrewVoiceComponent : Component
{
    /// <summary>Все активные аудиопотоки текущей реплики (внутренний глобальный + внешний с корпуса).</summary>
    [ViewVariables]
    public List<EntityUid> ActiveStreams = new();

    /// <summary>Ожидающие воспроизведения клипы многочастной реплики (например, вводная + «100»).</summary>
    [ViewVariables]
    public Queue<(string Path, TimeSpan PlayAt)> PendingClips = new();

    /// <summary>Идентификатор текущей реплики; увеличивается при каждой новой или прерванной реплике.</summary>
    [ViewVariables]
    public ulong UtteranceId;

    /// <summary>Приоритет текущей активной реплики.</summary>
    [ViewVariables]
    public DutyTankVoicePriority ActivePriority;

    /// <summary>Время окончания текущей реплики (включая все отложенные клипы).</summary>
    [ViewVariables]
    public TimeSpan ActiveUntil;

    /// <summary>Ключ текущей реплики (для отладки и дебаунса).</summary>
    [ViewVariables]
    public string? ActiveLineKey;

    /// <summary>Нужно ли проецировать оставшиеся клипы текущей реплики наружу (если это крик).</summary>
    [ViewVariables]
    public bool ActiveIsShout;

    /// <summary>Громкость оставшихся клипов внутри танка (дБ).</summary>
    [ViewVariables]
    public float ActiveInteriorVolumeDb;

    /// <summary>Громкость оставшихся клипов снаружи с корпуса (дБ).</summary>
    [ViewVariables]
    public float ActiveExteriorVolumeDb;

    /// <summary>Дальность слышимости оставшихся клипов снаружи.</summary>
    [ViewVariables]
    public float ActiveExteriorMaxDistance;

    /// <summary>Последнее отправленное значение флага активности голоса для приглушения петель.</summary>
    [ViewVariables]
    public bool VoiceActiveFlag;

    /// <summary>Общий кулдаун только для автоматических обычных реплик (не зависит от ручного 1.5с).</summary>
    [ViewVariables]
    public TimeSpan NextAutoAny;

    /// <summary>Когда конкретную реплику или тип аварии можно повторить.</summary>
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

    /// <summary>Счётчик чередования вариантов автодокладов.</summary>
    [ViewVariables]
    public int VariantCounter;

    /// <summary>Индекс последнего проигранного варианта по ключу пула (для исключения повторов подряд).</summary>
    [ViewVariables]
    public Dictionary<string, int> LastVariantByPool = new();

    /// <summary>Идентификатор текущего активного цикла автомата заряжания.</summary>
    [ViewVariables]
    public uint ActiveLoadCycleId;

    /// <summary>Пушечный хардпоинт текущего активного цикла автомата заряжания.</summary>
    [ViewVariables]
    public EntityUid? ActiveLoadCannon;

    /// <summary>Был ли текущий цикл сменой типа снаряда.</summary>
    [ViewVariables]
    public bool ActiveLoadIsTypeChange;

    /// <summary>Ключ боеприпаса текущего цикла (ap / heat / he).</summary>
    [ViewVariables]
    public string? ActiveLoadAmmoKey;

    /// <summary>Последний CycleId, для которого уже был произнесён автодоклад «Готово».</summary>
    [ViewVariables]
    public uint LastReadyCycleId;

    /// <summary>Последнее известное состояние здоровья каждого члена экипажа (для точных докладов ранений/потерь).</summary>
    [ViewVariables]
    public Dictionary<EntityUid, MobState> LastCrewMobState = new();

    /// <summary>Время последнего автоматического доклада о ранении члена экипажа.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> LastCrewWoundedReport = new();

    /// <summary>«Броня пробита» уже прозвучала; сбрасывается, когда корпус отремонтировали выше порога.</summary>
    [ViewVariables]
    public bool ArmorBreachedSaid;

    /// <summary>«Покинуть машину» уже прозвучало; сбрасывается после ремонта.</summary>
    [ViewVariables]
    public bool BailOutSaid;
}
