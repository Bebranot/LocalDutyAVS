// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client._RMC14.Vehicle;
using Content.Client.Movement.Systems;
using Content.Client.Weapons.Ranged.Systems;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Camera;
using Content.Shared.GameTicking;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Optics;

/// <summary>Снимок состояния прицела наводчика для отрисовки оверлея Сосна-У.</summary>
public readonly record struct DutyTankGunnerSightTelemetry(
    string WeaponLabelKey,
    bool HasBarrelPoint,
    Vector2 BarrelScreenPos,
    float RangeMeters,
    bool Aligned,
    float OpticsHealthFraction,
    bool IsDegraded,
    Vector2 DisturbanceScreenOffset);

/// <summary>
/// Клиентская система прицела наводчика (Сосна-У):
/// совмещает смещение за курсором с выносом камеры вдоль оси выбранного ствола башни,
/// обновляет смещение глаза ДО наведения башни и стрельбы, обрабатывает возмущения от боя
/// и передаёт живые данные на оверлей прицела. Полностью независима от командирской оптики.
/// </summary>
public sealed class DutyTankGunnerOpticsSystem : SharedDutyTankGunnerOpticsSystem
{
    private const float AlignmentToleranceDegrees = 2.0f;
    private const float MaxDisturbanceDurationSeconds = 1.5f;

    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly ContentEyeSystem _contentEye = default!;
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly VehicleTurretSystem _turret = default!;
    [Dependency] private readonly VehicleTurretVisualSystem _turretVisual = default!;

    private Vector2 _currentOffset;
    private TimeSpan _lastSampleTime;
    private EntityUid? _trackedUser;

    private TimeSpan _disturbanceStart;
    private TimeSpan _disturbanceEnd;
    private float _disturbanceIntensity;

    public override void Initialize()
    {
        base.Initialize();

        // Смещение камеры должно применяться до расчёта наведения башни и выстрела.
        UpdatesBefore.Add(typeof(VehicleTurretInputSystem));
        UpdatesBefore.Add(typeof(GunSystem));

        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, GetEyeOffsetEvent>(OnGetEyeOffset);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, DutyTankOpticsDisturbanceEvent>(OnDisturbanceUser);
        SubscribeLocalEvent<DutyTankOpticsDisturbanceEvent>(OnDisturbanceBroadcast);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnLocalPlayerDetached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        _overlays.AddOverlay(new DutyTankGunnerOpticsOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay<DutyTankGunnerOpticsOverlay>();
        ResetState();
    }

    private void OnLocalPlayerDetached(LocalPlayerDetachedEvent args)
    {
        var prev = _trackedUser;
        ResetState();
        if (prev is { } prevUid && TryComp<EyeComponent>(prevUid, out var prevEye))
            _contentEye.UpdateEyeOffset((prevUid, prevEye));
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        ResetState();
    }

    private void OnDisturbanceUser(Entity<DutyTankGunnerOpticsUserComponent> ent, ref DutyTankOpticsDisturbanceEvent args)
    {
        if (_player.LocalEntity != ent.Owner || !ent.Comp.Active || ent.Comp.Tank != args.Tank)
            return;

        TriggerDisturbance(args.Intensity, args.Duration);
    }

    private void OnDisturbanceBroadcast(ref DutyTankOpticsDisturbanceEvent args)
    {
        if (!TryGetActiveOptics(out _, out var comp) || comp.Tank != args.Tank)
            return;

        TriggerDisturbance(args.Intensity, args.Duration);
    }

    private void TriggerDisturbance(float intensity, float duration)
    {
        var clampedIntensity = Math.Clamp(intensity, 0f, 1f);
        var clampedDuration = Math.Clamp(duration, 0.05f, MaxDisturbanceDurationSeconds);
        if (clampedIntensity <= 0.01f)
            return;

        var now = _timing.RealTime;
        var current = DutyTankOpticsClientHelper.EvaluateDisturbance(now, _disturbanceStart, _disturbanceEnd, _disturbanceIntensity);
        if (clampedIntensity < current && now < _disturbanceEnd)
            return;

        _disturbanceStart = now;
        _disturbanceEnd = now + TimeSpan.FromSeconds(clampedDuration);
        _disturbanceIntensity = clampedIntensity;
    }

    public override void Update(float frameTime)
    {
        if (!TryGetActiveOptics(out var user, out _))
        {
            if (_trackedUser != null || _currentOffset != Vector2.Zero || _disturbanceIntensity > 0f)
            {
                var prev = _trackedUser;
                ResetState();
                if (prev is { } prevUid && TryComp<EyeComponent>(prevUid, out var prevEye))
                    _contentEye.UpdateEyeOffset((prevUid, prevEye));
            }

            return;
        }

        _trackedUser = user;
        if (TryComp<EyeComponent>(user, out var eye))
            _contentEye.UpdateEyeOffset((user, eye));
    }

    protected override void OnViewToggled(Entity<DutyTankGunnerOpticsUserComponent> ent, ref VehicleViewToggledEvent args)
    {
        if (!args.IsOutside && ent.Owner == _player.LocalEntity)
            ResetState();

        base.OnViewToggled(ent, ref args);
    }

    private void OnGetEyeOffset(Entity<DutyTankGunnerOpticsUserComponent> ent, ref GetEyeOffsetEvent args)
    {
        if (ent.Owner != _player.LocalEntity || !ent.Comp.Active || !IsOutsideView(ent.Owner))
        {
            ResetState();
            return;
        }

        if (ent.Comp.Tank is { } tank && !DutyTankOpticsShared.IsOpticsUsable(tank, EntityManager, Modules))
        {
            ResetState();
            return;
        }

        var desired = ComputeTargetOffset(ent.Owner, ent.Comp);
        _currentOffset = DutyTankOpticsClientHelper.StepTowards(
            _currentOffset,
            desired,
            ent.Comp.CursorOffsetSpeed,
            ref _lastSampleTime,
            _timing.RealTime);

        var disturbance = DutyTankOpticsClientHelper.EvaluateDisturbance(
            _timing.RealTime,
            _disturbanceStart,
            _disturbanceEnd,
            _disturbanceIntensity);
        var disturbanceOffset = DutyTankOpticsClientHelper.ComputeDisturbanceWave(
            _timing.RealTime,
            disturbance * DutyTankOpticsClientHelper.MaxDisturbanceWorldOffset);

        args.Offset += _currentOffset + disturbanceOffset;
    }

    private Vector2 ComputeTargetOffset(EntityUid user, DutyTankGunnerOpticsUserComponent comp)
    {
        var maxCursor = Math.Clamp(comp.ExtraCursorOffset, 0f, DutyTankOpticsShared.MaxGunnerCursorOffset);
        var cursorOffset = DutyTankOpticsClientHelper.ComputeCursorTargetOffset(
            _clyde,
            _eyeManager,
            _inputManager,
            maxCursor,
            _currentOffset);

        var barrelLead = Vector2.Zero;
        if (TryComp<VehicleWeaponsOperatorComponent>(user, out var op) &&
            op.SelectedWeapon is { } weapon &&
            TryGetBarrelDirection(weapon, out var barrelDir))
        {
            var leadDist = HasComp<DutyTankCannonComponent>(weapon)
                ? Math.Clamp(comp.BarrelLeadCannon, 0f, DutyTankOpticsShared.MaxGunnerBarrelLead)
                : Math.Clamp(comp.BarrelLeadSecondary, 0f, DutyTankOpticsShared.MaxGunnerBarrelLead);

            barrelLead = barrelDir * leadDist;
        }

        var combined = cursorOffset + barrelLead;
        var maxTotal = Math.Clamp(comp.MaxTotalOffset, 0f, DutyTankOpticsShared.MaxGunnerTotalOffset);
        if (combined.Length() > maxTotal)
            combined = combined.Normalized() * maxTotal;

        return combined;
    }

    private bool TryGetBarrelDirection(EntityUid weapon, out Vector2 direction)
    {
        direction = Vector2.Zero;
        if (TerminatingOrDeleted(weapon))
            return false;

        if (!_turretVisual.TryGetRenderedPose(weapon, out _, out var renderedRot))
        {
            if (!_turret.TryGetTurretPose(weapon, out _, out renderedRot))
                return false;
        }

        direction = renderedRot.ToWorldVec();
        return direction.LengthSquared() > 0.0001f;
    }

    private void ResetState()
    {
        _currentOffset = Vector2.Zero;
        _lastSampleTime = TimeSpan.Zero;
        _trackedUser = null;
        _disturbanceStart = TimeSpan.Zero;
        _disturbanceEnd = TimeSpan.Zero;
        _disturbanceIntensity = 0f;
    }

    /// <summary>Возвращает активного наводчика и его параметры, если прицел реально работает на внешний обзор.</summary>
    public bool TryGetActiveOptics(out EntityUid user, out DutyTankGunnerOpticsUserComponent comp)
    {
        user = EntityUid.Invalid;
        comp = default!;

        if (_player.LocalEntity is not { } local)
            return false;

        if (!TryComp<DutyTankGunnerOpticsUserComponent>(local, out var found) ||
            !found.Active ||
            !IsOutsideView(local) ||
            !MobState.IsAlive(local))
        {
            return false;
        }

        if (found.Tank is { } tank && !DutyTankOpticsShared.IsOpticsUsable(tank, EntityManager, Modules))
            return false;

        user = local;
        comp = found;
        return true;
    }

    /// <summary>Возвращает данные о выбранном оружии, дальности, соосности ствола и состоянии оптики для оверлея.</summary>
    public bool TryGetSightTelemetry(out DutyTankGunnerSightTelemetry telemetry)
    {
        telemetry = default;

        if (!TryGetActiveOptics(out var user, out var comp) || comp.Tank is not { } tank)
            return false;

        var healthFraction = Modules.GetFraction(tank, DutyTankModule.Optics);
        var isDegraded = healthFraction < DutyTankOpticsShared.DegradedOpticsThreshold;

        var now = _timing.RealTime;
        var disturbance = DutyTankOpticsClientHelper.EvaluateDisturbance(now, _disturbanceStart, _disturbanceEnd, _disturbanceIntensity);
        var disturbancePx = DutyTankOpticsClientHelper.ComputeDisturbanceWave(
            now,
            disturbance * DutyTankOpticsClientHelper.MaxDisturbanceScreenPixels);

        var weaponKey = "duty-tank-gunner-optics-hud-weapon-none";
        var hasBarrelPoint = false;
        var barrelScreenPos = Vector2.Zero;
        var rangeMeters = 0f;
        var aligned = false;

        if (TryComp<VehicleWeaponsOperatorComponent>(user, out var op) &&
            op.SelectedWeapon is { } weapon &&
            !TerminatingOrDeleted(weapon))
        {
            weaponKey = ResolveWeaponLabelKey(weapon);

            var hasPose = _turretVisual.TryGetRenderedPose(weapon, out var originCoords, out var barrelRot);
            if (!hasPose)
                hasPose = _turret.TryGetTurretPose(weapon, out originCoords, out barrelRot);

            if (hasPose)
            {
                var originMap = _transform.ToMapCoordinates(originCoords);
                var cursorMap = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);
                if (cursorMap.MapId == originMap.MapId && cursorMap.MapId != MapId.Nullspace)
                {
                    var toCursor = cursorMap.Position - originMap.Position;
                    var dist = toCursor.Length();
                    if (dist > 0.25f)
                    {
                        var barrelDir = barrelRot.ToWorldVec();
                        var forwardDist = MathF.Max(1.0f, Vector2.Dot(toCursor, barrelDir));
                        var aimWorld = originMap.Position + barrelDir * forwardDist;
                        barrelScreenPos = _eyeManager.WorldToScreen(aimWorld);
                        hasBarrelPoint = true;
                        rangeMeters = dist;

                        var desiredAngle = toCursor.ToWorldAngle();
                        var deltaDeg = MathF.Abs((float) Angle.ShortestDistance(barrelRot, desiredAngle).Degrees);
                        aligned = deltaDeg <= AlignmentToleranceDegrees;
                    }
                }
            }
        }

        telemetry = new DutyTankGunnerSightTelemetry(
            weaponKey,
            hasBarrelPoint,
            barrelScreenPos,
            rangeMeters,
            aligned,
            healthFraction,
            isDegraded,
            disturbancePx);
        return true;
    }

    private string ResolveWeaponLabelKey(EntityUid weapon)
    {
        if (TryComp<MetaDataComponent>(weapon, out var meta) && meta.EntityPrototype?.ID is { } protoId)
        {
            if (protoId.Contains("APFSDS", StringComparison.OrdinalIgnoreCase))
                return "duty-tank-gunner-optics-hud-weapon-apfsds";
            if (protoId.Contains("HEFrag", StringComparison.OrdinalIgnoreCase))
                return "duty-tank-gunner-optics-hud-weapon-he";
            if (protoId.Contains("HEAT", StringComparison.OrdinalIgnoreCase))
                return "duty-tank-gunner-optics-hud-weapon-heat";
            if (protoId.Contains("PKT", StringComparison.OrdinalIgnoreCase))
                return "duty-tank-gunner-optics-hud-weapon-pkt";
            if (protoId.Contains("Kord", StringComparison.OrdinalIgnoreCase))
                return "duty-tank-gunner-optics-hud-weapon-kord";
        }

        return HasComp<DutyTankCannonComponent>(weapon)
            ? "duty-tank-gunner-optics-hud-weapon-cannon"
            : "duty-tank-gunner-optics-hud-weapon-pkt";
    }
}
