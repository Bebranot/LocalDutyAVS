// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Audio;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
using Content.Shared.Physics;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Turret;

/// <summary>
/// Серверная координация выброса стреляных гильз (ПКТМ, Корд) и металлических поддонов (2А46М-5 125 мм).
/// Вычисляет точку и направление выброса в мировой системе танка/башни (никогда не на карте интерьера),
/// проверяет выход за контур корпуса и препятствия лучом, рассылает лёгкую клиентскую анимацию дуги
/// и для 125 мм поддона спавнит реальный предмет в точке приземления.
/// </summary>
public sealed class DutyTankCasingEjectionSystem : EntitySystem
{
    private const float WallStopPadding = 0.16f;
    private const float HullClearancePadding = 0.28f;
    private const float MinTruncatedFlightSeconds = 0.14f;
    private const float LandSoundRange = 12f;

    private static readonly Box2 DefaultHullBounds = new(-1.1f, -1.7f, 1.1f, 1.7f);
    private static readonly ProtoId<TagPrototype> TrashTag = "Trash";

    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;

    private readonly List<PendingStub> _pendingStubs = new();
    private readonly List<PendingLanding> _pendingLandings = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextSoundAt = new();

    private readonly record struct PendingStub(
        TimeSpan At,
        EntityUid Tank,
        EntityUid Cannon,
        DutyTankCasingEjectorComponent Snapshot);

    private readonly record struct PendingLanding(
        TimeSpan At,
        MapId MapId,
        Vector2 EndPos,
        Angle EndAngle,
        EntProtoId? SpawnProto,
        SoundSpecifier? LandSound,
        float LandVolume,
        float LandPitch);

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);
        SubscribeLocalEvent<DutyTankCasingEjectorComponent, ComponentShutdown>(OnEjectorShutdown);
        SubscribeLocalEvent<DutyTankCasingEjectorComponent, EntityTerminatingEvent>(OnEjectorTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _pendingStubs.Clear();
        _pendingLandings.Clear();
        _nextSoundAt.Clear();
    }

    private void OnEjectorShutdown(Entity<DutyTankCasingEjectorComponent> ent, ref ComponentShutdown args)
    {
        _nextSoundAt.Remove(ent.Owner);
    }

    private void OnEjectorTerminating(Entity<DutyTankCasingEjectorComponent> ent, ref EntityTerminatingEvent args)
    {
        _nextSoundAt.Remove(ent.Owner);
    }

    private void OnCannonFired(ref DutyTankCannonFiredEvent args)
    {
        var tank = args.Tank;
        var cannon = args.Cannon;

        if (!Exists(tank) || TerminatingOrDeleted(tank) ||
            !Exists(cannon) || TerminatingOrDeleted(cannon))
        {
            return;
        }

        if (!TryComp(cannon, out DutyTankCasingEjectorComponent? ejector) ||
            ejector.Mode != DutyTankCasingEjectMode.PersistentEntity)
        {
            return;
        }

        // Сохраняем снимок настроек, чтобы выброс поддона прошёл ровно через StubDelay (1.1 с),
        // синхронно с аудиослоем StubEject в DutyTankCombatAudioSystem.
        _pendingStubs.Add(new PendingStub(
            _timing.CurTime + DutyTankCombatAudioSystem.StubDelay,
            tank,
            cannon,
            CloneSettings(ejector)));
    }

    /// <summary>
    /// Мгновенный выброс лёгкой визуальной гильзы для пулемётов (ПКТМ / Корд).
    /// Вызывается из точечного перехвата в <c>GunSystem.Shoot</c> только при реальном выстреле.
    /// </summary>
    public bool TryEjectVisual(EntityUid weapon)
    {
        if (!Exists(weapon) || TerminatingOrDeleted(weapon))
            return false;

        if (!TryComp(weapon, out DutyTankCasingEjectorComponent? ejector) ||
            ejector.Mode != DutyTankCasingEjectMode.VisualOnly)
        {
            return false;
        }

        return ExecuteEjection(weapon, expectedTank: null, ejector);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        for (var i = _pendingStubs.Count - 1; i >= 0; i--)
        {
            var stub = _pendingStubs[i];
            if (now < stub.At)
                continue;

            _pendingStubs.RemoveAt(i);

            if (!Exists(stub.Tank) || TerminatingOrDeleted(stub.Tank) ||
                !Exists(stub.Cannon) || TerminatingOrDeleted(stub.Cannon))
            {
                continue;
            }

            ExecuteEjection(stub.Cannon, stub.Tank, stub.Snapshot);
        }

        for (var i = _pendingLandings.Count - 1; i >= 0; i--)
        {
            var landing = _pendingLandings[i];
            if (now < landing.At)
                continue;

            _pendingLandings.RemoveAt(i);
            CompleteLanding(landing);
        }
    }

    private bool ExecuteEjection(EntityUid weapon, EntityUid? expectedTank, DutyTankCasingEjectorComponent cfg)
    {
        if (!TryComp(weapon, out VehicleTurretComponent? turret))
            return false;

        if (!_turret.TryGetVehicle(weapon, out var tank) ||
            !Exists(tank) || TerminatingOrDeleted(tank))
        {
            return false;
        }

        if (expectedTank != null && tank != expectedTank.Value)
            return false;

        if (!TryGetAnchorWorldPose(weapon, turret, tank, out var anchorMap, out var anchorWorldRot))
            return false;

        if (anchorMap.MapId == MapId.Nullspace ||
            !float.IsFinite(anchorMap.Position.X) ||
            !float.IsFinite(anchorMap.Position.Y))
        {
            return false;
        }

        var localDir = cfg.LocalDirection;
        if (localDir.LengthSquared() < 1e-5f)
            localDir = Vector2.UnitX;
        else
            localDir = Vector2.Normalize(localDir);

        var startPos = anchorMap.Position + anchorWorldRot.RotateVec(cfg.LocalOffset);
        if (!float.IsFinite(startPos.X) || !float.IsFinite(startPos.Y))
            return false;

        var baseWorldAngle = anchorWorldRot.RotateVec(localDir).ToWorldAngle();
        var spreadRad = MathHelper.DegreesToRadians(MathF.Max(0f, cfg.SpreadDegrees));
        var ejectAngle = baseWorldAngle + new Angle(_random.NextFloat(-spreadRad, spreadRad));
        var dir = ejectAngle.ToWorldVec();
        if (dir.LengthSquared() < 1e-5f)
            return false;
        dir = Vector2.Normalize(dir);

        var minDist = MathF.Max(0.1f, cfg.MinDistance);
        var maxDist = MathF.Max(minDist, cfg.MaxDistance);
        var desiredDist = _random.NextFloat(minDist, maxDist);

        // Гарантируем выход за контур корпуса танка, если путь не перекрыт стеной.
        var hullExitDist = ComputeHullClearanceDistance(tank, startPos, dir);
        if (hullExitDist > desiredDist)
            desiredDist = MathF.Min(hullExitDist, maxDist);

        var hitWall = false;
        var finalDist = desiredDist;
        var ray = new CollisionRay(startPos, dir, (int) CollisionGroup.Impassable);
        var closestHit = float.MaxValue;
        foreach (var result in _physics.IntersectRay(anchorMap.MapId, ray, desiredDist, ignoredEnt: tank, returnOnFirstHit: false))
        {
            if (result.HitEntity == tank || result.HitEntity == weapon)
                continue;

            if (result.Distance < closestHit)
                closestHit = result.Distance;
        }

        if (closestHit < desiredDist)
        {
            hitWall = true;
            finalDist = MathF.Max(0f, closestHit - WallStopPadding);
        }

        var endPos = startPos + dir * finalDist;
        if (!float.IsFinite(endPos.X) || !float.IsFinite(endPos.Y))
            return false;

        var distFraction = desiredDist > 0.001f ? Math.Clamp(finalDist / desiredDist, 0f, 1f) : 0f;
        var baseDuration = MathF.Max(0.1f, cfg.FlightDuration);
        var flightDuration = hitWall
            ? MathF.Max(MinTruncatedFlightSeconds, baseDuration * MathF.Max(0.35f, distFraction))
            : baseDuration * _random.NextFloat(0.9f, 1.12f);

        var arcHeight = hitWall
            ? cfg.ArcHeight * MathF.Max(0.4f, distFraction)
            : cfg.ArcHeight * _random.NextFloat(0.9f, 1.15f);

        var startAngle = _random.NextAngle();
        var spinSign = _random.Prob(0.5f) ? 1f : -1f;
        var spinRate = spinSign * cfg.SpinSpeed * _random.NextFloat(0.75f, 1.25f);
        var endAngle = (startAngle + new Angle(spinRate * flightDuration)).Reduced();

        var linger = cfg.Mode == DutyTankCasingEjectMode.PersistentEntity
            ? 0f
            : MathF.Max(0f, cfg.LingerDuration);

        var ev = new DutyTankCasingEjectedEvent
        {
            MapId = anchorMap.MapId,
            StartPos = startPos,
            EndPos = endPos,
            StartAngle = startAngle,
            EndAngle = endAngle,
            SpinRate = spinRate,
            ArcHeight = arcHeight,
            FlightDuration = flightDuration,
            LingerDuration = linger,
            RsiPath = cfg.VisualRsi,
            RsiState = cfg.VisualState,
            Scale = cfg.VisualScale,
            Color = cfg.VisualColor,
            HitWall = hitWall,
        };

        RaiseNetworkEvent(ev, Filter.Pvs(tank, entityManager: EntityManager));

        var spawnProto = cfg.Mode == DutyTankCasingEjectMode.PersistentEntity ? cfg.SpawnProto : null;
        SoundSpecifier? landSound = null;
        var landPitch = 1f;
        if (cfg.LandSound != null)
        {
            var now = _timing.CurTime;
            var canPlay = cfg.SoundCooldown <= 0f ||
                          !_nextSoundAt.TryGetValue(weapon, out var nextAt) ||
                          now >= nextAt;
            if (canPlay)
            {
                landSound = cfg.LandSound;
                landPitch = _random.NextFloat(cfg.LandMinPitch, MathF.Max(cfg.LandMinPitch, cfg.LandMaxPitch));
                if (cfg.SoundCooldown > 0f)
                    _nextSoundAt[weapon] = now + TimeSpan.FromSeconds(cfg.SoundCooldown);
            }
        }

        if (spawnProto != null || landSound != null)
        {
            _pendingLandings.Add(new PendingLanding(
                _timing.CurTime + TimeSpan.FromSeconds(flightDuration),
                anchorMap.MapId,
                endPos,
                endAngle,
                spawnProto,
                landSound,
                cfg.LandVolume,
                landPitch));
        }

        return true;
    }

    private void CompleteLanding(PendingLanding landing)
    {
        if (!_maps.MapExists(landing.MapId))
            return;

        var endMap = new MapCoordinates(landing.EndPos, landing.MapId);
        EntityCoordinates spawnCoords;
        if (_maps.TryFindGridAt(endMap, out var gridUid, out _))
            spawnCoords = _maps.MapToGrid(gridUid, endMap);
        else
            spawnCoords = new EntityCoordinates(_maps.GetMapOrInvalid(landing.MapId), landing.EndPos);

        if (!spawnCoords.IsValid(EntityManager))
            return;

        if (landing.SpawnProto is { } proto)
        {
            var stub = Spawn(proto, spawnCoords);
            _transform.SetWorldRotation(stub, landing.EndAngle);
            _tags.AddTag(stub, TrashTag);

            if (landing.LandSound != null)
            {
                _audio.PlayPvs(landing.LandSound, stub, AudioParams.Default
                    .WithVolume(landing.LandVolume)
                    .WithPitchScale(landing.LandPitch)
                    .WithMaxDistance(LandSoundRange)
                    .WithReferenceDistance(2f));
            }
        }
        else if (landing.LandSound != null)
        {
            _audio.PlayPvs(landing.LandSound, spawnCoords, AudioParams.Default
                .WithVolume(landing.LandVolume)
                .WithPitchScale(landing.LandPitch)
                .WithMaxDistance(LandSoundRange)
                .WithReferenceDistance(2f));
        }
    }

    private bool TryGetAnchorWorldPose(
        EntityUid weapon,
        VehicleTurretComponent turret,
        EntityUid vehicle,
        out MapCoordinates anchorMap,
        out Angle anchorWorldRot)
    {
        anchorMap = MapCoordinates.Nullspace;
        anchorWorldRot = Angle.Zero;

        _turret.TryGetAnchorTurret(weapon, turret, out _, out var anchorTurret);

        var vehicleRot = _transform.GetWorldRotation(vehicle);
        var baseFacing = _turret.GetVehicleFacingAngle(vehicle, vehicleRot);
        var anchorFacing = _turret.GetOffsetFacing(anchorTurret, anchorTurret, vehicleRot, baseFacing);
        var anchorLocalOffset = _turret.GetAnchorLocalOffset(anchorTurret, anchorFacing, vehicleRot);
        var localRot = anchorTurret.RotateToCursor ? anchorTurret.WorldRotation : Angle.Zero;

        anchorMap = _transform.ToMapCoordinates(new EntityCoordinates(vehicle, anchorLocalOffset));
        anchorWorldRot = (vehicleRot + localRot).Reduced();
        return true;
    }

    /// <summary>
    /// Возвращает расстояние до выхода из увеличенного локального прямоугольника корпуса танка,
    /// чтобы гильзы и поддоны при отсутствии стены гарантированно приземлялись снаружи.
    /// </summary>
    private float ComputeHullClearanceDistance(EntityUid tank, Vector2 startWorld, Vector2 dirWorld)
    {
        var hullBounds = GetHullLocalBounds(tank).Enlarged(HullClearancePadding);
        var tankPos = _transform.GetWorldPosition(tank);
        var invRot = -_transform.GetWorldRotation(tank);

        var localStart = invRot.RotateVec(startWorld - tankPos);
        var localDir = invRot.RotateVec(dirWorld);

        var tMin = float.NegativeInfinity;
        var tMax = float.PositiveInfinity;

        if (!SlabIntersect(localStart.X, localDir.X, hullBounds.Left, hullBounds.Right, ref tMin, ref tMax))
            return 0f;

        if (!SlabIntersect(localStart.Y, localDir.Y, hullBounds.Bottom, hullBounds.Top, ref tMin, ref tMax))
            return 0f;

        if (tMax <= 0f)
            return 0f;

        return tMax + 0.05f;
    }

    private Box2 GetHullLocalBounds(EntityUid tank)
    {
        if (!TryComp(tank, out FixturesComponent? fixtures))
            return DefaultHullBounds;

        var first = true;
        var bounds = DefaultHullBounds;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            for (var i = 0; i < fixture.Shape.ChildCount; i++)
            {
                var aabb = fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, i);
                if (first)
                {
                    bounds = aabb;
                    first = false;
                }
                else
                {
                    bounds = bounds.Union(aabb);
                }
            }
        }

        return bounds;
    }

    private static bool SlabIntersect(
        float origin,
        float dir,
        float min,
        float max,
        ref float tMin,
        ref float tMax)
    {
        if (MathF.Abs(dir) < 1e-5f)
            return origin >= min && origin <= max;

        var inv = 1f / dir;
        var t1 = (min - origin) * inv;
        var t2 = (max - origin) * inv;
        if (t1 > t2)
            (t1, t2) = (t2, t1);

        if (t1 > tMin)
            tMin = t1;
        if (t2 < tMax)
            tMax = t2;

        return tMin <= tMax;
    }

    private static DutyTankCasingEjectorComponent CloneSettings(DutyTankCasingEjectorComponent src)
    {
        return new DutyTankCasingEjectorComponent
        {
            SuppressDefaultEject = src.SuppressDefaultEject,
            Mode = src.Mode,
            SpawnProto = src.SpawnProto,
            VisualRsi = src.VisualRsi,
            VisualState = src.VisualState,
            VisualScale = src.VisualScale,
            VisualColor = src.VisualColor,
            LocalOffset = src.LocalOffset,
            LocalDirection = src.LocalDirection,
            SpreadDegrees = src.SpreadDegrees,
            MinDistance = src.MinDistance,
            MaxDistance = src.MaxDistance,
            ArcHeight = src.ArcHeight,
            FlightDuration = src.FlightDuration,
            SpinSpeed = src.SpinSpeed,
            LingerDuration = src.LingerDuration,
            LandSound = src.LandSound,
            LandVolume = src.LandVolume,
            LandMinPitch = src.LandMinPitch,
            LandMaxPitch = src.LandMaxPitch,
            SoundCooldown = src.SoundCooldown,
        };
    }
}
