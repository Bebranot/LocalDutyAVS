// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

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
