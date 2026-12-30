// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;

namespace Content.Client._Duty.Tank.Optics;

/// <summary>
/// Оверлей стабилизированного прицела наводчика (Сосна-У).
/// Рисуется под метками командира (ZIndex 150) и полоской QTE (ZIndex 152):
/// показывает рамку канала наблюдения, дальность, тип оружия, статус оптики
/// и живую точку реального направления ствола башни относительно курсора.
/// </summary>
public sealed class DutyTankGunnerOpticsOverlay : Overlay
{
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private static readonly Color FrameColor = Color.FromHex("#09110c").WithAlpha(0.24f);
    private static readonly Color BorderNormal = Color.FromHex("#54a868").WithAlpha(0.36f);
    private static readonly Color BorderDegraded = Color.FromHex("#d69e3e").WithAlpha(0.42f);
    private static readonly Color ReticleNormal = Color.FromHex("#8ef2a8").WithAlpha(0.62f);
    private static readonly Color ReticleDegraded = Color.FromHex("#f5be5b").WithAlpha(0.68f);
    private static readonly Color AlignedColor = Color.FromHex("#7dff9f").WithAlpha(0.92f);
    private static readonly Color SlewingColor = Color.FromHex("#f5c24c").WithAlpha(0.85f);
    private static readonly Color TextNormal = Color.FromHex("#c4f5ce").WithAlpha(0.9f);
    private static readonly Color TextDegraded = Color.FromHex("#ffd98a").WithAlpha(0.92f);
    private static readonly Color ShadowColor = Color.Black.WithAlpha(0.7f);

    private readonly DutyTankGunnerOpticsSystem _system;
    private readonly Font _font;
    private readonly Font _fontSmall;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public DutyTankGunnerOpticsOverlay(DutyTankGunnerOpticsSystem system)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        var cache = IoCManager.Resolve<IResourceCache>();
        _font = cache.NotoStack(variation: "Bold", size: 11);
        _fontSmall = cache.NotoStack(variation: "Regular", size: 10);
        // Строго ниже меток командира (150) и шкалы QTE (152).
        ZIndex = 148;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_system.TryGetSightTelemetry(out var telemetry))
            return;

        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var scale = Math.Max(0.75f, _ui.RootControl.UIScale);
        var jitter = telemetry.DisturbanceScreenOffset * scale;
        var center = new Vector2(bounds.Left + width * 0.5f, bounds.Top + height * 0.5f) + jitter;

        var borderColor = telemetry.IsDegraded ? BorderDegraded : BorderNormal;
        var reticleColor = telemetry.IsDegraded ? ReticleDegraded : ReticleNormal;
        var textColor = telemetry.IsDegraded ? TextDegraded : TextNormal;
        var shadowOffset = new Vector2(1f, 1f);

        // Тонкое обрамление канала наводчика без «чёрной трубы».
        var sideBand = MathF.Max(20f * scale, width * 0.05f);
        var topBand = MathF.Max(14f * scale, height * 0.04f);
        handle.DrawRect(new UIBox2(bounds.Left, bounds.Top, bounds.Left + sideBand, bounds.Bottom), FrameColor);
        handle.DrawRect(new UIBox2(bounds.Right - sideBand, bounds.Top, bounds.Right, bounds.Bottom), FrameColor);
        handle.DrawRect(new UIBox2(bounds.Left + sideBand, bounds.Top, bounds.Right - sideBand, bounds.Top + topBand), FrameColor);
        handle.DrawRect(new UIBox2(bounds.Left + sideBand, bounds.Bottom - topBand, bounds.Right - sideBand, bounds.Bottom), FrameColor);

        // Угловые скобы рамки.
        var padX = 28f * scale;
        var padY = 20f * scale;
        var corner = 34f * scale;
        DrawCorner(handle, new Vector2(bounds.Left + padX, bounds.Top + padY), corner, corner, borderColor);
        DrawCorner(handle, new Vector2(bounds.Right - padX, bounds.Top + padY), -corner, corner, borderColor);
        DrawCorner(handle, new Vector2(bounds.Left + padX, bounds.Bottom - padY), corner, -corner, borderColor);
        DrawCorner(handle, new Vector2(bounds.Right - padX, bounds.Bottom - padY), -corner, -corner, borderColor);

        // Ненавязчивая прицельная шкала в центре кадра (ориентир стабилизации).
        var gap = 12f * scale;
        var arm = 30f * scale;
        DrawReferenceReticle(handle, center + shadowOffset, gap, arm, scale, ShadowColor);
        DrawReferenceReticle(handle, center, gap, arm, scale, reticleColor);

        // Живой маркер реальной оси ствола башни и дальномер.
        if (telemetry.HasBarrelPoint)
        {
            var clampedX = Math.Clamp(telemetry.BarrelScreenPos.X, bounds.Left + sideBand + 8f * scale, bounds.Right - sideBand - 8f * scale);
            var clampedY = Math.Clamp(telemetry.BarrelScreenPos.Y, bounds.Top + topBand + 8f * scale, bounds.Bottom - topBand - 8f * scale);
            var aimPos = new Vector2(clampedX, clampedY) + jitter;
            var pipColor = telemetry.IsDegraded
                ? ReticleDegraded
                : telemetry.Aligned ? AlignedColor : SlewingColor;

            DrawAimDiamond(handle, aimPos + shadowOffset, 7f * scale, ShadowColor);
            DrawAimDiamond(handle, aimPos, 7f * scale, pipColor);

            var rangeText = Loc.GetString("duty-tank-gunner-optics-range", ("dist", (int) MathF.Round(telemetry.RangeMeters)));
            var rangePos = aimPos + new Vector2(11f * scale, -6f * scale);
            handle.DrawString(_fontSmall, rangePos + shadowOffset, rangeText, ShadowColor);
            handle.DrawString(_fontSmall, rangePos, rangeText, pipColor);
        }

        // Верхняя строка: канал прицела + выбранное оружие/боеприпас + статус наведения.
        var modeText = Loc.GetString(telemetry.IsDegraded
            ? "duty-tank-gunner-optics-hud-degraded"
            : "duty-tank-gunner-optics-hud-active");
        var weaponText = Loc.GetString(telemetry.WeaponLabelKey);
        var statusText = Loc.GetString(telemetry.Aligned
            ? "duty-tank-gunner-optics-hud-aligned"
            : "duty-tank-gunner-optics-hud-slewing");

        var header = telemetry.HasBarrelPoint
            ? $"{modeText}  |  {weaponText}  |  {statusText}"
            : $"{modeText}  |  {weaponText}";
        var headerSize = handle.GetDimensions(_font, header, 1f);
        var headerPos = new Vector2(center.X - headerSize.X * 0.5f, bounds.Top + topBand + 10f * scale);
        handle.DrawString(_font, headerPos + shadowOffset, header, ShadowColor);
        handle.DrawString(_font, headerPos, header, textColor);

        // Компактная подсказка у нижнего края кадра (выше панели выбора вооружения).
        var hintText = Loc.GetString("duty-tank-gunner-optics-hud-hint");
        var hintSize = handle.GetDimensions(_fontSmall, hintText, 1f);
        var hintPos = new Vector2(bounds.Left + padX + 4f * scale, bounds.Bottom - topBand - hintSize.Y - 8f * scale);
        handle.DrawString(_fontSmall, hintPos + shadowOffset, hintText, ShadowColor);
        handle.DrawString(_fontSmall, hintPos, hintText, textColor.WithAlpha(0.75f));
    }

    private static void DrawReferenceReticle(
        DrawingHandleScreen handle,
        Vector2 c,
        float gap,
        float arm,
        float scale,
        Color color)
    {
        handle.DrawLine(c + new Vector2(-gap - arm, 0f), c + new Vector2(-gap, 0f), color);
        handle.DrawLine(c + new Vector2(gap, 0f), c + new Vector2(gap + arm, 0f), color);
        handle.DrawLine(c + new Vector2(0f, -gap - arm), c + new Vector2(0f, -gap), color);
        handle.DrawLine(c + new Vector2(0f, gap), c + new Vector2(0f, gap + arm), color);

        // Горизонтальные тысячные и дальномерный шеврон снизу.
        var tick = 3.5f * scale;
        var step = 12f * scale;
        for (var i = 1; i <= 3; i++)
        {
            var x = gap + step * i;
            if (x > gap + arm + step)
                break;

            handle.DrawLine(c + new Vector2(-x, -tick), c + new Vector2(-x, tick), color);
            handle.DrawLine(c + new Vector2(x, -tick), c + new Vector2(x, tick), color);
        }

        var chev = 4f * scale;
        handle.DrawLine(c + new Vector2(-chev, chev), c, color);
        handle.DrawLine(c + new Vector2(chev, chev), c, color);
    }

    private static void DrawAimDiamond(DrawingHandleScreen handle, Vector2 center, float size, Color color)
    {
        var top = center + new Vector2(0f, -size);
        var right = center + new Vector2(size, 0f);
        var bottom = center + new Vector2(0f, size);
        var left = center + new Vector2(-size, 0f);

        handle.DrawLine(top, right, color);
        handle.DrawLine(right, bottom, color);
        handle.DrawLine(bottom, left, color);
        handle.DrawLine(left, top, color);
        handle.DrawCircle(center, 1.5f, color, filled: true);
    }

    private static void DrawCorner(DrawingHandleScreen handle, Vector2 origin, float dx, float dy, Color color)
    {
        handle.DrawLine(origin, origin + new Vector2(dx, 0f), color);
        handle.DrawLine(origin, origin + new Vector2(0f, dy), color);
    }
}
