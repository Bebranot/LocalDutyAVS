// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.SVO.Vehicle;

/// <summary>
/// Колёсный ход с плавным поворотом, инерцией и коробкой передач (по аналогии с DutyTankDrive,
/// но с автомобильной кинематикой: без разворота на месте, с углом поворота колёс и возвратом руля).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyVehicleDriveComponent : Component
{
    public const float KmhPerTile = 8.57f;

    // --- Настройка ---

    /// <summary>Скорость передачи (клеток/с) на номинальных оборотах, 1..5.</summary>
    [DataField]
    public float[] GearSpeeds = { 1.3f, 2.5f, 4.0f, 5.6f, 7.6f };

    [DataField]
    public float ReverseSpeed = 1.6f;

    /// <summary>Колёсная база в тайлах: чем длиннее, тем шире радиус разворота.</summary>
    [DataField]
    public float Wheelbase = 2.1f;

    /// <summary>Максимальный угол поворота передних колёс (радианы).</summary>
    [DataField]
    public float MaxSteerAngle = 0.58f;

    /// <summary>Скорость поворота руля (рад/с).</summary>
    [DataField]
    public float SteerRate = 2.6f;

    /// <summary>Скорость возврата руля в ноль (рад/с).</summary>
    [DataField]
    public float SteerReturnRate = 3.4f;

    [DataField]
    public float IdleRpm = 800f;

    [DataField]
    public float RatedRpm = 2800f;

    [DataField]
    public float MaxRpm = 3600f;

    [DataField]
    public float StallRpm = 500f;

    [DataField]
    public float UpshiftRpm = 2750f;

    [DataField]
    public float DownshiftRpm = 1250f;

    /// <summary>Максимальное ускорение (клеток/с²).</summary>
    [DataField]
    public float AccelCap = 2.2f;

    /// <summary>Тяговая постоянная: ускорение = PowerScale / скорость передачи.</summary>
    [DataField]
    public float PowerScale = 4.6f;

    /// <summary>Сопротивление качению шин — ниже, чем у гусениц, машина катится дольше.</summary>
    [DataField]
    public float RollingResistance = 0.24f;

    [DataField]
    public float EngineBrake = 0.65f;

    [DataField]
    public float ServiceBrake = 4.2f;

    [DataField]
    public float ParkingBrakeForce = 5.5f;

    [DataField]
    public float ShiftTime = 0.3f;

    [DataField]
    public float ReverseHoldTime = 0.28f;

    [DataField]
    public float HalfThrottle = 0.5f;

    // --- Состояние ---

    /// <summary>-1 задняя, 0 нейтраль, 1..5 вперёд.</summary>
    [DataField, AutoNetworkedField]
    public int Gear;

    [DataField, AutoNetworkedField]
    public bool ManualGearbox;

    [DataField, AutoNetworkedField]
    public bool ParkingBrake = true;

    [DataField, AutoNetworkedField]
    public float Rpm;

    /// <summary>Текущий угол поворота передних колёс (рад, + влево / - вправо).</summary>
    [DataField, AutoNetworkedField]
    public float SteerAngle;

    /// <summary>Угловая скорость кузова (рад/с, + против часовой).</summary>
    [DataField, AutoNetworkedField]
    public float YawRate;

    /// <summary>Фактический газ 0..1.</summary>
    [DataField, AutoNetworkedField]
    public float Throttle;

    [DataField, AutoNetworkedField]
    public bool Braking;

    [DataField, AutoNetworkedField]
    public int Steer;

    [DataField, AutoNetworkedField]
    public float ShiftLeft;

    [DataField, AutoNetworkedField]
    public float SinceShift = 10f;

    [DataField, AutoNetworkedField]
    public float ReverseHold;

    [DataField, AutoNetworkedField]
    public float LugTime;

    [ViewVariables]
    public float NetRpm;

    public bool Shifting => ShiftLeft > 0f;
}
