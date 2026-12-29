// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank;

/// <summary>
/// Разовые звуки танка: пуск и остановка двигателя, передачи, тормоз, визг гусениц.
/// PlayPvs на танке: внутрь экипажу такие звуки уже ретранслирует VehicleAudioRelaySystem.
/// </summary>
public sealed partial class DutyTankSoundEventsSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DutyTankCombatAudioSystem _combatAudio = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan SqueakCooldown = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ScreechCooldown = TimeSpan.FromSeconds(2.5);

    private TimeSpan _nextUpdate;

    private readonly Dictionary<EntityUid, TankState> _states = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _stale = new();

    private sealed class TankState
    {
        public int Gear;
        public bool WasBraking;
        public TimeSpan NextSqueak;
        public TimeSpan NextScreech;
    }

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankEngineStateChangedEvent>(OnEngineState);
        SubscribeLocalEvent<DutyTankAudioComponent, DutyTankCrashedEvent>(OnCrashed);
        SubscribeLocalEvent<DutyTankAudioComponent, ComponentShutdown>(OnAudioShutdown);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _states.Clear();
        _seen.Clear();
        _stale.Clear();
    }

    private void OnAudioShutdown(Entity<DutyTankAudioComponent> ent, ref ComponentShutdown args)
    {
        _states.Remove(ent.Owner);
    }

    private void OnCrashed(Entity<DutyTankAudioComponent> ent, ref DutyTankCrashedEvent args)
    {
        if (TerminatingOrDeleted(ent.Owner) || MathF.Abs(args.Speed) < 1.5f || ent.Comp.TurbulenceClunk.Count == 0)
            return;

        _combatAudio.PlayCrew(ent.Owner, _random.Pick(ent.Comp.TurbulenceClunk), -4f);
    }

    private void OnEngineState(ref DutyTankEngineStateChangedEvent ev)
    {
        if (TerminatingOrDeleted(ev.Tank) || !TryComp(ev.Tank, out DutyTankAudioComponent? sounds))
            return;

        if (ev.New == DutyTankEngineState.Cranking)
        {
            _audio.PlayPvs(sounds.EngineStart, ev.Tank);
            return;
        }

        // Неудавшийся пуск (Cranking -> Off) отдельного звука не имеет: стартёр уже отыграл.
        if (ev.New != DutyTankEngineState.Off || ev.Old != DutyTankEngineState.Running)
            return;

        _audio.PlayPvs(sounds.EngineStop, ev.Tank);

        if (ev.Reason == DutyTankEngineChangeReason.Stalled)
            _audio.PlayPvs(sounds.GearsBroken, ev.Tank);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + Interval;
        _seen.Clear();

        var query = EntityQueryEnumerator<DutyTankDriveComponent, DutyTankEngineComponent, GridVehicleMoverComponent, DutyTankAudioComponent>();
        while (query.MoveNext(out var uid, out var drive, out var engine, out var mover, out var sounds))
        {
            _seen.Add(uid);

            if (!_states.TryGetValue(uid, out var state))
            {
                state = new TankState { Gear = drive.Gear };
                _states[uid] = state;
            }

            var speed = MathF.Abs(mover.CurrentSpeed);

            // Передачу меняют только при работающем дизеле; в нейтраль (0) щелчка нет.
            if (drive.Gear != state.Gear)
            {
                if (drive.Gear != 0 && engine.EngineRunning && sounds.GearShift.Count > 0)
                {
                    var sound = _random.Pick(sounds.GearShift);
                    _audio.PlayPvs(sound, uid, AudioParams.Default
                        .WithVolume(-8f)
                        .WithPitchScale(_random.NextFloat(0.9f, 1.1f)));
                }

                state.Gear = drive.Gear;
            }

            // Скрип тормозов — по фронту резкого торможения.
            var braking = drive.Braking && speed > 1.5f;
            if (braking && !state.WasBraking && now >= state.NextSqueak)
            {
                state.NextSqueak = now + SqueakCooldown;
                _audio.PlayPvs(sounds.BrakeSqueak, uid);
                if (sounds.TurbulenceClunk.Count > 0)
                    _combatAudio.PlayCrew(uid, _random.Pick(sounds.TurbulenceClunk), -8f);
            }

            state.WasBraking = braking;

            if (speed > 2f && MathF.Abs(drive.YawRate) > 0.45f
                && now >= state.NextScreech && sounds.TracksScreech.Count > 0)
            {
                state.NextScreech = now + ScreechCooldown;
                _audio.PlayPvs(_random.Pick(sounds.TracksScreech), uid);
            }
        }

        if (_states.Count == _seen.Count)
            return;

        _stale.Clear();
        foreach (var uid in _states.Keys)
        {
            if (!_seen.Contains(uid))
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            _states.Remove(uid);
        }
    }
}
