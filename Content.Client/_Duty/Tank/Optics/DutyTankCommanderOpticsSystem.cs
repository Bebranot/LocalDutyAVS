// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Movement.Systems;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared.Camera;
using Content.Shared.GameTicking;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Optics;

/// <summary>
/// Клиентская часть командирской оптики: плавное дополнительное смещение камеры за курсором
/// поверх базового обзора наводчика/командира и регистрация ненавязчивого оверлея прицела.
/// </summary>
public sealed class DutyTankCommanderOpticsSystem : SharedDutyTankCommanderOpticsSystem
{
    private const float MaxDisturbanceDurationSeconds = 1.5f;

    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly ContentEyeSystem _contentEye = default!;
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private Vector2 _currentOffset;
    private TimeSpan _lastSampleTime;
    private EntityUid? _trackedUser;
    private TimeSpan _disturbanceStart;
    private TimeSpan _disturbanceEnd;
    private float _disturbanceIntensity;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, GetEyeOffsetEvent>(OnGetEyeOffset);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, DutyTankOpticsDisturbanceEvent>(OnDisturbanceUser);
        SubscribeLocalEvent<DutyTankOpticsDisturbanceEvent>(OnDisturbanceBroadcast);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnLocalPlayerDetached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        _overlays.AddOverlay(new DutyTankCommanderOpticsOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay<DutyTankCommanderOpticsOverlay>();
        ResetOffset();
    }

    private void OnLocalPlayerDetached(LocalPlayerDetachedEvent args)
    {
        var prev = _trackedUser;
        ResetOffset();
        if (prev is { } prevUid && TryComp<EyeComponent>(prevUid, out var prevEye))
            _contentEye.UpdateEyeOffset((prevUid, prevEye));
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        ResetOffset();
    }

    private void OnDisturbanceUser(Entity<DutyTankCommanderOpticsUserComponent> ent, ref DutyTankOpticsDisturbanceEvent args)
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
                ResetOffset();
                if (prev is { } prevUid && TryComp<EyeComponent>(prevUid, out var prevEye))
                    _contentEye.UpdateEyeOffset((prevUid, prevEye));
            }

            return;
        }

        _trackedUser = user;
        if (TryComp<EyeComponent>(user, out var eye))
            _contentEye.UpdateEyeOffset((user, eye));
    }

    private void OnGetEyeOffset(Entity<DutyTankCommanderOpticsUserComponent> ent, ref GetEyeOffsetEvent args)
    {
        if (!ent.Comp.Active || !IsOutsideView(ent.Owner) || ent.Comp.ExtraCursorOffset <= 0f)
        {
            ResetOffset();
            return;
        }

        if (ent.Comp.Tank is { } tank && !DutyTankOpticsShared.IsOpticsUsable(tank, EntityManager, Modules))
        {
            ResetOffset();
            return;
        }

        var maxOffset = Math.Clamp(ent.Comp.ExtraCursorOffset, 0f, MaxExtraCursorOffset);
        var target = DutyTankOpticsClientHelper.ComputeCursorTargetOffset(
            _clyde,
            _eyeManager,
            _inputManager,
            maxOffset,
            _currentOffset);
        _currentOffset = DutyTankOpticsClientHelper.StepTowards(
            _currentOffset,
            target,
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

    private void ResetOffset()
    {
        _currentOffset = Vector2.Zero;
        _lastSampleTime = TimeSpan.Zero;
        _trackedUser = null;
        _disturbanceStart = TimeSpan.Zero;
        _disturbanceEnd = TimeSpan.Zero;
        _disturbanceIntensity = 0f;
    }

    /// <summary>Возвращает активного командира и параметры оптики, если она сейчас реально работает на внешний обзор.</summary>
    public bool TryGetActiveOptics(out EntityUid user, out DutyTankCommanderOpticsUserComponent comp)
    {
        user = EntityUid.Invalid;
        comp = default!;

        if (_player.LocalEntity is not { } local)
            return false;

        if (!TryComp<DutyTankCommanderOpticsUserComponent>(local, out var found) ||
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
}
