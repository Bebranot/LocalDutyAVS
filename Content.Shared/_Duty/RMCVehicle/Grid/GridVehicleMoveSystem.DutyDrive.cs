// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.Shared._RMC14.Vehicle;

// _Duty: гусеничный ход Т-90. Сеточная езда RMC (четыре стороны, мгновенный поворот) заменяется, когда на технике есть
// DutyTankDriveComponent; столкновения, снос стен и толкание техники остаются общими.
public sealed partial class GridVehicleMoverSystem
{
    [Dependency] private DutyTankModulesSystem _dutyModules = default!;

    /// <summary>Доля скорости при скольжении вдоль препятствия.</summary>
    private const float DutySlideFactor = 0.5f;

    /// <summary>Медленнее этого упор в стену — не удар.</summary>
    private const float DutyCrashMinSpeed = 1.2f;

    /// <summary>
    /// Потолок скорости, когда ход вперёд упёрся, а поворот проходит: гусеницы ещё гребут для разворота,
    /// но разогнаться до удара о ту же стену нельзя.
    /// </summary>
    private const float DutyBlockedTurnSpeed = 0.45f;

    /// <summary>
    /// Шаг квантования оборотов для сети: тахометр и звук не замечают 10 об/мин, а шлём меньше состояний.
    /// </summary>
    private const float DutyRpmNetStep = 10f;

    /// <summary>Сетевое состояние хода без оборотов — их сравниваем отдельно, с квантованием.</summary>
    private readonly record struct DutyDriveNetState(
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
        float LugTime)
    {
        public static DutyDriveNetState Of(DutyTankDriveComponent d) => new(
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
    }

    /// <summary>
    /// Dirty только при реальном изменении. Раньше ход грязнился каждый фиксированный шаг у любого заведённого танка.
    /// Клиент сравнивает точно: откат предикта сбрасывает лишь грязные компоненты, и неотмеченная правка
    /// накапливалась бы при повторном предикте. Сервер шлёт обороты ступенями, но конечное значение — всегда,
    /// когда они встали (не изменились за шаг) или упали в ноль.
    /// </summary>
    private void DutyDirtyDriveIfChanged(EntityUid uid, DutyTankDriveComponent drive, in DutyDriveNetState before, float rpmBefore)
    {
        var dirty = !DutyDriveNetState.Of(drive).Equals(before);
        if (!dirty && drive.Rpm != rpmBefore)
        {
            if (_net.IsClient)
            {
                dirty = true;
            }
            else
            {
                var delta = MathF.Abs(drive.Rpm - drive.NetRpm);
                dirty = delta >= DutyRpmNetStep || (delta > 0f && drive.Rpm == 0f);
            }
        }

        // Обороты встали, а последнее отправленное отличается — дошлём точное значение.
        if (!dirty && !_net.IsClient && drive.Rpm == rpmBefore && drive.Rpm != drive.NetRpm)
            dirty = true;

        if (!dirty)
            return;

        drive.NetRpm = drive.Rpm;
        Dirty(uid, drive);
    }

    private bool DutyUpdateDrive(
        EntityUid uid,
        DutyTankDriveComponent drive,
        GridVehicleMoverComponent mover,
        VehicleComponent vehicle,
        EntityUid grid,
        MapGridComponent gridComp,
        float frameTime)
    {
        var input = DutyReadInput(uid, mover, vehicle);
        var netBefore = DutyDriveNetState.Of(drive);
        var rpmBefore = drive.Rpm;
        var stalled = DutyTankDrivetrain.Step(drive, ref mover.CurrentSpeed, input, frameTime);
        DutyDirtyDriveIfChanged(uid, drive, netBefore, rpmBefore);

        if (stalled && _net.IsServer)
        {
            var ev = new DutyTankStalledEvent();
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

        // Сдвигаемся вдоль среднего курса за шаг — иначе дуга раскручивается наружу.
        var moveDir = (heading + new Angle(turn * 0.5f)).ToWorldVec();
        var target = start + moveDir * travel;

        if (CanOccupyTransform(uid, mover, grid, target, newHeading, Clearance, applyEffects: true))
        {
            mover.Position = target;
            DutySetHeading(uid, newHeading);
            return true;
        }

        // Пролом стены уже мог сработать в проверке: замедление наложено, путь освободится на следующем шаге.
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
            // Корма или нос упёрлись: пробуем провернуться, отодвинувшись от препятствия.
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

        // Ход вперёд упёрся. Удавшийся поворот не отменяет удар: раньше танк поворачивал у стены,
        // сохраняя максималку, и эффекты удара не срабатывали.
        var crashed = MathF.Abs(speedBefore) >= DutyCrashMinSpeed;
        if (!turned || crashed)
            mover.CurrentSpeed = 0f;
        else
            mover.CurrentSpeed = Math.Clamp(mover.CurrentSpeed, -DutyBlockedTurnSpeed, DutyBlockedTurnSpeed);

        if (crashed)
            DutyCrash(uid, drive, grid, speedBefore, moveDir);

        return turned;
    }

    private void DutyCrash(EntityUid uid, DutyTankDriveComponent drive, EntityUid grid, float speedBefore, Vector2 moveDir)
    {
        _rmcVehicles.DoInteriorCrashEffect(uid, speedBefore, DutyTankDrivetrain.GearTopSpeed(drive, 4));
        if (!_net.IsServer)
            return;

        var gridRot = _transform.GetWorldRotation(grid);
        var crash = new DutyTankCrashedEvent(speedBefore, gridRot.RotateVec(moveDir) * MathF.Sign(speedBefore));
        RaiseLocalEvent(uid, ref crash);
    }

    private void DutyIdleDrive(EntityUid uid, float frameTime)
    {
        if (!TryComp(uid, out DutyTankDriveComponent? drive))
            return;

        var running = !TryComp(uid, out DutyTankEngineComponent? engine) || engine.EngineRunning;
        if (!running && drive.Rpm <= 0f && drive.Gear == 0)
            return;

        var netBefore = DutyDriveNetState.Of(drive);
        var rpmBefore = drive.Rpm;
        DutyTankDrivetrain.StepIdle(drive, running, frameTime);
        DutyDirtyDriveIfChanged(uid, drive, netBefore, rpmBefore);
    }

    private DutyTankDrivetrain.Input DutyReadInput(EntityUid uid, GridVehicleMoverComponent mover, VehicleComponent vehicle)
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
        if (TryComp(uid, out DutyTankEngineComponent? engine))
        {
            running = engine.EngineRunning;
            power *= engine.PowerFactor;
        }

        // Форсаж — это момент, а не скорость сверх передачи.
        if (TryComp(uid, out VehicleOverchargeComponent? overcharge) && _timing.CurTime < overcharge.ActiveUntil)
            power *= overcharge.SpeedMultiplier;

        var modules = CompOrNull<DutyTankModulesComponent>(uid);
        var transmission = _dutyModules.GetFraction(uid, DutyTankModule.Transmission, modules);
        if (transmission < 0.5f)
            power *= 0.6f;

        return new DutyTankDrivetrain.Input(
            pedal,
            steer,
            half,
            running,
            power,
            _dutyModules.IsWorking(uid, DutyTankModule.LeftTrack, modules),
            _dutyModules.IsWorking(uid, DutyTankModule.RightTrack, modules),
            transmission > 0f);
    }

    private void DutySetHeading(EntityUid uid, Angle heading)
    {
        _transform.SetLocalRotation(uid, heading);
        if (TryComp(uid, out GridVehicleMoverComponent? mover))
            mover.CurrentDirection = heading.GetCardinalDir().ToIntVec();
    }

    /// <summary>Скользим вдоль препятствия: пробуем каждую ось движения отдельно.</summary>
    private bool DutyTrySlide(EntityUid uid, GridVehicleMoverComponent mover, EntityUid grid, Vector2 start, Vector2 delta, Angle heading)
    {
        // Сначала ось с большей составляющей: вдоль стены едем, поперёк — стоим.
        var first = MathF.Abs(delta.X) >= MathF.Abs(delta.Y) ? new Vector2(delta.X, 0f) : new Vector2(0f, delta.Y);
        var second = delta - first;

        // Почти в лоб не скользим — это удар.
        if (second.Length() < first.Length() * 0.25f)
            return DutyTryAxis(first);

        return DutyTryAxis(first) || DutyTryAxis(second);

        bool DutyTryAxis(Vector2 axis)
        {
            axis *= DutySlideFactor;
            if (axis.Length() <= MinMoveDistance)
                return false;

            var target = start + axis;
            if (!CanOccupyTransform(uid, mover, grid, target, heading, Clearance, applyEffects: false))
                return false;

            mover.Position = target;
            return true;
        }
    }

    private bool DutyTryNudgedTurn(EntityUid uid, GridVehicleMoverComponent mover, EntityUid grid, Angle heading)
    {
        const float nudge = 0.04f;
        var start = mover.Position;
        for (var i = 0; i < 4; i++)
        {
            var offset = new Angle(i * Math.PI / 2).RotateVec(new Vector2(nudge, 0f));
            if (!CanOccupyTransform(uid, mover, grid, start + offset, heading, Clearance, applyEffects: false))
                continue;

            mover.Position = start + offset;
            DutySetHeading(uid, heading);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Точная проверка повёрнутого корпуса: RMC сравнивает описанные рамки, у танка под 45° рамка в полтора раза шире корпуса,
    /// и он цеплял бы стены воздухом.
    /// </summary>
    private bool DutyHullOverlaps(Box2 hullLocal, Transform hullTx, FixturesComponent other, Transform otherTx)
    {
        if (!TryGetFixtureLocalAabb(other, out var otherLocal))
            return true;

        return DutyBoxesOverlap(hullLocal, hullTx, otherLocal, otherTx);
    }

    /// <summary>Разделяющие оси для двух повёрнутых прямоугольников.</summary>
    public static bool DutyBoxesOverlap(Box2 a, Transform aTx, Box2 b, Transform bTx)
    {
        var aX = Robust.Shared.Physics.Transform.Mul(aTx.Quaternion2D, Vector2.UnitX);
        var aY = Robust.Shared.Physics.Transform.Mul(aTx.Quaternion2D, Vector2.UnitY);
        var bX = Robust.Shared.Physics.Transform.Mul(bTx.Quaternion2D, Vector2.UnitX);
        var bY = Robust.Shared.Physics.Transform.Mul(bTx.Quaternion2D, Vector2.UnitY);

        var aHalf = a.Size * 0.5f;
        var bHalf = b.Size * 0.5f;
        var delta = Robust.Shared.Physics.Transform.Mul(bTx, b.Center) - Robust.Shared.Physics.Transform.Mul(aTx, a.Center);

        return Overlaps(aX) && Overlaps(aY) && Overlaps(bX) && Overlaps(bY);

        bool Overlaps(Vector2 axis)
        {
            var aExtent = aHalf.X * MathF.Abs(Vector2.Dot(aX, axis)) + aHalf.Y * MathF.Abs(Vector2.Dot(aY, axis));
            var bExtent = bHalf.X * MathF.Abs(Vector2.Dot(bX, axis)) + bHalf.Y * MathF.Abs(Vector2.Dot(bY, axis));
            return MathF.Abs(Vector2.Dot(delta, axis)) < aExtent + bExtent;
        }
    }
}
