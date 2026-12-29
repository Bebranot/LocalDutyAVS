// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Engine;
using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Tank.Interior;

/// <summary>
/// Зеркало состояния танка на карте интерьера. Экипаж, который смотрит внутрь, самого танка в PVS не видит
/// (он на другой карте), а звук мотора и башни слышать обязан. Обновляет сервер ~4 раза в секунду.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyTankInteriorStateComponent : Component
{
    [DataField, AutoNetworkedField]
    public DutyTankEngineState Engine;

    [DataField, AutoNetworkedField]
    public bool Apu;

    [DataField, AutoNetworkedField]
    public bool Powered;

    [DataField, AutoNetworkedField]
    public float Rpm;

    [DataField, AutoNetworkedField]
    public float Throttle;

    /// <summary>Клеток/с со знаком.</summary>
    [DataField, AutoNetworkedField]
    public float Speed;

    [DataField, AutoNetworkedField]
    public float YawRate;

    /// <summary>Угловая скорость башни, град/с, по модулю.</summary>
    [DataField, AutoNetworkedField]
    public float TurretSpeed;

    /// <summary>0..1.</summary>
    [DataField, AutoNetworkedField]
    public float EngineHealth = 1f;

    [DataField, AutoNetworkedField]
    public bool OnFire;

    /// <summary>0..1, здоровье привода башни (для скрежета в кабине).</summary>
    [DataField, AutoNetworkedField]
    public float TurretDriveHealth = 1f;

    /// <summary>Идёт голосовая реплика экипажа — клиент слегка приглушает петли двигателя/гусениц/башни.</summary>
    [DataField, AutoNetworkedField]
    public bool CrewVoiceActive;
}
