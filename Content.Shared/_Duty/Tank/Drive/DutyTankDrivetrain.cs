// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Duty.Tank.Drive;

/// <summary>
/// Чистая математика хода: педали и рычаги → передача, обороты, скорость, поворот.
/// Без сущностей и времени мира, чтобы считалось одинаково на клиенте и сервере и проверялось юнит-тестом.
/// </summary>
public static class DutyTankDrivetrain
{
    /// <summary>Ниже этой скорости танк считается стоящим.</summary>
    public const float StandSpeed = 0.05f;

    /// <summary>Предел скорости, на котором «рычаг без газа» превращается в разворот на месте.</summary>
    private const float PivotMaxSpeed = 0.45f;

    private const float RpmRate = 2500f;
    private const float SpinDownRate = 1200f;
    private const float MinShiftGap = 0.8f;
    private const float StallDelay = 1f;

    /// <summary>Выше этих оборотов после переключения вниз блокировка передачу не пустит.</summary>
    private const float OverspeedRpm = 2400f;

    /// <summary>
    /// Потолок <see cref="DutyTankDriveComponent.SinceShift"/>: он сравнивается только с <see cref="MinShiftGap"/>,
    /// а бесконечный рост менял бы сетевое поле каждый тик и не давал бы не слать состояние стоящего танка.
    /// </summary>
    private const float SinceShiftCap = 10f;

    /// <param name="Pedal">+1 вперёд, -1 назад/тормоз, 0 отпущено.</param>
    /// <param name="Steer">+1 левый рычаг (против часовой), -1 правый.</param>
    /// <param name="Half">Прикрытый газ.</param>
    /// <param name="EngineRunning">Дизель крутится и трансмиссия цела.</param>
    /// <param name="Power">Множитель тяги.</param>
    public readonly record struct Input(
        int Pedal,
        int Steer,
        bool Half,
        bool EngineRunning,
        float Power,
        bool LeftTrack = true,
        bool RightTrack = true,
        bool Transmission = true);

    /// <summary>Шаг модели. Возвращает true, если двигатель заглох под нагрузкой.</summary>
    public static bool Step(DutyTankDriveComponent drive, ref float speed, in Input input, float dt)
    {
        // Мусор в скорости (NaN/∞ из кривого прототипа) обрушил бы MathF.Sign исключением — сбрасываем в ноль.
        if (!float.IsFinite(speed))
            speed = 0f;

        if (!float.IsFinite(drive.YawRate))
            drive.YawRate = 0f;

        drive.SinceShift = MathF.Min(drive.SinceShift + dt, SinceShiftCap);
        if (drive.ShiftLeft > 0f)
            drive.ShiftLeft = MathF.Max(0f, drive.ShiftLeft - dt);

        drive.Steer = input.Steer;

        var canDrive = input.EngineRunning && input.Transmission;
        ReadPedal(drive, speed, input, dt, out var throttle, out var brake);

        // Разворот на месте: рычаг без педалей — одна гусеница стоит, вторая гребёт.
        var pivot = canDrive &&
                    input.Steer != 0 &&
                    input.Pedal == 0 &&
                    !drive.ParkingBrake &&
                    input.LeftTrack &&
                    input.RightTrack &&
                    MathF.Abs(speed) <= PivotMaxSpeed;

        if (pivot)
            throttle = 0.5f;

        // Газ гасим до выбора передачи: заглохший дизель или разбитая трансмиссия не должны щёлкать передачами.
        // Без привода автомат только сбрасывает в нейтраль стоя — и вниз на накате тоже не переключает.
        if (!canDrive)
            throttle = 0f;

        if (!drive.ManualGearbox)
        {
            if (canDrive)
                SelectGear(drive, speed, throttle, brake, pivot, input);
            else if (MathF.Abs(speed) <= StandSpeed && !drive.Shifting)
                drive.Gear = 0;
        }

        drive.Throttle = drive.Shifting && drive.Gear != 0 ? 0f : throttle;
        drive.Braking = brake > 0f;

        StepSpeed(drive, ref speed, input, canDrive, pivot, brake, dt);
        StepYaw(drive, speed, input, pivot, dt);
        return StepRpm(drive, speed, input.EngineRunning, dt);
    }

    /// <summary>Шаг без хода (нет гусениц, рама разбита): дизель крутится вхолостую.</summary>
    public static void StepIdle(DutyTankDriveComponent drive, bool engineRunning, float dt)
    {
        drive.Gear = 0;
        drive.ShiftLeft = 0f;
        drive.YawRate = 0f;
        drive.Throttle = 0f;
        drive.Steer = 0;
        StepRpm(drive, 0f, engineRunning, dt);
    }

    private static void ReadPedal(
        DutyTankDriveComponent drive,
        float speed,
        in Input input,
        float dt,
        out float throttle,
        out float brake)
    {
        throttle = 0f;
        brake = 0f;

        var gas = input.Half ? drive.HalfThrottle : 1f;

        if (drive.ManualGearbox)
        {
            // В ручном режиме педали — просто газ и тормоз, направление задаёт передача.
            drive.ReverseHold = 0f;
            if (input.Pedal > 0)
                throttle = gas;
            else if (input.Pedal < 0)
                brake = 1f;

            return;
        }

        if (input.Pedal > 0)
        {
            drive.ReverseHold = 0f;
            if (speed < -StandSpeed)
                brake = 1f;
            else
                throttle = gas;

            return;
        }

        if (input.Pedal < 0)
        {
            if (speed > StandSpeed)
            {
                drive.ReverseHold = 0f;
                brake = 1f;
                return;
            }

            // Педаль «назад» сначала тормоз: задняя включится, только если её держать уже стоя.
            // Потолок — сам порог: дальше значение не нужно, а рост гонял бы сетевое поле.
            drive.ReverseHold = MathF.Min(drive.ReverseHold + dt, drive.ReverseHoldTime);
            if (drive.Gear < 0 || drive.ReverseHold >= drive.ReverseHoldTime)
                throttle = gas;
            else
                brake = 1f;

            return;
        }

        drive.ReverseHold = 0f;
    }

    private static void SelectGear(
        DutyTankDriveComponent drive,
        float speed,
        float throttle,
        float brake,
        bool pivot,
        in Input input)
    {
        if (drive.Shifting)
            return;

        var wantReverse = input.Pedal < 0 && throttle > 0f;
        if (wantReverse)
        {
            if (drive.Gear >= 0 && speed <= StandSpeed)
                Shift(drive, -1);

            return;
        }

        if (throttle > 0f && drive.Gear <= 0 && speed >= -StandSpeed)
        {
            Shift(drive, BestGear(drive, speed));
            return;
        }

        if (MathF.Abs(speed) <= StandSpeed && throttle <= 0f && !pivot)
        {
            // Стоим без газа: нейтраль. Без паузы — сцепление уже выжато.
            drive.Gear = 0;
            return;
        }

        if (drive.Gear <= 0 || drive.SinceShift < MinShiftGap)
            return;

        var rpm = LockedRpm(drive, speed, drive.Gear);
        if (throttle > 0f && rpm > drive.UpshiftRpm && drive.Gear < drive.GearSpeeds.Length)
        {
            Shift(drive, drive.Gear + 1);
            return;
        }

        if (rpm < drive.DownshiftRpm && drive.Gear > 1)
        {
            // После торможения можно оказаться на несколько ступеней ниже — не перебираем их по одной.
            var best = BestGear(drive, speed);
            Shift(drive, Math.Min(best, drive.Gear - 1));
        }
    }

    /// <summary>Низшая передача, на которой обороты ещё не выше номинала с запасом.</summary>
    public static int BestGear(DutyTankDriveComponent drive, float speed)
    {
        for (var gear = 1; gear < drive.GearSpeeds.Length; gear++)
        {
            if (LockedRpm(drive, speed, gear) < drive.UpshiftRpm * 0.9f)
                return gear;
        }

        return drive.GearSpeeds.Length;
    }

    /// <summary>Начать переключение. Нейтраль включается сразу.</summary>
    public static void Shift(DutyTankDriveComponent drive, int gear)
    {
        if (gear == drive.Gear)
            return;

        drive.Gear = gear;
        drive.SinceShift = 0f;
        drive.ShiftLeft = gear == 0 ? 0f : drive.ShiftTime;
        drive.LugTime = 0f;
    }

    /// <summary>
    /// Ручное переключение на ступень вверх/вниз. Блокировка не даёт раскрутить дизель и включить заднюю на ходу.
    /// </summary>
    public static bool TryManualShift(DutyTankDriveComponent drive, float speed, int delta)
    {
        if (!drive.ManualGearbox || drive.Shifting)
            return false;

        var gear = Math.Clamp(drive.Gear + delta, -1, drive.GearSpeeds.Length);
        if (gear == drive.Gear)
            return false;

        if (gear < 0 && speed > StandSpeed * 4f)
            return false;

        if (gear > 0 && speed < -StandSpeed * 4f)
            return false;

        if (gear > 0 && LockedRpm(drive, speed, gear) > OverspeedRpm)
            return false;

        Shift(drive, gear);
        return true;
    }

    public static float GearTopSpeed(DutyTankDriveComponent drive, int gear)
    {
        if (gear == 0)
            return 0f;

        // Пустой список передач или NaN в прототипе — «передачи нет», а не индекс -1 и деление на мусор.
        if (gear > 0 && drive.GearSpeeds.Length == 0)
            return 0f;

        var top = gear < 0
            ? drive.ReverseSpeed
            : drive.GearSpeeds[Math.Min(gear, drive.GearSpeeds.Length) - 1];

        return float.IsFinite(top) ? top : 0f;
    }

    /// <summary>Обороты, которые навязывает дизелю движение на этой передаче.</summary>
    public static float LockedRpm(DutyTankDriveComponent drive, float speed, int gear)
    {
        var top = GearTopSpeed(drive, gear);
        return top <= 0f ? 0f : MathF.Abs(speed) / top * drive.RatedRpm;
    }

    /// <summary>Моментная характеристика: пик около 1300, регулятор рубит подачу за номиналом.</summary>
    public static float TorqueFactor(DutyTankDriveComponent drive, float rpm)
    {
        const float peak = 1300f;
        if (rpm >= drive.MaxRpm)
            return 0f;

        if (rpm <= peak)
        {
            // Знаменатели не меньше 1 об/мин: при настройке «порог = пик» вместо NaN получаем ступеньку.
            var low = Math.Clamp((rpm - drive.StallRpm) / MathF.Max(1f, peak - drive.StallRpm), 0f, 1f);
            return 0.7f + 0.3f * low;
        }

        if (rpm <= drive.RatedRpm)
            return 1f - 0.15f * (rpm - peak) / MathF.Max(1f, drive.RatedRpm - peak);

        return 0.85f * (drive.MaxRpm - rpm) / MathF.Max(1f, drive.MaxRpm - drive.RatedRpm);
    }

    private const float CoastStopSpeed = 1f;
    private const float CoastStopDrag = 0.3f;

    private static void StepSpeed(
        DutyTankDriveComponent drive,
        ref float speed,
        in Input input,
        bool canDrive,
        bool pivot,
        float brake,
        float dt)
    {
        var oneTrack = input.LeftTrack != input.RightTrack;
        var noTracks = !input.LeftTrack && !input.RightTrack;
        var accel = 0f;
        // Квадратичное сопротивление грунта невелико: на 7-й передаче танк должен выходить на ~60 км/ч
        var drag = drive.RollingResistance + 0.015f * MathF.Abs(speed);

        if (canDrive && drive.Gear != 0 && !drive.Shifting && !noTracks)
        {
            var sign = drive.Gear < 0 ? -1f : 1f;
            var top = GearTopSpeed(drive, drive.Gear);
            var locked = LockedRpm(drive, speed, drive.Gear);

            if (drive.Throttle > 0f)
            {
                // На малом ходу фрикцион проскальзывает и держит дизель не ниже рабочих оборотов.
                var loadRpm = MathF.Max(locked, MathF.Min(drive.IdleRpm + 300f, 1100f));
                var slipAllowed = !drive.ManualGearbox || drive.Gear <= 2;
                var torque = TorqueFactor(drive, slipAllowed ? loadRpm : locked);
                accel = top > 0f
                    ? sign * drive.Throttle * MathF.Min(drive.AccelCap, drive.PowerScale / top) * torque * input.Power
                    : 0f;
            }
            else if (locked > drive.IdleRpm)
            {
                drag += drive.EngineBrake;
            }

            // Перекрут сверх регулятора (накат под гору, переход вниз) дизель тормозит сам.
            if (locked > drive.MaxRpm)
                drag += drive.EngineBrake * 2f;
        }

        // На малом ходу без газа гусеницы и катки быстро гасят накат: 46 т не катятся по грунту, как по рельсам.
        if (input.Pedal == 0 && drive.Throttle <= 0f && MathF.Abs(speed) < CoastStopSpeed)
            drag += CoastStopDrag;

        if (input.Steer != 0 && !pivot)
            drag += 0.3f * MathF.Min(1f, MathF.Abs(speed));

        if (brake > 0f)
            drag += drive.ServiceBrake * brake;

        if (drive.ParkingBrake)
            drag += drive.ParkingBrakeForce;

        if (noTracks)
            drag += 3f;

        speed += accel * dt;
        if (!float.IsFinite(speed))
            speed = 0f;

        var pivotSpeed = drive.PivotYaw * drive.PivotRadius * Math.Clamp(input.Power, 0.4f, 1f);
        if (pivot && MathF.Abs(speed) > pivotSpeed)
            speed = MathF.Sign(speed) * MathF.Max(pivotSpeed, MathF.Abs(speed) - dt);

        // Сопротивление гасит ход, но не разворачивает его.
        var loss = drag * dt;
        speed = MathF.Abs(speed) <= loss && accel == 0f
            ? 0f
            : speed - MathF.Sign(speed) * MathF.Min(loss, MathF.Abs(speed));

        if (oneTrack)
            speed = Math.Clamp(speed, -0.5f, 0.5f);
    }

    private static void StepYaw(DutyTankDriveComponent drive, float speed, in Input input, bool pivot, float dt)
    {
        var target = 0f;
        var abs = MathF.Abs(speed);
        var direction = speed < 0f ? -1f : 1f;

        if (input.LeftTrack != input.RightTrack)
        {
            // Без одной гусеницы танк тянет в её сторону, рычаги уже не помогают.
            target = (input.LeftTrack ? -1f : 1f) * direction * 0.5f * MathF.Min(1f, abs / 0.5f);
        }
        else if (input.LeftTrack && input.Steer != 0 && abs > 0.01f)
        {
            float radius;
            if (pivot)
            {
                radius = drive.PivotRadius;
            }
            else
            {
                var gear = drive.Gear < 0 ? 1 : drive.Gear > 0 ? drive.Gear : BestGear(drive, abs);
                // Пустой список радиусов — крутимся как на месте, а не падаем на индексе -1.
                radius = drive.GearRadii.Length == 0
                    ? drive.PivotRadius
                    : drive.GearRadii[Math.Clamp(gear, 1, drive.GearRadii.Length) - 1];
            }

            if (radius > 0f && float.IsFinite(radius))
                target = input.Steer * direction * abs / radius;
        }

        var change = drive.YawAcceleration * dt;
        drive.YawRate += Math.Clamp(target - drive.YawRate, -change, change);

        if (abs <= 0.001f && target == 0f)
            drive.YawRate = 0f;
    }

    private static bool StepRpm(DutyTankDriveComponent drive, float speed, bool running, float dt)
    {
        if (!running)
        {
            drive.Rpm = MathF.Max(0f, drive.Rpm - SpinDownRate * dt);
            drive.LugTime = 0f;
            return false;
        }

        var locked = LockedRpm(drive, speed, drive.Gear);
        float target;
        if (drive.Gear == 0 || drive.Shifting)
        {
            target = drive.Gear == 0
                ? drive.IdleRpm + drive.Throttle * (drive.RatedRpm - drive.IdleRpm)
                : MathF.Max(drive.IdleRpm, locked);
        }
        else
        {
            var floor = drive.Throttle > 0f ? drive.IdleRpm + 300f * drive.Throttle : drive.IdleRpm;
            target = Math.Clamp(MathF.Max(floor, locked), drive.IdleRpm, drive.MaxRpm + 250f);
        }

        var lugging = drive.ManualGearbox &&
                      drive.Gear >= 3 &&
                      !drive.Shifting &&
                      drive.Throttle > 0f &&
                      locked < drive.StallRpm;
        if (lugging)
        {
            target = drive.StallRpm;
            drive.LugTime += dt;
        }
        else
        {
            drive.LugTime = 0f;
        }

        var change = RpmRate * dt;
        drive.Rpm += Math.Clamp(target - drive.Rpm, -change, change);

        if (drive.LugTime < StallDelay)
            return false;

        drive.LugTime = 0f;
        return true;
    }
}
