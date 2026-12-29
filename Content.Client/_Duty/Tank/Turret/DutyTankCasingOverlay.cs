// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Turret;

/// <summary>
/// Отрисовка летящих (над башней) и лежащих (под персонажами и техникой) стреляных гильз и поддонов Т-90М.
/// Обе фазы уважают FOV и освещение мира.
/// </summary>
public sealed class DutyTankCasingOverlay : Overlay
{
    private const float FadeSeconds = 2f;
    private const float BounceStart = 0.78f;

    [Dependency] private IGameTiming _timing = default!;

    private readonly DutyTankCasingVisualSystem _system;
    private readonly bool _flyingPass;

    public override OverlaySpace Space => _flyingPass
        ? OverlaySpace.WorldSpaceBelowFOV
        : OverlaySpace.WorldSpaceBelowEntities;

    public DutyTankCasingOverlay(DutyTankCasingVisualSystem system, bool flyingPass)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        _flyingPass = flyingPass;
        ZIndex = _flyingPass ? 20 : 5;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var casings = _system.Casings;
        if (casings.Count == 0 || args.MapId == MapId.Nullspace)
            return;

        var handle = args.WorldHandle;
        var now = _timing.CurTime;
        var cullBounds = args.WorldAABB.Enlarged(1f);
        var eyeRot = args.Viewport.Eye?.Rotation ?? Angle.Zero;
        var screenUpWorld = (-eyeRot).RotateVec(Vector2.UnitY);

        for (var i = 0; i < casings.Count; i++)
        {
            var c = casings[i];
            if (c.MapId != args.MapId)
                continue;

            var elapsed = (float) (now - c.StartTime).TotalSeconds;
            if (elapsed < 0f)
                continue;

            var isFlying = elapsed < c.FlightDuration;
            if (isFlying != _flyingPass)
                continue;

            if (isFlying)
            {
                var u = Math.Clamp(elapsed / MathF.Max(c.FlightDuration, 0.01f), 0f, 1f);
                var groundPos = Vector2.Lerp(c.StartPos, c.EndPos, EaseOutCubic(u));
                if (!cullBounds.Contains(groundPos))
                    continue;

                var arc = ComputeArcHeight(u, c.ArcHeight, c.HitWall);
                var visualPos = groundPos + screenUpWorld * arc;
                var scaleMult = 1f + 0.28f * Math.Clamp(arc / MathF.Max(c.ArcHeight, 0.05f), 0f, 1f);
                var size = c.WorldSize * scaleMult;

                // Небольшая тень на земле под летящей гильзой даёт ясное ощущение высоты дуги.
                var shadowSize = new Vector2(size.X * 0.72f, size.Y * 0.42f);
                var shadowAlpha = Math.Clamp(0.32f - 0.14f * (arc / MathF.Max(c.ArcHeight, 0.05f)), 0.1f, 0.32f);
                var shadowBox = new Box2(groundPos - shadowSize * 0.5f, groundPos + shadowSize * 0.5f);
                handle.DrawRect(shadowBox, Color.Black.WithAlpha(shadowAlpha));

                // Плавное замедление вращения без скачка угла при посадке (при u=1 точно совпадает с EndAngle).
                var totalSpin = c.SpinRate * c.FlightDuration;
                var rot = new Angle(c.StartAngle.Theta + totalSpin * EaseOutCubic(u));

                var half = size * 0.5f;
                var quad = new Box2Rotated(new Box2(visualPos - half, visualPos + half), rot, visualPos);
                handle.DrawTextureRect(c.Texture, quad, c.Color);
            }
            else
            {
                if (c.LingerDuration <= 0f)
                    continue;

                var groundTime = elapsed - c.FlightDuration;
                var remaining = c.LingerDuration - groundTime;
                if (remaining <= 0f)
                    continue;

                if (!cullBounds.Contains(c.EndPos))
                    continue;

                var alpha = Math.Clamp(remaining / MathF.Min(FadeSeconds, c.LingerDuration), 0f, 1f);
                var half = c.WorldSize * 0.5f;
                var quad = new Box2Rotated(new Box2(c.EndPos - half, c.EndPos + half), c.EndAngle, c.EndPos);
                handle.DrawTextureRect(c.Texture, quad, c.Color.WithAlpha(c.Color.A * alpha));
            }
        }
    }

    private static float ComputeArcHeight(float u, float maxHeight, bool hitWall)
    {
        if (maxHeight <= 0f)
            return 0f;

        if (hitWall)
        {
            var bounceU = Math.Clamp(u, 0f, 1f);
            return 4f * maxHeight * bounceU * (1f - bounceU);
        }

        if (u < BounceStart)
        {
            var p = u / BounceStart;
            return 4f * maxHeight * p * (1f - p);
        }

        var b = (u - BounceStart) / (1f - BounceStart);
        return 0.22f * 4f * maxHeight * b * (1f - b);
    }

    private static float EaseOutCubic(float t)
    {
        var inv = 1f - t;
        return 1f - inv * inv * inv;
    }
}
