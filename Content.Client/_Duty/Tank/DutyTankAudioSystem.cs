// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.CombatFeedback;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Interior;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank;

/// <summary>
/// Петли мотора, гусениц и башни танка. Два режима слушателя:
/// внутри интерьера — глобальные приглушённые петли по зеркалу состояния на карте интерьера,
/// снаружи — позиционные петли на каждом танке в PVS. Всё в FrameUpdate: Update при предикте идёт по несколько раз за тик.
/// </summary>
public sealed partial class DutyTankAudioSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;

    /// <summary>Полное нарастание/затухание петли за 0.5 с.</summary>
    private const float FadeRate = 2f;

    private const float TurretSampleInterval = 0.1f;

    /// <summary>Период пересчёта громкости петель (реальное время), ~20 Гц.</summary>
    private const float UpdateInterval = 0.05f;

    private float _updateAccum;

    private enum Kind
    {
        Idle,
        Mid,
        High,
        Broken,
        TrackSlow,
        TrackMid,
        TrackFast,
        Turbulence,
        Turn,
        TurnSlow,
        TurnGrind,
        Stabilizer,
    }

    private const int KindCount = 12;

    private sealed class Loop
    {
        public EntityUid? Stream;
        public AudioComponent? Comp;
        public float Gain;
    }

    private sealed class LoopSet
    {
        public readonly Loop[] Loops = new Loop[KindCount];
        public bool TurretMoving;
        public bool TurretWasFast;
        public TimeSpan NextTurretStop;
        public bool Seen;

        public LoopSet()
        {
            for (var i = 0; i < KindCount; i++)
            {
                Loops[i] = new Loop();
            }
        }
    }

    private struct Inputs
    {
        public bool Running;
        public bool Powered;
        public float Rpm;
        public float Speed;
        public float Yaw;
        public float TurretSpeed;
        public float Health;
        public float TurretDriveHealth;
        public bool DuckForVoice;
    }

    private sealed class DuckableOneShot
    {
        public EntityUid Stream;
        public AudioComponent? Comp;
        public float BaseVolumeDb;
        public float DuckWeight;
    }

    private readonly LoopSet _interiorSet = new();
    private readonly Dictionary<EntityUid, LoopSet> _tankSets = new();
    private readonly List<DuckableOneShot> _activeOneShots = new();
    private readonly List<EntityUid> _stale = new();
    private readonly float[] _targets = new float[KindCount];

    /// <summary>Нормализованная глубина приглушения (0 — нет речи, 1 — активная речь экипажа).</summary>
    private float _duckAmount;
    private float _duckDb;
    private float _mechDuckDb;
    private float _shockSuppressDb;
    private const float DuckAttackRate = 8.5f;   // ~118 мс до полного приглушения
    private const float DuckReleaseRate = 2.8f;  // ~357 мс плавного восстановления
    private const float MaxShockSuppressDb = -9f; // только механика/двигатель, не речь и не бумбокс

    /// <summary>Настройки по умолчанию для интерьера, когда самого танка в PVS нет.</summary>
    private readonly DutyTankAudioComponent _defaultConfig = new();

    // Скорость башни снаружи: у танка в PVS нет зеркала состояния, считаем по повороту башни.
    private readonly Dictionary<EntityUid, (Angle Rotation, TimeSpan Time)> _turretLast = new();
    private readonly Dictionary<EntityUid, float> _turretSpeed = new();
    private TimeSpan _nextTurretSample;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankAudioComponent, ComponentShutdown>(OnAudioShutdown);
        SubscribeLocalEvent<DutyTankAudioComponent, EntityTerminatingEvent>(OnAudioTerminating);
        SubscribeNetworkEvent<DutyTankCabinOneShotEvent>(OnCabinOneShot);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        ClearAllLoops();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        ClearAllLoops();
    }

    private void ClearAllLoops()
    {
        StopSet(_interiorSet);
        foreach (var set in _tankSets.Values)
        {
            StopSet(set);
        }

        for (var i = 0; i < _activeOneShots.Count; i++)
        {
            _audio.Stop(_activeOneShots[i].Stream);
        }

        _activeOneShots.Clear();
        _tankSets.Clear();
        _turretLast.Clear();
        _turretSpeed.Clear();
        _stale.Clear();
        _duckAmount = 0f;
        _duckDb = 0f;
        _mechDuckDb = 0f;
        _shockSuppressDb = 0f;
    }

    private void OnCabinOneShot(DutyTankCabinOneShotEvent ev, EntitySessionEventArgs args)
    {
        if (ResolvedSoundSpecifier.IsNullOrEmpty(ev.Sound))
            return;

        var weight = ev.Duckable ? Math.Clamp(ev.DuckWeight, 0f, 1f) : 0f;
        var suppressOffset = ev.Duckable ? _shockSuppressDb * weight : 0f;
        var initialVolume = ev.VolumeDb + (_mechDuckDb * weight) + suppressOffset;
        var played = _audio.PlayGlobal(
            ev.Sound!,
            Filter.Local(),
            recordReplay: false,
            AudioParams.Default.WithVolume(initialVolume));

        if (played is not { } result || !ev.Duckable || weight <= 0f)
            return;

        _activeOneShots.Add(new DuckableOneShot
        {
            Stream = result.Entity,
            Comp = result.Component,
            BaseVolumeDb = ev.VolumeDb,
            DuckWeight = weight,
        });
    }

    private void OnAudioShutdown(Entity<DutyTankAudioComponent> ent, ref ComponentShutdown args)
    {
        StopTankSet(ent.Owner);
    }

    private void OnAudioTerminating(Entity<DutyTankAudioComponent> ent, ref EntityTerminatingEvent args)
    {
        StopTankSet(ent.Owner);
    }

    private void StopTankSet(EntityUid tank)
    {
        if (!_tankSets.Remove(tank, out var set))
            return;

        StopSet(set);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // Громкость петель двигаем ~20 раз в секунду, а не каждый кадр: при FadeRate 2/с шаг за 50 мс
        // (~0.1 усиления) на слух неотличим от покадрового, зато не дёргаем SetVolume у десятков потоков
        // и не обходим все танки на каждом кадре. Накопленное время идёт в шаг затухания, скорость не меняется.
        _updateAccum += frameTime;
        if (_updateAccum < UpdateInterval)
            return;

        frameTime = _updateAccum;
        _updateAccum = 0f;

        var player = _player.LocalEntity;
        var mapUid = player is { } p ? Transform(p).MapUid : null;

        // Приглушение механических шумов при контузии/ударе (не затрагивает речь и бумбокс).
        var targetShockDb = 0f;
        if (player is { } shockEnt &&
            TryComp<DutyTankCrewShockComponent>(shockEnt, out var shock) &&
            _timing.CurTime < shock.HearingSuppressionUntil)
        {
            var left = (float) (shock.HearingSuppressionUntil - _timing.CurTime).TotalSeconds;
            var ramp = Math.Clamp(left / 1.5f, 0f, 1f);
            targetShockDb = MaxShockSuppressDb * Math.Clamp(shock.SuppressionStrength * ramp, 0f, 1f);
        }

        _shockSuppressDb = targetShockDb;

        // --- Режим интерьера ---
        EntityUid? ownTank = null;
        var inInterior = false;
        if (mapUid is { } map && TryComp(map, out DutyTankInteriorStateComponent? state))
        {
            inInterior = true;

            var interiorCfg = _defaultConfig;
            if (TryComp(map, out VehicleInteriorLinkComponent? link) && link.Vehicle != EntityUid.Invalid)
            {
                ownTank = link.Vehicle;
                if (TryComp(link.Vehicle, out DutyTankAudioComponent? tankCfg))
                    interiorCfg = tankCfg;
            }

            var interiorInputs = new Inputs
            {
                Running = state.Engine == DutyTankEngineState.Running,
                Powered = state.Powered,
                Rpm = state.Rpm,
                Speed = state.Speed,
                Yaw = state.YawRate,
                TurretSpeed = state.TurretSpeed,
                Health = state.EngineHealth,
                TurretDriveHealth = state.TurretDriveHealth,
                DuckForVoice = state.CrewVoiceActive,
            };

            UpdateDucking(state.CrewVoiceActive, interiorCfg.CrewVoiceDuckDb, interiorCfg.CrewVoiceDuckMechanicalDb, frameTime);
            UpdateSet(_interiorSet, interiorCfg, null, true, true, interiorInputs, frameTime);
        }
        else
        {
            UpdateDucking(false, _defaultConfig.CrewVoiceDuckDb, _defaultConfig.CrewVoiceDuckMechanicalDb, frameTime);
            UpdateSet(_interiorSet, _defaultConfig, null, true, false, default, frameTime);
        }

        // --- Танки снаружи ---
        SampleTurrets();

        foreach (var set in _tankSets.Values)
        {
            set.Seen = false;
        }

        var listenerMap = player is { } pl ? _transform.GetMapCoordinates(pl) : default;
        var hasListener = player != null && !inInterior;

        var query = EntityQueryEnumerator<DutyTankEngineComponent, DutyTankDriveComponent, GridVehicleMoverComponent, DutyTankAudioComponent>();
        while (query.MoveNext(out var uid, out var engine, out var drive, out var mover, out var cfg))
        {
            if (!_tankSets.TryGetValue(uid, out var set))
            {
                // Вдали и без слушателя набор не заводим: незачем держать источники.
                if (!hasListener || !InRange(uid, listenerMap, cfg))
                    continue;

                set = new LoopSet();
                _tankSets[uid] = set;
            }

            set.Seen = true;

            var active = hasListener && uid != ownTank && InRange(uid, listenerMap, cfg);

            // Вне слышимости и все петли уже погашены — ни входы, ни UpdateSet не нужны.
            if (!active && IsSilent(set))
            {
                set.TurretMoving = false;
                continue;
            }

            _turretSpeed.TryGetValue(uid, out var turretSpeed);

            var modules = CompOrNull<DutyTankModulesComponent>(uid);
            var inputs = new Inputs
            {
                Running = engine.State == DutyTankEngineState.Running,
                Powered = engine.Powered,
                Rpm = drive.Rpm,
                Speed = mover.CurrentSpeed,
                Yaw = drive.YawRate,
                TurretSpeed = turretSpeed,
                Health = modules != null ? GetModuleHealth(modules, DutyTankModule.Engine) : 1f,
                TurretDriveHealth = modules != null ? GetModuleHealth(modules, DutyTankModule.TurretDrive) : 1f,
            };

            UpdateSet(set, cfg, uid, false, active, inputs, frameTime);
        }

        // Танки, ушедшие из PVS или потерявшие компонент: гасим сразу.
        _stale.Clear();
        foreach (var (uid, set) in _tankSets)
        {
            if (!set.Seen)
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            StopSet(_tankSets[uid]);
            _tankSets.Remove(uid);
        }
    }

    private static bool IsSilent(LoopSet set)
    {
        foreach (var loop in set.Loops)
        {
            if (loop.Stream != null || loop.Gain > 0f)
                return false;
        }

        return true;
    }

    private static float GetModuleHealth(DutyTankModulesComponent modules, DutyTankModule module)
    {
        return modules.Health.TryGetValue(module, out var health)
            ? health / DutyTankModulesComponent.MaxHealth
            : 1f;
    }

    private void UpdateDucking(bool active, float loopDuckDb, float mechDuckDb, float frameTime)
    {
        var target = active ? 1f : 0f;
        var rate = active ? DuckAttackRate : DuckReleaseRate;
        var maxStep = rate * frameTime;
        if (_duckAmount < target)
            _duckAmount = MathF.Min(target, _duckAmount + maxStep);
        else if (_duckAmount > target)
            _duckAmount = MathF.Max(target, _duckAmount - maxStep);

        _duckDb = MathF.Min(loopDuckDb, 0f) * _duckAmount;
        _mechDuckDb = MathF.Min(mechDuckDb, 0f) * _duckAmount;

        // Плавно приглушаем/восстанавливаем уже играющие механические разовые звуки кабины.
        for (var i = _activeOneShots.Count - 1; i >= 0; i--)
        {
            var shot = _activeOneShots[i];
            if (!Exists(shot.Stream) || shot.Comp == null || shot.Comp.State == AudioState.Stopped)
            {
                _activeOneShots.RemoveAt(i);
                continue;
            }

            _audio.SetVolume(shot.Stream, shot.BaseVolumeDb + (_mechDuckDb * shot.DuckWeight) + (_shockSuppressDb * shot.DuckWeight), shot.Comp);
        }
    }

    private bool InRange(EntityUid tank, MapCoordinates listener, DutyTankAudioComponent cfg)
    {
        var pos = _transform.GetMapCoordinates(tank);
        if (pos.MapId != listener.MapId)
            return false;

        var range = cfg.MaxDistance + 5f;
        return (pos.Position - listener.Position).LengthSquared() <= range * range;
    }

    /// <summary>Раз в 0.1 с: скорость поворота башни относительно корпуса, град/с.</summary>
    private void SampleTurrets()
    {
        var now = _timing.RealTime;
        if (now < _nextTurretSample)
            return;

        _nextTurretSample = now + TimeSpan.FromSeconds(TurretSampleInterval);
        _turretSpeed.Clear();

        // Скорость башен нужна только слышимым снаружи танкам; без наборов не обходим все башни.
        // Базу прошлых поворотов сбрасываем, чтобы при появлении танка не вышел скачок за долгий dt.
        if (_tankSets.Count == 0)
        {
            _turretLast.Clear();
            return;
        }

        var turrets = EntityQueryEnumerator<VehicleTurretComponent>();
        while (turrets.MoveNext(out var uid, out var turret))
        {
            if (!turret.RotateToCursor || !_turret.TryGetVehicle(uid, out var tank))
                continue;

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

        // Удалённые башни не копим.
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

    private static float Ramp(float x)
    {
        return Math.Clamp(x, 0f, 1f);
    }

    private void UpdateSet(LoopSet set, DutyTankAudioComponent cfg, EntityUid? tank, bool interior, bool active, in Inputs inp, float frameTime)
    {
        var targets = _targets;
        Array.Clear(targets, 0, targets.Length);

        var pitch = 1f;
        var tracksPitch = 1f;

        if (active)
        {
            var run = inp.Running ? 1f : 0f;
            var rpm = inp.Rpm;

            targets[(int) Kind.Idle] = run * Ramp((1050f - rpm) / 150f);
            targets[(int) Kind.Mid] = run * Ramp((rpm - 900f) / 150f) * Ramp((1750f - rpm) / 150f);
            targets[(int) Kind.High] = run * Ramp((rpm - 1600f) / 150f);
            targets[(int) Kind.Broken] = run * Ramp((0.4f - inp.Health) / 0.3f);
            pitch = MathHelper.Lerp(0.85f, 1.2f, Ramp((rpm - 600f) / 1600f));

            // На месте разворот тоже гремит гусеницами, хотя клетки в секунду нулевые.
            var v = MathF.Abs(inp.Speed) + MathF.Min(MathF.Abs(inp.Yaw) * 1.5f, 1.5f);
            targets[(int) Kind.TrackSlow] = Ramp((v - 0.1f) / 0.3f) * Ramp((1.3f - v) / 0.3f);
            targets[(int) Kind.TrackMid] = Ramp((v - 0.9f) / 0.3f) * Ramp((3.4f - v) / 0.4f);
            targets[(int) Kind.TrackFast] = Ramp((v - 3f) / 0.4f);
            tracksPitch = MathHelper.Lerp(0.9f, 1.1f, Ramp(v / 7f));

            // Вибрация/гул корпуса слышны только внутри на ходу (отдельно от RPM двигателя).
            if (interior)
                targets[(int) Kind.Turbulence] = Ramp((v - 0.25f) / 1.5f) * 0.65f;

            var turretSpeed = inp.Powered ? inp.TurretSpeed : 0f;
            targets[(int) Kind.Turn] = Ramp((turretSpeed - 12f) / 10f);
            targets[(int) Kind.TurnSlow] = Ramp((turretSpeed - 2f) / 3f) * Ramp((16f - turretSpeed) / 6f);

            // Скрежет повреждённого привода башни.
            if (turretSpeed > 2f && inp.TurretDriveHealth < 0.65f)
                targets[(int) Kind.TurnGrind] = Ramp((0.65f - inp.TurretDriveHealth) / 0.45f) * Ramp((turretSpeed - 2f) / 8f) * 0.8f;

            // Гидравлику стабилизатора слышно только в башне, снаружи её глушит дизель.
            if (interior && inp.Powered)
                targets[(int) Kind.Stabilizer] = cfg.StabilizerGain;

            UpdateTurretStop(set, cfg, tank, interior, turretSpeed);
        }
        else
        {
            set.TurretMoving = false;
        }

        var step = FadeRate * frameTime;
        for (var i = 0; i < KindCount; i++)
        {
            var kind = (Kind) i;
            var isTracks = kind is Kind.TrackSlow or Kind.TrackMid or Kind.TrackFast or Kind.Turbulence;
            var loopPitch = kind is Kind.Stabilizer or Kind.TurnGrind ? 1f : isTracks ? tracksPitch : pitch;
            UpdateLoop(set.Loops[i], GetSound(cfg, kind, interior), cfg, tank, interior, targets[i], loopPitch, step);
        }
    }

    private void UpdateTurretStop(LoopSet set, DutyTankAudioComponent cfg, EntityUid? tank, bool interior, float turretSpeed)
    {
        if (turretSpeed > 3f)
        {
            set.TurretMoving = true;
            if (turretSpeed > 18f)
                set.TurretWasFast = true;
            return;
        }

        if (!set.TurretMoving || turretSpeed >= 1f)
            return;

        var wasFast = set.TurretWasFast;
        set.TurretMoving = false;
        set.TurretWasFast = false;

        var now = _timing.RealTime;
        if (now < set.NextTurretStop)
            return;

        set.NextTurretStop = now + TimeSpan.FromSeconds(1);
        var audioParams = BaseParams(cfg, interior).WithLoop(false);
        var sound = wasFast && cfg.TurretBrake.Count > 0 ? cfg.TurretBrake[0] : cfg.TurretStop;

        if (interior || tank == null)
            _audio.PlayGlobal(sound, Filter.Local(), false, audioParams);
        else
            _audio.PlayEntity(sound, Filter.Local(), tank.Value, false, audioParams);
    }

    private static SoundSpecifier GetSound(DutyTankAudioComponent cfg, Kind kind, bool interior)
    {
        return kind switch
        {
            Kind.Idle => interior ? cfg.EngineIdleInt : cfg.EngineIdle,
            Kind.Mid => interior ? cfg.EngineMidInt : cfg.EngineMid,
            Kind.High => interior ? cfg.EngineHighInt : cfg.EngineHigh,
            Kind.Broken => cfg.EngineBroken,
            Kind.TrackSlow => cfg.TracksSlow,
            Kind.TrackMid => cfg.TracksMid,
            Kind.TrackFast => cfg.TracksFast,
            Kind.Turbulence => cfg.TurbulenceRumble,
            Kind.Turn => cfg.TurretTurn,
            Kind.TurnSlow => cfg.TurretTurnSlow,
            Kind.TurnGrind => cfg.TurretGrind,
            _ => cfg.Stabilizer,
        };
    }

    private AudioParams BaseParams(DutyTankAudioComponent cfg, bool interior)
    {
        var volume = cfg.LoopVolume + (interior ? cfg.InteriorMuffleDb + _duckDb : 0f) + _shockSuppressDb;
        return AudioParams.Default
            .WithVolume(volume)
            .WithMaxDistance(cfg.MaxDistance)
            .WithReferenceDistance(cfg.ReferenceDistance)
            .WithRolloffFactor(cfg.RolloffFactor);
    }

    private void UpdateLoop(Loop loop, SoundSpecifier sound, DutyTankAudioComponent cfg, EntityUid? tank, bool interior, float target, float pitch, float step)
    {
        if (loop.Gain < target)
            loop.Gain = MathF.Min(target, loop.Gain + step);
        else if (loop.Gain > target)
            loop.Gain = MathF.Max(target, loop.Gain - step);

        // Поток мог умереть сам (сущность удалена, звук остановлен движком).
        if (loop.Stream is { } stream && (TerminatingOrDeleted(stream) || loop.Comp == null))
        {
            loop.Stream = null;
            loop.Comp = null;
        }

        if (loop.Gain <= 0.003f && target <= 0f)
        {
            StopLoop(loop);
            return;
        }

        var baseParams = BaseParams(cfg, interior);
        var volume = baseParams.Volume + SharedAudioSystem.GainToVolume(loop.Gain);

        if (loop.Stream == null)
        {
            // Создаём, только когда есть что слушать.
            if (target <= 0.01f)
                return;

            var audioParams = baseParams
                .WithLoop(true)
                .WithVolume(volume)
                .WithPitchScale(pitch);

            (EntityUid Entity, AudioComponent Component)? played;
            if (interior || tank == null)
                played = _audio.PlayGlobal(sound, Filter.Local(), false, audioParams);
            else
                played = _audio.PlayEntity(sound, Filter.Local(), tank.Value, false, audioParams);

            if (played is not { } result)
                return;

            loop.Stream = result.Entity;
            loop.Comp = result.Component;
            return;
        }

        // Высоту звука движок менять на лету не даёт (Access на AudioComponent): она задаётся при запуске петли,
        // а обороты слышны по перекрёстному затуханию слоёв холостого хода и нагрузки.
        _audio.SetVolume(loop.Stream, volume, loop.Comp);
    }

    private void StopLoop(Loop loop)
    {
        if (loop.Stream != null)
            _audio.Stop(loop.Stream);

        loop.Stream = null;
        loop.Comp = null;
        loop.Gain = 0f;
    }

    private void StopSet(LoopSet set)
    {
        foreach (var loop in set.Loops)
        {
            StopLoop(loop);
        }

        set.TurretMoving = false;
        set.TurretWasFast = false;
    }
}
