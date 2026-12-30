// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared._Duty.SVO.Vehicle;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map.Components;

namespace Content.Shared._RMC14.Vehicle;

// _Duty: колёсный ход для транспорта СВО. Использует общие DutySetHeading / DutyTrySlide / DutyTryNudgedTurn
// и систему столкновений RMCVehicle, но с автомобильной кинематикой (DutyVehicleDrivetrain).
public sealed partial class GridVehicleMoverSystem
{
    private const float DutyVehicleCrashMinSpeed = 1.6f;
    private const float DutyVehicleBlockedTurnSpeed = 0.35f;
    private const float DutyVehicleRpmNetStep = 15f;
    private const float DutyVehicleSteerNetStep = 0.02f;

    private readonly record struct DutyVehicleDriveNetState(
        int Gear,
        bool ManualGearbox,
        bool ParkingBrake,
        float YawRate,
        float Throttle,
        bool Braking,
        int Steer,
        float ShiftLeft,
        float SinceShift,
        float ReverseHold,
        float LugTime);

    private static DutyVehicleDriveNetState OfVehicle(DutyVehicleDriveComponent d) => new(
        d.Gear,
        d.ManualGearbox,
        d.ParkingBrake,
        d.YawRate,
        d.Throttle,
        d.Braking,
        d.Steer,
        d.ShiftLeft,
        d.SinceShift,
        d.ReverseHold,
        d.LugTime);

    private void DutyDirtyVehicleDriveIfChanged(
        EntityUid uid,
        DutyVehicleDriveComponent drive,
        in DutyVehicleDriveNetState before,
        float rpmBefore,
        float steerBefore)
    {
        var dirty = !OfVehicle(drive).Equals(before);
        if (!dirty && MathF.Abs(drive.SteerAngle - steerBefore) >= (_net.IsClient ? 0.0001f : DutyVehicleSteerNetStep))
            dirty = true;

        if (!dirty && drive.Rpm != rpmBefore)
        {
            if (_net.IsClient)
            {
                dirty = true;
            }
            else
            {
                var delta = MathF.Abs(drive.Rpm - drive.NetRpm);
                dirty = delta >= DutyVehicleRpmNetStep || (delta > 0f && drive.Rpm == 0f);
            }
        }

        if (!dirty && !_net.IsClient && drive.Rpm == rpmBefore && drive.Rpm != drive.NetRpm)
            dirty = true;

        if (!dirty)
            return;

        drive.NetRpm = drive.Rpm;
        Dirty(uid, drive);
    }

    private bool DutyUpdateVehicleDrive(
        EntityUid uid,
        DutyVehicleDriveComponent drive,
        GridVehicleMoverComponent mover,
        VehicleComponent vehicle,
        EntityUid grid,
        MapGridComponent gridComp,
        float frameTime)
    {
        var input = DutyReadVehicleInput(uid, mover, vehicle);
        var netBefore = OfVehicle(drive);
        var rpmBefore = drive.Rpm;
        var steerBefore = drive.SteerAngle;
        var stalled = DutyVehicleDrivetrain.Step(drive, ref mover.CurrentSpeed, input, frameTime);
        DutyDirtyVehicleDriveIfChanged(uid, drive, netBefore, rpmBefore, steerBefore);

        if (stalled && _net.IsServer)
        {
            var ev = new DutyVehicleStalledEvent();
            RaiseLocalEvent(uid, ref ev);
        }

        var heading = Transform(uid).LocalRotation;
        mover.CurrentDirection = heading.GetCardinalDir().ToIntVec();

        var travel = mover.CurrentSpeed * frameTime;
        var turn = drive.YawRate * frameTime;
        if (MathF.Abs(travel) <= MinMoveDistance && MathF.Abs(turn) <= 0.00001f)
            return false;

        var start = mover.Position;
        var speedBefore = mover.CurrentSpeed;
        var newHeading = (heading + new Angle(turn)).Reduced();

        // Сдвиг вдоль среднего курса за шаг — траектория поворота ровная.
        var moveDir = (heading + new Angle(turn * 0.5f)).ToWorldVec();
        var target = start + moveDir * travel;

        if (CanOccupyTransform(uid, mover, grid, target, newHeading, Clearance, applyEffects: true))
        {
            mover.Position = target;
            DutySetHeading(uid, newHeading);
            return true;
        }

        var moved = false;
        var blocked = true;
        if (MathF.Abs(travel) > MinMoveDistance)
        {
            if (CanOccupyTransform(uid, mover, grid, target, heading, Clearance, applyEffects: false))
            {
                mover.Position = target;
                moved = true;
                blocked = false;
                drive.YawRate = 0f;
            }
            else
            {
                moved = DutyTrySlide(uid, mover, grid, start, target - start, heading);
                if (moved)
                    mover.CurrentSpeed *= MathF.Pow(DutySlideFactor, frameTime * 4f);
            }
        }

        var turned = false;
        if (blocked && MathF.Abs(turn) > 0.00001f)
        {
            if (CanOccupyTransform(uid, mover, grid, mover.Position, newHeading, Clearance, applyEffects: false))
            {
                DutySetHeading(uid, newHeading);
                turned = true;
            }
            else if (DutyTryNudgedTurn(uid, mover, grid, newHeading))
            {
                turned = true;
            }
            else
            {
                drive.YawRate = 0f;
            }
        }

        if (moved || !blocked)
            return moved || turned;

        var crashed = MathF.Abs(speedBefore) >= DutyVehicleCrashMinSpeed;
        if (!turned || crashed)
            mover.CurrentSpeed = 0f;
        else
            mover.CurrentSpeed = Math.Clamp(mover.CurrentSpeed, -DutyVehicleBlockedTurnSpeed, DutyVehicleBlockedTurnSpeed);

        if (crashed)
            DutyVehicleCrash(uid, drive, grid, speedBefore, moveDir);

        return turned;
    }

    private void DutyVehicleCrash(EntityUid uid, DutyVehicleDriveComponent drive, EntityUid grid, float speedBefore, Vector2 moveDir)
    {
        var maxRef = DutyVehicleDrivetrain.GearTopSpeed(drive, drive.GearSpeeds.Length);
        _rmcVehicles.DoInteriorCrashEffect(uid, speedBefore, maxRef > 0f ? maxRef : 6f);
        if (!_net.IsServer)
            return;

        var gridRot = _transform.GetWorldRotation(grid);
        var crash = new DutyVehicleCrashedEvent(speedBefore, gridRot.RotateVec(moveDir) * MathF.Sign(speedBefore));
        RaiseLocalEvent(uid, ref crash);
    }

    private void DutyIdleVehicleDrive(EntityUid uid, float frameTime)
    {
        if (!TryComp(uid, out DutyVehicleDriveComponent? drive))
            return;

        var running = !TryComp(uid, out DutyVehicleEngineComponent? engine) || engine.EngineRunning;
        if (!running && drive.Rpm <= 0f && drive.Gear == 0 && MathF.Abs(drive.SteerAngle) <= 0.001f)
            return;

        var netBefore = OfVehicle(drive);
        var rpmBefore = drive.Rpm;
        var steerBefore = drive.SteerAngle;
        DutyVehicleDrivetrain.StepIdle(drive, running, frameTime);
        DutyDirtyVehicleDriveIfChanged(uid, drive, netBefore, rpmBefore, steerBefore);
    }

    private DutyVehicleDrivetrain.Input DutyReadVehicleInput(EntityUid uid, GridVehicleMoverComponent mover, VehicleComponent vehicle)
    {
        var pedal = 0;
        var steer = 0;
        var half = false;

        if (vehicle.Operator is { } op && TryComp(op, out InputMoverComponent? input))
        {
            var buttons = input.HeldMoveButtons;
            pedal = ((buttons & MoveButtons.Up) != 0 ? 1 : 0) - ((buttons & MoveButtons.Down) != 0 ? 1 : 0);
            steer = ((buttons & MoveButtons.Left) != 0 ? 1 : 0) - ((buttons & MoveButtons.Right) != 0 ? 1 : 0);
            half = (buttons & MoveButtons.Walk) != 0;
        }

        var running = true;
        var power = GetAccelerationModifier(uid) * GetSmashSlowdownMultiplier(mover);
        if (TryComp(uid, out DutyVehicleEngineComponent? engine))
        {
            running = engine.EngineRunning;
            power *= engine.PowerFactor;
        }

        if (TryComp(uid, out VehicleOverchargeComponent? overcharge) && _timing.CurTime < overcharge.ActiveUntil)
            power *= overcharge.SpeedMultiplier;

        // Проверка наличия/целостности колёс выполняется в VehicleWheelSystem.OnVehicleCanRun перед этим шагом.
        return new DutyVehicleDrivetrain.Input(pedal, steer, half, running, power, HasWheels: true);
    }
}
