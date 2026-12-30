// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Optics;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Shared.Map;

namespace Content.Client._Duty.Tank.Optics;

/// <summary>
/// Общая клиентская математика смещения камеры за курсором и ограниченного затухающего импульса возмущения прицела.
/// </summary>
internal static class DutyTankOpticsClientHelper
{
    public const float ReferenceRate = 60f;
    public const float MaxStepSeconds = 0.1f;
    public const float EdgeOffset = 0.9f;

    /// <summary>Максимальное смещение камеры при возмущении прицела (тайлы).</summary>
    public const float MaxDisturbanceWorldOffset = 0.35f;

    /// <summary>Максимальное смещение сетки на экране при возмущении (пиксели при масштабе 1x).</summary>
    public const float MaxDisturbanceScreenPixels = 5f;

    public static Vector2 ComputeCursorTargetOffset(
        IClyde clyde,
        IEyeManager eyeManager,
        IInputManager inputManager,
        float maxOffset,
        Vector2 fallback)
    {
        if (maxOffset <= 0f)
            return Vector2.Zero;

        var mousePos = inputManager.MouseScreenPosition;
        if (mousePos.Window == WindowId.Invalid)
            return fallback;

        var screenSize = clyde.MainWindow.Size;
        var minValue = MathF.Min(screenSize.X / 2f, screenSize.Y / 2f) * EdgeOffset;
        if (minValue <= 0f)
            return fallback;

        var normalized = new Vector2(
            -(mousePos.X - screenSize.X / 2f) / minValue,
            (mousePos.Y - screenSize.Y / 2f) / minValue);

        var eyeRotation = eyeManager.CurrentEye.Rotation;
        var target = Vector2.Transform(
            normalized,
            System.Numerics.Quaternion.CreateFromAxisAngle(-Vector3.UnitZ, (float) eyeRotation.Opposite().Theta));

        target *= maxOffset;
        if (target.Length() > maxOffset)
            target = target.Normalized() * maxOffset;

        return target;
    }

    public static Vector2 StepTowards(
        Vector2 current,
        Vector2 target,
        float speed,
        ref TimeSpan lastSampleTime,
        TimeSpan now)
    {
        var dt = lastSampleTime != TimeSpan.Zero
            ? Math.Clamp((float) (now - lastSampleTime).TotalSeconds, 0f, MaxStepSeconds)
            : 1f / ReferenceRate;
        lastSampleTime = now;

        if (current == target)
            return current;

        var maxStep = Math.Max(DutyTankOpticsShared.MinCursorOffsetSpeed, speed) * ReferenceRate * dt;
        var delta = target - current;
        if (delta.Length() > maxStep)
            delta = delta.Normalized() * maxStep;

        return current + delta;
    }

    public static float EvaluateDisturbance(
        TimeSpan now,
        TimeSpan start,
        TimeSpan end,
        float peakIntensity)
    {
        if (peakIntensity <= 0f || end <= start || now >= end)
            return 0f;

        var elapsed = (float) Math.Max(0.0, (now - start).TotalSeconds);
        var duration = (float) (end - start).TotalSeconds;
        var t = Math.Clamp(elapsed / duration, 0f, 1f);
        var decay = (1f - t) * (1f - t);
        return Math.Clamp(peakIntensity, 0f, 1f) * decay;
    }

    public static Vector2 ComputeDisturbanceWave(TimeSpan now, float amplitude)
    {
        if (amplitude <= 0.001f)
            return Vector2.Zero;

        var t = (float) now.TotalSeconds;
        return new Vector2(
            MathF.Sin(t * 43f) * amplitude,
            MathF.Cos(t * 37f + 0.8f) * amplitude);
    }
}
