// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Tank.Drive;

/// <summary>
/// Гусеничный ход вместо сеточной езды RMC: плавный курс корпуса, бортовые коробки, рычаги поворота.
/// Считается в предикте у мехвода (см. <see cref="DutyTankDrivetrain"/>), поэтому всё состояние — обычные сетевые поля.
/// Масштаб: 1 клетка/с ≈ 8.6 км/ч, чтобы 60 км/ч были 7 клетками/с, а не шестнадцатью.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyTankDriveComponent : Component
{
    public const float KmhPerTile = 8.57f;

    // --- Настройка ---

    /// <summary>Скорость передачи (клеток/с) на <see cref="RatedRpm"/>, 1..7.</summary>
    [DataField]
    public float[] GearSpeeds = { 0.9f, 1.5f, 2.3f, 3.3f, 4.4f, 5.6f, 7f };

    /// <summary>Расчётный радиус поворота на передаче (клеток): БКП поворачивает разницей передач бортов, а не тормозом.</summary>
    [DataField]
    public float[] GearRadii = { 1.45f, 3.1f, 4f, 5.5f, 7.5f, 10f, 15f };

    [DataField]
    public float ReverseSpeed = 0.47f;

    [DataField]
    public float IdleRpm = 800f;

    [DataField]
    public float RatedRpm = 2000f;

    [DataField]
    public float MaxRpm = 2200f;

    /// <summary>Ниже этих оборотов под нагрузкой дизель глохнет.</summary>
    [DataField]
    public float StallRpm = 450f;

    [DataField]
    public float UpshiftRpm = 1900f;

    [DataField]
    public float DownshiftRpm = 1050f;

    /// <summary>Предел сцепления гусениц — выше этого ускорения танк не разгонится. 0.85 даёт разгон 0-60 км/ч за ~8 с: реальный Т-90 медленнее (~10+ с), но на станции вялый танк мешает больше, чем радует реализмом.</summary>
    [DataField]
    public float AccelCap = 0.85f;

    /// <summary>Тяговая постоянная: ускорение = PowerScale / скорость передачи.</summary>
    [DataField]
    public float PowerScale = 1.8f;

    [DataField]
    public float RollingResistance = 0.12f;

    [DataField]
    public float EngineBrake = 0.35f;

    [DataField]
    public float ServiceBrake = 2.6f;

    [DataField]
    public float ParkingBrakeForce = 4f;

    /// <summary>Сколько секунд без тяги занимает переключение.</summary>
    [DataField]
    public float ShiftTime = 0.45f;

    /// <summary>Сколько держать «назад» на месте, чтобы автомат включил заднюю (раньше — это ещё тормоз).</summary>
    [DataField]
    public float ReverseHoldTime = 0.35f;

    /// <summary>Радиус разворота вокруг заторможенной гусеницы: половина колеи. Нейтрального разворота у Т-90 нет.</summary>
    [DataField]
    public float PivotRadius = 0.65f;

    [DataField]
    public float PivotYaw = 0.55f;

    [DataField]
    public float YawAcceleration = 1.8f;

    /// <summary>Доля газа при зажатом шаге (Shift).</summary>
    [DataField]
    public float HalfThrottle = 0.45f;

    // --- Состояние ---

    /// <summary>-1 задняя, 0 нейтраль, 1..7 вперёд.</summary>
    [DataField, AutoNetworkedField]
    public int Gear;

    /// <summary>Ручной выбор передач (автомат Т-90М отключаем).</summary>
    [DataField, AutoNetworkedField]
    public bool ManualGearbox;

    [DataField, AutoNetworkedField]
    public bool ParkingBrake = true;

    [DataField, AutoNetworkedField]
    public float Rpm;

    /// <summary>Угловая скорость корпуса, рад/с, плюс — против часовой.</summary>
    [DataField, AutoNetworkedField]
    public float YawRate;

    /// <summary>Фактический газ 0..1 — нужен двигателю (расход, нагрев) и звуку.</summary>
    [DataField, AutoNetworkedField]
    public float Throttle;

    [DataField, AutoNetworkedField]
    public bool Braking;

    /// <summary>-1 вправо, +1 влево (против часовой).</summary>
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

    /// <summary>
    /// Обороты в последнем отправленном состоянии. Не сетевое: сервер шлёт <see cref="Rpm"/> ступенями и по этому
    /// значению решает, пора ли снова (см. GridVehicleMoverSystem.DutyDirtyDriveIfChanged).
    /// </summary>
    [ViewVariables]
    public float NetRpm;

    public bool Shifting => ShiftLeft > 0f;
}
