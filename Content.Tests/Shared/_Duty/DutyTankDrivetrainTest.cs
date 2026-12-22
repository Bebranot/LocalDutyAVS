// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._RMC14.Vehicle;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.Tests.Shared._Duty;

[TestFixture, Parallelizable]
public sealed class DutyTankDrivetrainTest
{
    private const float Dt = 1f / 60f;

    private static DutyTankDriveComponent NewDrive()
    {
        return new DutyTankDriveComponent { ParkingBrake = false, Rpm = 800f };
    }

    private static DutyTankDrivetrain.Input In(int pedal, int steer = 0, bool running = true, float power = 1f, bool half = false)
    {
        return new DutyTankDrivetrain.Input(pedal, steer, half, running, power);
    }

    /// <summary>Шагает целым числом шагов: накопление float в цикле дало бы лишний шаг на 30 Гц.</summary>
    private static void RunSteps(DutyTankDriveComponent drive, ref float speed, DutyTankDrivetrain.Input input, float seconds, float dt)
    {
        var steps = (int) MathF.Round(seconds / dt);
        for (var i = 0; i < steps; i++)
        {
            DutyTankDrivetrain.Step(drive, ref speed, input, dt);
        }
    }

    private static bool Run(DutyTankDriveComponent drive, ref float speed, DutyTankDrivetrain.Input input, float seconds)
    {
        var stalled = false;
        for (var t = 0f; t < seconds; t += Dt)
        {
            stalled |= DutyTankDrivetrain.Step(drive, ref speed, input, Dt);
        }

        return stalled;
    }

    [Test]
    public void AcceleratesThroughGears()
    {
        var drive = NewDrive();
        var speed = 0f;
        Run(drive, ref speed, In(1), 8f);
        var kmh = speed * DutyTankDriveComponent.KmhPerTile;
        Assert.That(kmh, Is.InRange(22f, 42f), $"0–32 км/ч за ~8 с, вышло {kmh}");

        Run(drive, ref speed, In(1), 60f);
        Assert.That(speed * DutyTankDriveComponent.KmhPerTile, Is.InRange(50f, 68f), $"максималка, передача {drive.Gear}, {drive.Rpm} об/мин");
        Assert.That(drive.Rpm, Is.LessThanOrEqualTo(drive.MaxRpm + 1f));
    }

    [Test]
    public void ColdOrWeakEngineNeverStuckHunting()
    {
        var drive = NewDrive();
        var speed = 0f;
        Run(drive, ref speed, In(1, power: 0.4f), 60f);
        Assert.That(speed, Is.GreaterThan(0.8f));
    }

    [Test]
    public void BrakesThenReverses()
    {
        var drive = NewDrive();
        var speed = 0f;
        Run(drive, ref speed, In(1), 8f);
        Run(drive, ref speed, In(-1), 3f);
        Run(drive, ref speed, In(-1), 4f);
        Assert.That(drive.Gear, Is.EqualTo(-1));
        Assert.That(speed, Is.InRange(-0.55f, -0.4f));
        Run(drive, ref speed, In(1), 2f);
        Assert.That(speed, Is.GreaterThan(0f));
    }

    [Test]
    public void CoastsToStopWithoutEngine()
    {
        var drive = NewDrive();
        var speed = 3f;
        Run(drive, ref speed, In(1, running: false), 40f);
        Assert.That(speed, Is.Zero);
        Assert.That(drive.Rpm, Is.Zero);
    }

    [Test]
    public void PivotsAroundTrack()
    {
        var drive = NewDrive();
        var speed = 0f;
        Run(drive, ref speed, In(0, 1), 3f);
        Assert.That(drive.YawRate, Is.InRange(0.3f, 0.6f));
        Assert.That(speed / drive.YawRate, Is.EqualTo(drive.PivotRadius).Within(0.1f));

        Run(drive, ref speed, In(0), 4f);
        Assert.That(speed, Is.Zero);
        Assert.That(drive.YawRate, Is.Zero);
    }

    [Test]
    public void ManualHighGearStalls()
    {
        var drive = NewDrive();
        drive.ManualGearbox = true;
        drive.Gear = 5;
        var speed = 0f;
        Assert.That(Run(drive, ref speed, In(1), 4f), Is.True, "Пятая с места должна глушить.");

        drive.Gear = 1;
        speed = 0f;
        Assert.That(Run(drive, ref speed, In(1), 4f), Is.False, "Первая с места не глушит.");
    }

    [Test]
    public void ManualInterlocks()
    {
        var drive = NewDrive();
        drive.ManualGearbox = true;
        drive.Gear = 5;
        Assert.That(DutyTankDrivetrain.TryManualShift(drive, 4.4f, -1), Is.False, "Перекрут.");
        drive.Gear = 0;
        Assert.That(DutyTankDrivetrain.TryManualShift(drive, 2f, -1), Is.False, "Задняя на ходу.");
        Assert.That(DutyTankDrivetrain.TryManualShift(drive, 0f, 1), Is.True);
    }

    [Test]
    public void ParkingBrakeHoldsUnderThrottle()
    {
        var drive = NewDrive();
        drive.ParkingBrake = true;
        var speed = 0f;
        Run(drive, ref speed, In(1), 3f);
        Assert.That(speed, Is.Zero, "Стояночный тормоз держит танк на месте.");
        Assert.That(drive.Gear, Is.GreaterThan(0), "Передача включена — двигатель под нагрузкой.");
        Assert.That(drive.Throttle, Is.GreaterThan(0f));
        Assert.That(drive.Rpm, Is.GreaterThan(drive.IdleRpm + 200f), "Обороты выше холостых — дизель тянет против тормоза.");
    }

    [Test]
    public void OneTrackPullsTowardBrokenSide()
    {
        // Левая гусеница разбита: тянет влево (против часовой, плюс), скорость ограничена.
        var drive = NewDrive();
        var speed = 0f;
        RunSteps(drive, ref speed, new DutyTankDrivetrain.Input(1, 0, false, true, 1f, LeftTrack: false), 4f, Dt);
        Assert.That(speed, Is.EqualTo(0.5f).Within(0.01f));
        Assert.That(drive.YawRate, Is.EqualTo(0.5f).Within(0.05f));

        // Правая разбита — зеркально.
        drive = NewDrive();
        speed = 0f;
        RunSteps(drive, ref speed, new DutyTankDrivetrain.Input(1, 0, false, true, 1f, RightTrack: false), 4f, Dt);
        Assert.That(speed, Is.EqualTo(0.5f).Within(0.01f));
        Assert.That(drive.YawRate, Is.EqualTo(-0.5f).Within(0.05f));
    }

    [Test]
    public void StepIdleResetsDriveAndSpinsDown()
    {
        var drive = NewDrive();
        drive.Gear = 3;
        drive.YawRate = 0.4f;
        drive.Throttle = 1f;
        drive.Steer = 1;
        drive.Rpm = 1800f;

        for (var i = 0; i < 120; i++)
        {
            DutyTankDrivetrain.StepIdle(drive, true, Dt);
        }

        Assert.That(drive.Gear, Is.Zero);
        Assert.That(drive.YawRate, Is.Zero);
        Assert.That(drive.Throttle, Is.Zero);
        Assert.That(drive.Steer, Is.Zero);
        Assert.That(drive.Rpm, Is.EqualTo(drive.IdleRpm).Within(1f), "Заведённый дизель держит холостые.");

        for (var i = 0; i < 120; i++)
        {
            DutyTankDrivetrain.StepIdle(drive, false, Dt);
        }

        Assert.That(drive.Rpm, Is.Zero, "Заглушённый дизель останавливается.");
    }

    [Test]
    public void NoGearShiftWhenCannotDrive()
    {
        // Заглох двигатель: педаль газа не должна включать передачу.
        var drive = NewDrive();
        var speed = 0f;
        RunSteps(drive, ref speed, In(1, running: false), 1f, Dt);
        Assert.That(drive.Gear, Is.Zero);
        Assert.That(drive.Throttle, Is.Zero);
        Assert.That(speed, Is.Zero);

        // Двигатель цел, трансмиссия разбита — то же.
        drive = NewDrive();
        speed = 0f;
        RunSteps(drive, ref speed, new DutyTankDrivetrain.Input(1, 0, false, true, 1f, Transmission: false), 1f, Dt);
        Assert.That(drive.Gear, Is.Zero);
        Assert.That(drive.Throttle, Is.Zero);
        Assert.That(speed, Is.Zero);

        // Заглох на ходу: на накате автомат не перебирает передачи вниз.
        drive = NewDrive();
        drive.Gear = 5;
        speed = 3f;
        RunSteps(drive, ref speed, In(0, running: false), 2f, Dt);
        Assert.That(speed, Is.GreaterThan(DutyTankDrivetrain.StandSpeed));
        Assert.That(drive.Gear, Is.EqualTo(5));
    }

    [Test]
    public void StepRateIndependent()
    {
        // Мехвод с 30 FPS и сервер на 60 Гц должны разгоняться примерно одинаково.
        var drive60 = NewDrive();
        var speed60 = 0f;
        RunSteps(drive60, ref speed60, In(1), 2f, 1f / 60f);

        var drive30 = NewDrive();
        var speed30 = 0f;
        RunSteps(drive30, ref speed30, In(1), 2f, 1f / 30f);

        Assert.That(speed60, Is.GreaterThan(0.5f));
        Assert.That(speed30, Is.EqualTo(speed60).Within(0.12f), $"60 Гц: {speed60}, 30 Гц: {speed30}");
    }

    [Test]
    public void EmptyGearTablesDoNotThrow()
    {
        var drive = NewDrive();
        drive.GearSpeeds = Array.Empty<float>();
        drive.GearRadii = Array.Empty<float>();
        var speed = 1f;
        Assert.DoesNotThrow(() => RunSteps(drive, ref speed, In(1, 1), 1f, Dt));
        Assert.That(float.IsFinite(speed), Is.True);
        Assert.That(float.IsFinite(drive.YawRate), Is.True);

        drive = NewDrive();
        speed = float.NaN;
        Assert.DoesNotThrow(() => RunSteps(drive, ref speed, In(1), 0.5f, Dt));
        Assert.That(float.IsFinite(speed), Is.True);
    }

    [Test]
    public void RotatedBoxes()
    {
        var hull = new Box2(-1.1f, -1.7f, 1.1f, 1.7f);
        var wall = new Box2(-0.5f, -0.5f, 0.5f, 0.5f);
        var hullTx = new Transform(Vector2.Zero, (float) Angle.FromDegrees(45).Theta);

        // Поперёк корпуса (вдоль его ширины, по диагонали) стена в 2.55 от центра — дальше, чем 1.1 + 0.71: не достаёт.
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(-1.8f, -1.8f), 0f)), Is.False);
        // Вдоль длины корпуса стена в 2.05 — ближе, чем 1.7 + 0.71: достаёт, хотя описанная рамка у обеих одинаково далеко.
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(1.45f, -1.45f), 0f)), Is.True);
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(3f, 3f), 0f)), Is.False);
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(0f, 0f), 0f)), Is.True);
    }
}
