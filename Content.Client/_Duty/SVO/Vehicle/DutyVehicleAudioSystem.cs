// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.SVO.Vehicle;
using Content.Shared._RMC14.Vehicle;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;

namespace Content.Client._Duty.SVO.Vehicle;

/// <summary>
/// Позиционные и салонные звуки двигателя транспорта СВО: холостой ход, разгон с изменением
/// тональности от оборотов и плавное затухание при остановке двигателя.
/// </summary>
public sealed class DutyVehicleAudioSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private VehicleSystem _vehicle = default!;

    private const float FadeRate = 2.6f;
    private const float UpdateInterval = 0.05f;

    private float _updateAccum;

    private sealed class VehicleLoops
    {
        public EntityUid? IdleStream;
        public AudioComponent? IdleComp;
        public float IdleGain;

        public EntityUid? DriveStream;
        public AudioComponent? DriveComp;
        public float DriveGain;

        public bool InteriorMode;
        public bool Seen;
    }

    private readonly Dictionary<EntityUid, VehicleLoops> _loops = new();
    private readonly List<EntityUid> _toRemove = new();

    public override void Shutdown()
    {
        base.Shutdown();
        foreach (var set in _loops.Values)
            StopSet(set);
        _loops.Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        _updateAccum += frameTime;
        if (_updateAccum < UpdateInterval)
            return;

        var dt = _updateAccum;
        _updateAccum = 0f;

        foreach (var set in _loops.Values)
            set.Seen = false;

        var listener = _player.LocalEntity;
        var listenerMap = listener != null ? Transform(listener.Value).MapID : default;

        var query = EntityQueryEnumerator<DutyVehicleAudioComponent, DutyVehicleEngineComponent, DutyVehicleDriveComponent>();
        while (query.MoveNext(out var uid, out var audio, out var engine, out var drive))
        {
            if (!_loops.TryGetValue(uid, out var set))
            {
                set = new VehicleLoops();
                _loops[uid] = set;
            }

            set.Seen = true;

            var running = engine.State == DutyVehicleEngineState.Running;
            var inside = false;
            if (listener != null && _vehicle.TryGetInteriorMapId(uid, out var interiorMapId) &&
                listenerMap == interiorMapId)
            {
                inside = true;
            }

            // Переключение между салонным и наружным звуком.
            if (set.InteriorMode != inside)
            {
                StopSet(set);
                set.InteriorMode = inside;
            }

            var rpmNorm = drive.MaxRpm > 0f
                ? Math.Clamp((drive.Rpm - drive.IdleRpm) / MathF.Max(1f, drive.MaxRpm - drive.IdleRpm), 0f, 1.1f)
                : 0f;

            var targetIdle = running ? Math.Clamp(1f - rpmNorm * 0.65f, 0.2f, 1f) : 0f;
            var targetDrive = running ? Math.Clamp(rpmNorm * 1.1f + drive.Throttle * 0.35f, 0f, 1f) : 0f;

            var baseGain = inside ? -8f : -3f;
            var maxDist = inside ? 30f : 14f;

            UpdateLoop(uid, ref set.IdleStream, ref set.IdleComp, ref set.IdleGain,
                inside ? audio.IdleIntLoop : audio.IdleLoop,
                targetIdle, audio.BasePitch + rpmNorm * 0.25f, baseGain + audio.VolumeOffset, maxDist, inside, dt);

            UpdateLoop(uid, ref set.DriveStream, ref set.DriveComp, ref set.DriveGain,
                inside ? audio.DriveIntLoop : audio.DriveLoop,
                targetDrive, audio.BasePitch + rpmNorm * 0.55f, baseGain + 1f + audio.VolumeOffset, maxDist, inside, dt);

            // Если слушатель далеко на другой карте и не внутри — приглушаем тихий остаток.
            if (!inside && listener != null && Transform(uid).MapID != listenerMap)
            {
                set.IdleGain = 0f;
                set.DriveGain = 0f;
            }
        }

        _toRemove.Clear();
        foreach (var (uid, set) in _loops)
        {
            if (!set.Seen)
                _toRemove.Add(uid);
        }

        foreach (var uid in _toRemove)
        {
            StopSet(_loops[uid]);
            _loops.Remove(uid);
        }
    }

    private void UpdateLoop(
        EntityUid vehicle,
        ref EntityUid? stream,
        ref AudioComponent? comp,
        ref float gain,
        SoundSpecifier spec,
        float target,
        float pitch,
        float volumeDb,
        float maxDist,
        bool global,
        float dt)
    {
        var delta = dt * FadeRate;
        gain += Math.Clamp(target - gain, -delta, delta);

        if (gain <= 0.01f)
        {
            if (stream != null)
            {
                _audio.Stop(stream);
                stream = null;
                comp = null;
            }

            return;
        }

        var paramsData = AudioParams.Default
            .WithLoop(true)
            .WithVolume(volumeDb + (1f - gain) * -14f)
            .WithPitchScale(Math.Clamp(pitch, 0.5f, 2.2f))
            .WithMaxDistance(maxDist);

        if (stream == null || Deleted(stream.Value) || comp == null)
        {
            var result = global
                ? _audio.PlayGlobal(spec, _player.LocalSession!, paramsData)
                : _audio.PlayEntity(spec, _player.LocalSession!, vehicle, paramsData);

            if (result != null)
            {
                stream = result.Value.Entity;
                comp = result.Value.Component;
            }

            return;
        }

        _audio.SetVolume(stream, paramsData.Volume, comp);
    }

    private void StopSet(VehicleLoops set)
    {
        if (set.IdleStream != null)
            _audio.Stop(set.IdleStream);
        if (set.DriveStream != null)
            _audio.Stop(set.DriveStream);

        set.IdleStream = null;
        set.IdleComp = null;
        set.IdleGain = 0f;
        set.DriveStream = null;
        set.DriveComp = null;
        set.DriveGain = 0f;
    }
}
