// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Player;

namespace Content.Server._Duty.Tank.Marks;

/// <summary>
/// Метки командира на танке. Только серверный: клиенту метки уходят отдельным событием экипажу,
/// сетевой компонент разослал бы их всем, кто видит танк.
/// Висит, пока есть живые метки; без меток снимается.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankMarksComponent : Component
{
    /// <summary>По времени постановки: первая — самая старая.</summary>
    [ViewVariables]
    public List<DutyTankMark> Marks = new();

    /// <summary>Кому отправлен текущий список: по смене состава понимаем, что вошедшему надо дослать метки.</summary>
    [ViewVariables]
    public HashSet<ICommonSession> Recipients = new();

    [ViewVariables]
    public TimeSpan NextRequest;
}

/// <summary>
/// Постоянный серверный трекер последних попаданий по танку для выбора тона доклада дальности по метке.
/// Живёт отдельно от <see cref="DutyTankMarksComponent"/>, чтобы таймер боя не терялся при истечении меток.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankMarksTrackerComponent : Component
{
    [ViewVariables]
    public TimeSpan? LastHitTime;

    [ViewVariables]
    public float? LastHullIntegrity;
}

public struct DutyTankMark
{
    public int Number;
    public EntityUid Map;
    public Vector2 Position;
    public TimeSpan ExpiresAt;

    public DutyTankMark(int number, EntityUid map, Vector2 position, TimeSpan expiresAt)
    {
        Number = number;
        Map = map;
        Position = position;
        ExpiresAt = expiresAt;
    }
}
