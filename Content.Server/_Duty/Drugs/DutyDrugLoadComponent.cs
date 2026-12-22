// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Heartbeat;

namespace Content.Server._Duty.Drugs;

/// <summary>
/// Серверная «кухня» состояния под веществами: сырая нагрузка, сглаженная интенсивность,
/// толерантность и таймеры фраз. В сеть не уходит — клиент видит только итоговый
/// <c>DutyDrugStateComponent</c>. Массивы индексируются по <c>DutyDrugClass</c>.
/// </summary>
[RegisterComponent]
public sealed partial class DutyDrugLoadComponent : Component
{
    public const int ClassCount = 5;

    /// <summary>Индекс «отходняка» в массиве таймеров фраз (сразу после классов).</summary>
    public const int CrashPhraseIndex = ClassCount;

    /// <summary>Сырая нагрузка: пополняется каждый тик метаболизма, затухает экспоненциально.</summary>
    public float[] Load = new float[ClassCount];

    /// <summary>Сглаженная интенсивность 0..1 до учёта толерантности.</summary>
    public float[] Intensity = new float[ClassCount];

    /// <summary>Пик интенсивности стимулятора с момента последнего отходняка.</summary>
    public float StimPeak;

    /// <summary>Отходняк уже запущен для этого «прихода» — не запускать повторно, пока стимулятор не спадёт.</summary>
    public bool CrashLatched;

    /// <summary>Толерантность 0..1 (на деле ограничена потолком системы).</summary>
    public float Tolerance;

    /// <summary>Значение отходняка 0..1 (затем копируется в сетевой компонент).</summary>
    public float StimCrash;

    /// <summary>Когда показывать следующую фразу: по классам и отдельно отходняк.</summary>
    public TimeSpan[] NextPhrase = new TimeSpan[ClassCount + 1];

    /// <summary>Накопитель интервала Update.</summary>
    public float Accumulator;

    /// <summary>Какой минимальный пульс мы сейчас выставили сердцебиению.</summary>
    public HeartbeatLevel AppliedHeartbeat = HeartbeatLevel.None;
}
