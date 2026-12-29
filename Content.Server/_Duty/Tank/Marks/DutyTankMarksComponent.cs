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
/// Активная временная указка командира (Shift+СКМ).
/// Живёт отдельно от <see cref="DutyTankMarksComponent"/>, чтобы не занимать слоты постоянных меток.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankPointerComponent : Component
{
    [ViewVariables]
    public DutyTankPointer? Pointer;

    [ViewVariables]
    public HashSet<ICommonSession> Recipients = new();

    /// <summary>Карта, на которой стоял танк при постановке указки — при смене карты указка сразу сбрасывается.</summary>
    [ViewVariables]
    public EntityUid TankMap;
}

public struct DutyTankPointer
{
    public EntityUid Map;
    public Vector2 Position;
    public EntityUid? TargetEntity;
    public int Hour;
    public int DistanceMeters;
    public float RelativeAngleRad;
    public TimeSpan StartedAt;
    public TimeSpan ExpiresAt;
    public string? TargetName;

    public DutyTankPointer(
        EntityUid map,
        Vector2 position,
        EntityUid? targetEntity,
        int hour,
        int distanceMeters,
        float relativeAngleRad,
        TimeSpan startedAt,
        TimeSpan expiresAt,
        string? targetName)
    {
        Map = map;
        Position = position;
        TargetEntity = targetEntity;
        Hour = hour;
        DistanceMeters = distanceMeters;
        RelativeAngleRad = relativeAngleRad;
        StartedAt = startedAt;
        ExpiresAt = expiresAt;
        TargetName = targetName;
    }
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
