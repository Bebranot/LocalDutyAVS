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
    public void RotatedBoxes()
    {
        var hull = new Box2(-1.1f, -1.7f, 1.1f, 1.7f);
        var wall = new Box2(-0.5f, -0.5f, 0.5f, 0.5f);
        var hullTx = new Transform(Vector2.Zero, (float) Angle.FromDegrees(45).Theta);

        // Вдоль борта (диагональ) корпус не достаёт, вдоль носа — достаёт.
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(-1.8f, -1.8f), 0f)), Is.Not
            .EqualTo(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(1.45f, -1.45f), 0f))));
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(3f, 3f), 0f)), Is.False);
        Assert.That(GridVehicleMoverSystem.DutyBoxesOverlap(hull, hullTx, wall, new Transform(new Vector2(0f, 0f), 0f)), Is.True);
    }
}
