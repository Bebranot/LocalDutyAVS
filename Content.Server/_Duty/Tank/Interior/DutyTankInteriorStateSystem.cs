// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Interior;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Interior;

/// <summary>
/// Раз в 0.25 с копирует состояние танка на карту его интерьера: экипаж внутри танка в PVS не видит,
/// а звук мотора и башни слышать должен.
/// </summary>
public sealed partial class DutyTankInteriorStateSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.25);

    private TimeSpan _nextUpdate;

    /// <summary>Поворот башни относительно корпуса на прошлом замере и когда он был снят.</summary>
    private readonly Dictionary<EntityUid, (Angle Rotation, TimeSpan Time)> _turretLast = new();

    private readonly Dictionary<EntityUid, float> _turretSpeed = new();
    private readonly List<EntityUid> _stale = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _turretLast.Clear();
        _turretSpeed.Clear();
        _stale.Clear();
    }

    /// <summary>
    /// Устанавливает флаг активности голоса экипажа на карте интерьера (для плавного приглушения петель на клиенте).
    /// </summary>
    public void SetCrewVoiceActive(EntityUid tank, bool active)
    {
        if (!TryComp(tank, out VehicleInteriorComponent? interior))
            return;

        var map = interior.Map;
        if (map == EntityUid.Invalid || TerminatingOrDeleted(map))
            return;

        var state = EnsureComp<DutyTankInteriorStateComponent>(map);
        if (state.CrewVoiceActive == active)
            return;

        state.CrewVoiceActive = active;
        Dirty(map, state);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + Interval;

        SampleTurrets(now);

        var query = EntityQueryEnumerator<DutyTankEngineComponent, VehicleInteriorComponent>();
        while (query.MoveNext(out var uid, out var engine, out var interior))
        {
            var map = interior.Map;
            if (map == EntityUid.Invalid || TerminatingOrDeleted(map))
                continue;

            var state = EnsureComp<DutyTankInteriorStateComponent>(map);

            var rpm = 0f;
            var throttle = 0f;
            var yaw = 0f;
            if (TryComp(uid, out DutyTankDriveComponent? drive))
            {
                rpm = drive.Rpm;
                throttle = drive.Throttle;
                yaw = drive.YawRate;
            }

            var speed = TryComp(uid, out GridVehicleMoverComponent? mover) ? mover.CurrentSpeed : 0f;
            var health = _modules.GetFraction(uid, DutyTankModule.Engine);
            var turretDriveHealth = _modules.GetFraction(uid, DutyTankModule.TurretDrive);
            var onFire = TryComp(uid, out DutyTankModulesComponent? modules) && modules.OnFire;
            _turretSpeed.TryGetValue(uid, out var turretSpeed);

            var changed = state.Engine != engine.State
                          || state.Apu != engine.ApuOn
                          || state.Powered != engine.Powered
                          || state.OnFire != onFire
                          || MathF.Abs(state.Rpm - rpm) > 25f
                          || MathF.Abs(state.Throttle - throttle) > 0.05f
                          || MathF.Abs(state.Speed - speed) > 0.1f
                          || MathF.Abs(state.YawRate - yaw) > 0.03f
                          || MathF.Abs(state.TurretSpeed - turretSpeed) > 1.5f
                          || MathF.Abs(state.EngineHealth - health) > 0.02f
                          || MathF.Abs(state.TurretDriveHealth - turretDriveHealth) > 0.02f;

            if (!changed)
                continue;

            state.Engine = engine.State;
            state.Apu = engine.ApuOn;
            state.Powered = engine.Powered;
            state.Rpm = rpm;
            state.Throttle = throttle;
            state.Speed = speed;
            state.YawRate = yaw;
            state.TurretSpeed = turretSpeed;
            state.EngineHealth = health;
            state.TurretDriveHealth = turretDriveHealth;
            state.OnFire = onFire;
            Dirty(map, state);
        }
    }

    /// <summary>
    /// WorldRotation башни в RMC считается от корпуса, поэтому разница замеров и есть работа привода
    /// (стабилизатор при повороте корпуса тоже крутит башню — и это слышно).
    /// </summary>
    private void SampleTurrets(TimeSpan now)
    {
        _turretSpeed.Clear();

        var turrets = EntityQueryEnumerator<VehicleTurretComponent>();
        while (turrets.MoveNext(out var uid, out var turret))
        {
            // Башня перестала отслеживаться (выключили наведение или сняли с танка): прежний замер устарел.
            if (!turret.RotateToCursor || !_turret.TryGetVehicle(uid, out var tank))
            {
                _turretLast.Remove(uid);
                continue;
            }

            var rotation = turret.WorldRotation;
            if (_turretLast.TryGetValue(uid, out var last))
            {
                var dt = (float) (now - last.Time).TotalSeconds;
                if (dt > 0.01f)
                {
                    var speed = MathF.Abs((float) (rotation - last.Rotation).Reduced().Degrees) / dt;
                    _turretSpeed[tank] = _turretSpeed.TryGetValue(tank, out var best) ? MathF.Max(best, speed) : speed;
                }
            }

            _turretLast[uid] = (rotation, now);
        }

        // Башни, которых больше нет, не копим.
        _stale.Clear();
        foreach (var uid in _turretLast.Keys)
        {
            if (TerminatingOrDeleted(uid))
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            _turretLast.Remove(uid);
        }
    }
}
