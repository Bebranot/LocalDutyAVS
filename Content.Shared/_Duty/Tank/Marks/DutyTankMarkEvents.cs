// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Marks;

/// <summary>
/// Командир просит поставить (или снять, если ткнул в существующую) метку в точке.
/// Клиенту не доверяем: сервер сам проверяет место, дальность и частоту.
/// </summary>
[Serializable, NetSerializable]
public sealed class RequestDutyTankMarkEvent : EntityEventArgs
{
    public NetCoordinates Coordinates;

    public RequestDutyTankMarkEvent(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}

/// <summary>
/// Текущий список меток танка. Шлётся только сессиям экипажа, поэтому метки не видит никто снаружи:
/// сущность в PVS увидели бы все, кто рядом.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankMarksUpdateEvent : EntityEventArgs
{
    public NetEntity Tank;
    public List<DutyTankMarkData> Marks;

    public DutyTankMarksUpdateEvent(NetEntity tank, List<DutyTankMarkData> marks)
    {
        Tank = tank;
        Marks = marks;
    }
}

/// <summary>Одна метка: номер для подписи, точка на внешней карте (относительно самой карты) и время исчезновения.</summary>
[Serializable, NetSerializable]
public readonly record struct DutyTankMarkData(int Number, NetCoordinates Coordinates, TimeSpan ExpiresAt);

/// <summary>
/// Активные временные указки экипажа (Shift+СКМ) для текущего экипажа танка.
/// Передаются только сессиям экипажа без спавна сетевой сущности в общем PVS.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankPointerUpdateEvent : EntityEventArgs
{
    public NetEntity Tank;
    public List<DutyTankPointerData> Pointers;

    public DutyTankPointerUpdateEvent(NetEntity tank, List<DutyTankPointerData> pointers)
    {
        Tank = tank;
        Pointers = pointers;
    }
}

/// <summary>
/// Данные одной временной указки члена экипажа.
/// Для внутреннего вида передаются предвычисленные относительный угол, час и дистанция,
/// чтобы клиент никогда не проецировал внешние мировые координаты на карту интерьера.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct DutyTankPointerData(
    NetEntity Sender,
    DutyTankCrewRole SenderRole,
    string SenderName,
    NetCoordinates Coordinates,
    NetEntity? TargetEntity,
    int Hour,
    int DistanceMeters,
    float RelativeAngleRad,
    TimeSpan StartedAt,
    TimeSpan ExpiresAt,
    string? TargetName);
