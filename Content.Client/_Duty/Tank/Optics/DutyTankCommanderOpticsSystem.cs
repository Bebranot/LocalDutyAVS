// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Movement.Systems;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared.Camera;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Optics;

/// <summary>
/// Клиентская часть командирской оптики: плавное дополнительное смещение камеры за курсором
/// поверх базового обзора наводчика/командира и регистрация ненавязчивого оверлея прицела.
/// </summary>
public sealed class DutyTankCommanderOpticsSystem : SharedDutyTankCommanderOpticsSystem
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly ContentEyeSystem _contentEye = default!;
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private const float ReferenceRate = 60f;
    private const float MaxStepSeconds = 0.1f;
    private const float EdgeOffset = 0.9f;

    private Vector2 _currentOffset;
    private TimeSpan _lastSampleTime;
    private EntityUid? _trackedUser;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, GetEyeOffsetEvent>(OnGetEyeOffset);
        _overlays.AddOverlay(new DutyTankCommanderOpticsOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay<DutyTankCommanderOpticsOverlay>();
        ResetOffset();
    }

    public override void Update(float frameTime)
    {
        if (!TryGetActiveOptics(out var user, out _))
        {
            if (_trackedUser != null || _currentOffset != Vector2.Zero)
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

        if (ent.Comp.Tank is { } tank && (TerminatingOrDeleted(tank) || !Modules.IsWorking(tank, DutyTankModule.Optics)))
        {
            ResetOffset();
            return;
        }

        args.Offset += ComputeCursorOffset(ent.Comp);
    }

    private Vector2 ComputeCursorOffset(DutyTankCommanderOpticsUserComponent comp)
    {
        var maxOffset = Math.Clamp(comp.ExtraCursorOffset, 0f, MaxExtraCursorOffset);
        var mousePos = _inputManager.MouseScreenPosition;
        if (mousePos.Window == WindowId.Invalid)
            return _currentOffset;

        var screenSize = _clyde.MainWindow.Size;
        var minValue = MathF.Min(screenSize.X / 2f, screenSize.Y / 2f) * EdgeOffset;
        if (minValue <= 0f)
            return _currentOffset;

        var normalized = new Vector2(
            -(mousePos.X - screenSize.X / 2f) / minValue,
            (mousePos.Y - screenSize.Y / 2f) / minValue);

        var eyeRotation = _eyeManager.CurrentEye.Rotation;
        var target = Vector2.Transform(
            normalized,
            System.Numerics.Quaternion.CreateFromAxisAngle(-Vector3.UnitZ, (float) eyeRotation.Opposite().Theta));

        target *= maxOffset;
        if (target.Length() > maxOffset)
            target = target.Normalized() * maxOffset;

        var now = _timing.RealTime;
        var dt = _lastSampleTime != TimeSpan.Zero
            ? Math.Clamp((float) (now - _lastSampleTime).TotalSeconds, 0f, MaxStepSeconds)
            : 1f / ReferenceRate;
        _lastSampleTime = now;

        if (_currentOffset != target)
        {
            var maxStep = Math.Max(0.05f, comp.CursorOffsetSpeed) * ReferenceRate * dt;
            var delta = target - _currentOffset;
            if (delta.Length() > maxStep)
                delta = delta.Normalized() * maxStep;

            _currentOffset += delta;
        }

        return _currentOffset;
    }

    private void ResetOffset()
    {
        _currentOffset = Vector2.Zero;
        _lastSampleTime = TimeSpan.Zero;
        _trackedUser = null;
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

        if (found.Tank is { } tank && (TerminatingOrDeleted(tank) || !Modules.IsWorking(tank, DutyTankModule.Optics)))
            return false;

        user = local;
        comp = found;
        return true;
    }
}
