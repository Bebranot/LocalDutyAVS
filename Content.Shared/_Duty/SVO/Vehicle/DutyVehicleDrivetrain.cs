// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

namespace Content.Shared._Duty.SVO.Vehicle;

/// <summary>
/// Детерминированная математика колёсного хода: педали + руль → угол колёс, передача, обороты, скорость, курс.
/// Одинакова на клиенте и сервере для плавного предикта.
/// </summary>
public static class DutyVehicleDrivetrain
{
    public const float StandSpeed = 0.05f;

    private const float RpmRate = 3800f;
    private const float SpinDownRate = 1800f;
    private const float MinShiftGap = 0.65f;
    private const float StallDelay = 1.1f;
    private const float OverspeedRpm = 3800f;
    private const float SinceShiftCap = 10f;
    private const float CoastStopSpeed = 0.6f;
    private const float CoastStopDrag = 0.25f;

    public readonly record struct Input(
        int Pedal,
        int Steer,
        bool Half,
        bool EngineRunning,
        float Power,
        bool HasWheels = true);

    /// <summary>Шаг симуляции. Возвращает true, если двигатель заглох под нагрузкой.</summary>
    public static bool Step(DutyVehicleDriveComponent drive, ref float speed, in Input input, float dt)
    {
        if (!float.IsFinite(speed))
            speed = 0f;

        if (!float.IsFinite(drive.SteerAngle))
            drive.SteerAngle = 0f;

        if (!float.IsFinite(drive.YawRate))
            drive.YawRate = 0f;

        drive.SinceShift = MathF.Min(drive.SinceShift + dt, SinceShiftCap);
        if (drive.ShiftLeft > 0f)
            drive.ShiftLeft = MathF.Max(0f, drive.ShiftLeft - dt);

        drive.Steer = input.Steer;
        StepSteerAngle(drive, input.Steer, dt);

        var canDrive = input.EngineRunning && input.HasWheels;
        ReadPedal(drive, speed, input, dt, out var throttle, out var brake);

        if (!canDrive)
            throttle = 0f;

        if (!drive.ManualGearbox)
        {
            if (canDrive)
                SelectGear(drive, speed, throttle, input);
            else if (MathF.Abs(speed) <= StandSpeed && !drive.Shifting)
                drive.Gear = 0;
        }

        drive.Throttle = drive.Shifting && drive.Gear != 0 ? 0f : throttle;
        drive.Braking = brake > 0f;

        StepSpeed(drive, ref speed, input, canDrive, brake, dt);
        StepYaw(drive, speed);
        return StepRpm(drive, speed, input.EngineRunning, dt);
    }

    public static void StepIdle(DutyVehicleDriveComponent drive, bool engineRunning, float dt)
    {
        drive.Gear = 0;
        drive.ShiftLeft = 0f;
        drive.YawRate = 0f;
        drive.Throttle = 0f;
        drive.Steer = 0;
        StepSteerAngle(drive, 0, dt);
        StepRpm(drive, 0f, engineRunning, dt);
    }

    private static void StepSteerAngle(DutyVehicleDriveComponent drive, int steer, float dt)
    {
        var max = MathF.Max(0.1f, drive.MaxSteerAngle);
        if (steer != 0)
        {
            var target = steer * max;
            var delta = drive.SteerRate * dt;
            drive.SteerAngle += Math.Clamp(target - drive.SteerAngle, -delta, delta);
        }
        else
        {
            var ret = drive.SteerReturnRate * dt;
            drive.SteerAngle = MathF.Abs(drive.SteerAngle) <= ret
                ? 0f
                : drive.SteerAngle - MathF.Sign(drive.SteerAngle) * ret;
        }
    }

    private static void ReadPedal(
        DutyVehicleDriveComponent drive,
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
        DutyVehicleDriveComponent drive,
        float speed,
        float throttle,
        in Input input)
    {
        if (drive.Shifting)
            return;

        if (input.Pedal < 0 && throttle > 0f)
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

        if (MathF.Abs(speed) <= StandSpeed && throttle <= 0f)
        {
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
            var best = BestGear(drive, speed);
            Shift(drive, Math.Min(best, drive.Gear - 1));
        }
    }

    public static int BestGear(DutyVehicleDriveComponent drive, float speed)
    {
        for (var gear = 1; gear < drive.GearSpeeds.Length; gear++)
        {
            if (LockedRpm(drive, speed, gear) < drive.UpshiftRpm * 0.88f)
                return gear;
        }

        return Math.Max(1, drive.GearSpeeds.Length);
    }

    public static void Shift(DutyVehicleDriveComponent drive, int gear)
    {
        if (gear == drive.Gear)
            return;

        drive.Gear = gear;
        drive.SinceShift = 0f;
        drive.ShiftLeft = gear == 0 ? 0f : drive.ShiftTime;
        drive.LugTime = 0f;
    }

    public static bool TryManualShift(DutyVehicleDriveComponent drive, float speed, int delta)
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

    public static float GearTopSpeed(DutyVehicleDriveComponent drive, int gear)
    {
        if (gear == 0)
            return 0f;

        if (gear > 0 && drive.GearSpeeds.Length == 0)
            return 0f;

        var top = gear < 0
            ? drive.ReverseSpeed
            : drive.GearSpeeds[Math.Min(gear, drive.GearSpeeds.Length) - 1];

        return float.IsFinite(top) ? top : 0f;
    }

    public static float LockedRpm(DutyVehicleDriveComponent drive, float speed, int gear)
    {
        var top = GearTopSpeed(drive, gear);
        return top <= 0f ? 0f : MathF.Abs(speed) / top * drive.RatedRpm;
    }

    public static float TorqueFactor(DutyVehicleDriveComponent drive, float rpm)
    {
        var peak = drive.RatedRpm * 0.68f;
        if (rpm >= drive.MaxRpm)
            return 0f;

        if (rpm <= peak)
        {
            var low = Math.Clamp((rpm - drive.StallRpm) / MathF.Max(1f, peak - drive.StallRpm), 0f, 1f);
            return 0.65f + 0.35f * low;
        }

        if (rpm <= drive.RatedRpm)
            return 1f - 0.12f * (rpm - peak) / MathF.Max(1f, drive.RatedRpm - peak);

        return 0.88f * (drive.MaxRpm - rpm) / MathF.Max(1f, drive.MaxRpm - drive.RatedRpm);
    }

    private static void StepSpeed(
        DutyVehicleDriveComponent drive,
        ref float speed,
        in Input input,
        bool canDrive,
        float brake,
        float dt)
    {
        var accel = 0f;
        var drag = drive.RollingResistance + 0.025f * MathF.Abs(speed) * MathF.Abs(speed) * 0.15f;

        if (canDrive && drive.Gear != 0 && !drive.Shifting)
        {
            var sign = drive.Gear < 0 ? -1f : 1f;
            var top = GearTopSpeed(drive, drive.Gear);
            var locked = LockedRpm(drive, speed, drive.Gear);

            if (drive.Throttle > 0f)
            {
                var loadRpm = MathF.Max(locked, drive.IdleRpm + 500f);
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

            if (locked > drive.MaxRpm)
                drag += drive.EngineBrake * 2f;
        }

        // Накат на малой скорости плавно останавливает машину.
        if (input.Pedal == 0 && drive.Throttle <= 0f && MathF.Abs(speed) < CoastStopSpeed)
            drag += CoastStopDrag;

        // Поворот слегка притормаживает за счёт сопротивления шин.
        if (MathF.Abs(drive.SteerAngle) > 0.05f)
            drag += 0.35f * MathF.Abs(MathF.Sin(drive.SteerAngle)) * MathF.Min(1f, MathF.Abs(speed));

        if (brake > 0f)
            drag += drive.ServiceBrake * brake;

        if (drive.ParkingBrake)
            drag += drive.ParkingBrakeForce;

        if (!input.HasWheels)
            drag += 4f;

        speed += accel * dt;
        if (!float.IsFinite(speed))
            speed = 0f;

        var loss = drag * dt;
        speed = MathF.Abs(speed) <= loss && accel == 0f
            ? 0f
            : speed - MathF.Sign(speed) * MathF.Min(loss, MathF.Abs(speed));
    }

    private static void StepYaw(DutyVehicleDriveComponent drive, float speed)
    {
        // Автомобильная кинематика: нет движения — нет поворота; задний ход крутит в обратную сторону.
        if (MathF.Abs(speed) <= 0.02f || MathF.Abs(drive.SteerAngle) <= 0.005f || drive.Wheelbase <= 0.1f)
        {
            drive.YawRate = 0f;
            return;
        }

        // Лёгкое уменьшение максимальной поворачиваемости на высокой скорости для устойчивости.
        var highSpeedDamp = 1f / (1f + MathF.Abs(speed) * 0.06f);
        drive.YawRate = speed * MathF.Tan(drive.SteerAngle) / drive.Wheelbase * highSpeedDamp;
    }

    private static bool StepRpm(DutyVehicleDriveComponent drive, float speed, bool running, float dt)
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
            var floor = drive.Throttle > 0f ? drive.IdleRpm + 400f * drive.Throttle : drive.IdleRpm;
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
