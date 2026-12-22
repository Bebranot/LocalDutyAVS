// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Электропривод башни с инерцией. Лежит на сущности башни (хардпоинт), шаг считает VehicleTurretSystem.
/// Питание: бортовая сеть танка и узел TurretDrive; без него остаётся ручной привод и пропадает стабилизация.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyTankTurretDriveComponent : Component
{
    /// <summary>Предельная скорость поворота, град/с.</summary>
    [DataField]
    public float MaxSpeed = 40f;

    /// <summary>Разгон и торможение, град/с².</summary>
    [DataField]
    public float Acceleration = 60f;

    /// <summary>Скорость ручного привода (маховики), град/с.</summary>
    [DataField]
    public float ManualSpeed = 4f;

    /// <summary>
    /// Текущая скорость поворота, град/с, со знаком. Сетевое: клиент предсказывает поворот и при откате
    /// должен вернуть и скорость, иначе башня у наводчика разгоняется от накопленного значения.
    /// Dirty — только при изменении (разгон/торможение), на постоянной скорости и в покое трафика нет.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float CurrentSpeed;
}
