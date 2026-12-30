using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client.Movement.Systems;
using Content.Client.Weapons.Ranged.Systems;
using Content.Client._RMC14.Vehicle;
using Content.Shared.Camera;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Movement.Components;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._RMC14.Vehicle.Hardpoint;

public sealed class VehicleGunnerCursorOffsetSystem : EntitySystem
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly ContentEyeSystem _contentEye = default!;
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, Vector2> _currentPositions = new();
    private readonly Dictionary<EntityUid, TimeSpan> _lastSampleTimes = new();
    private readonly List<EntityUid> _pruneBuffer = new();

    // CursorOffsetSpeed исторически задан «за вызов» при ~60 Гц; пересчитываем в «за секунду».
    private const float ReferenceRate = 60f;
    private const float MaxStepSeconds = 0.1f;
    private const float EdgeOffset = 0.9f;

    public override void Initialize()
    {
        UpdatesBefore.Add(typeof(VehicleTurretInputSystem));
        UpdatesBefore.Add(typeof(GunSystem));
        SubscribeLocalEvent<VehicleGunnerViewUserComponent, GetEyeOffsetEvent>(OnGetEyeOffset);
    }

    public override void Update(float frameTime)
    {
        if (_player.LocalEntity is not { } user)
        {
            _currentPositions.Clear();
            _lastSampleTimes.Clear();
            return;
        }

        PruneOthers(user);

        if (!TryComp<VehicleGunnerViewUserComponent>(user, out var gunner) ||
            gunner.CursorMaxOffset <= 0f ||
            !TryComp<EyeComponent>(user, out var eye) ||
            (TryComp<VehicleViewToggleComponent>(user, out var toggle) && !toggle.IsOutside))
        {
            if (ForgetEntity(user) && TryComp<EyeComponent>(user, out var resetEye))
                _contentEye.UpdateEyeOffset((user, resetEye));
            return;
        }

        _contentEye.UpdateEyeOffset((user, eye));
    }

    private void OnGetEyeOffset(Entity<VehicleGunnerViewUserComponent> ent, ref GetEyeOffsetEvent args)
    {
        if (ent.Comp.CursorMaxOffset <= 0f ||
            (TryComp<VehicleViewToggleComponent>(ent.Owner, out var toggle) && !toggle.IsOutside))
        {
            ForgetEntity(ent.Owner);
            return;
        }

        var offset = OffsetAfterMouse(ent.Owner, ent.Comp);
        if (offset == null)
            return;

        args.Offset += offset.Value;
    }

    private bool ForgetEntity(EntityUid uid)
    {
        var removedPos = _currentPositions.Remove(uid);
        var removedTime = _lastSampleTimes.Remove(uid);
        return removedPos || removedTime;
    }

    /// <summary>Убирает записи всех сущностей, кроме локального игрока (сменил тело, сущность удалена).</summary>
    private void PruneOthers(EntityUid keep)
    {
        if (_currentPositions.Count == 0 && _lastSampleTimes.Count == 0)
            return;

        _pruneBuffer.Clear();
        foreach (var key in _currentPositions.Keys)
        {
            if (key != keep)
                _pruneBuffer.Add(key);
        }

        foreach (var key in _lastSampleTimes.Keys)
        {
            if (key != keep)
                _pruneBuffer.Add(key);
        }

        foreach (var key in _pruneBuffer)
        {
            ForgetEntity(key);
        }
    }

    private Vector2? OffsetAfterMouse(EntityUid uid, VehicleGunnerViewUserComponent component)
    {
        var mousePos = _inputManager.MouseScreenPosition;
        if (mousePos.Window == WindowId.Invalid)
            return _currentPositions.GetValueOrDefault(uid, Vector2.Zero);

        var screenSize = _clyde.MainWindow.Size;
        var minValue = MathF.Min(screenSize.X / 2f, screenSize.Y / 2f) * EdgeOffset;
        if (minValue <= 0f)
            return _currentPositions.GetValueOrDefault(uid, Vector2.Zero);

        var mouseNormalizedPos = new Vector2(
            -(mousePos.X - screenSize.X / 2f) / minValue,
            (mousePos.Y - screenSize.Y / 2f) / minValue);

        var eyeRotation = _eyeManager.CurrentEye.Rotation;
        var mouseActualRelativePos = Vector2.Transform(
            mouseNormalizedPos,
            System.Numerics.Quaternion.CreateFromAxisAngle(-System.Numerics.Vector3.UnitZ, (float) eyeRotation.Opposite().Theta));

        mouseActualRelativePos *= component.CursorMaxOffset;
        if (mouseActualRelativePos.Length() > component.CursorMaxOffset)
            mouseActualRelativePos = mouseActualRelativePos.Normalized() * component.CursorMaxOffset;

        // Шаг зависит от реального времени, а не от числа вызовов: событие приходит не раз в кадр.
        var now = _timing.RealTime;
        var dt = _lastSampleTimes.TryGetValue(uid, out var last)
            ? Math.Clamp((float) (now - last).TotalSeconds, 0f, MaxStepSeconds)
            : 1f / ReferenceRate;
        _lastSampleTimes[uid] = now;

        var current = _currentPositions.GetValueOrDefault(uid, Vector2.Zero);
        if (current != mouseActualRelativePos)
        {
            var maxStep = component.CursorOffsetSpeed * ReferenceRate * dt;
            var vectorOffset = mouseActualRelativePos - current;
            if (vectorOffset.Length() > maxStep)
                vectorOffset = vectorOffset.Normalized() * maxStep;

            current += vectorOffset;
            _currentPositions[uid] = current;
        }

        return current;
    }
}
