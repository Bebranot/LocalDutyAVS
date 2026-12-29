// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared._Duty.Tank.Marks;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Localization;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Marks;

/// <summary>
/// Поверх мира рисуем постоянные метки командира (янтарный ромб 1–3) и его временную указку Shift+СКМ
/// (бирюзовая стрелка во внешнем виде или компактный компас-индикатор вверху экрана внутри салона,
/// чтобы внешние координаты никогда не попадали на карту интерьера).
/// </summary>
public sealed class DutyTankMarksOverlay : Overlay
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    private const float FadeSeconds = 5f;
    private const float PointerFadeSeconds = 1f;
    private const float Size = 11f;
    private const float PointerSize = 13f;

    private static readonly Color MarkColor = Color.FromHex("#ffb020");
    private static readonly Color PointerColor = Color.FromHex("#38e8ff");
    private static readonly Color HudBgColor = Color.FromHex("#0d1b22");
    private static readonly Color ShadowColor = Color.Black;

    private readonly DutyTankMarksSystem _system;
    private readonly Font _font;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public DutyTankMarksOverlay(DutyTankMarksSystem system)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        _font = IoCManager.Resolve<IResourceCache>().NotoStack(variation: "Bold", size: 11);
        ZIndex = 150;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.ScreenHandle;
        var now = _timing.CurTime;
        var scale = _ui.RootControl.UIScale;

        if (_system.GetVisibleMarks() is { Count: > 0 } marks)
        {
            var size = Size * scale;
            foreach (var mark in marks)
            {
                var left = (float) (mark.ExpiresAt - now).TotalSeconds;
                if (left <= 0f)
                    continue;

                if (!_system.TryGetMarkMapCoordinates(mark, out var coords) ||
                    coords.MapId != args.MapId ||
                    !args.WorldAABB.Contains(coords.Position))
                {
                    continue;
                }

                // Последние секунды гаснем, чтобы экипаж видел: метка вот-вот пропадёт.
                var alpha = Math.Clamp(left / FadeSeconds, 0f, 1f);
                var color = MarkColor.WithAlpha(alpha);
                var shadow = ShadowColor.WithAlpha(alpha * 0.8f);

                var center = _eye.WorldToScreen(coords.Position);
                DrawMarker(handle, center + new Vector2(1f, 1f), size, shadow);
                DrawMarker(handle, center, size, color);

                var label = mark.Number.ToString(CultureInfo.InvariantCulture);
                var labelPos = center + new Vector2(size * 0.9f, -size * 1.6f);
                handle.DrawString(_font, labelPos + new Vector2(1f, 1f), label, shadow);
                handle.DrawString(_font, labelPos, label, color);
            }
        }

        if (_system.GetVisiblePointer() is { } pointer)
            DrawPointer(handle, args, pointer, now, scale);
    }

    private void DrawPointer(
        DrawingHandleScreen handle,
        in OverlayDrawArgs args,
        DutyTankPointerData pointer,
        TimeSpan now,
        float scale)
    {
        var left = (float) (pointer.ExpiresAt - now).TotalSeconds;
        if (left <= 0f)
            return;

        var alpha = Math.Clamp(left / PointerFadeSeconds, 0f, 1f);
        var elapsed = (float) Math.Max(0.0, (now - pointer.StartedAt).TotalSeconds);
        var color = PointerColor.WithAlpha(alpha);
        var shadow = ShadowColor.WithAlpha(alpha * 0.85f);

        // Внешний вид на той же карте, что и цель: рисуем стрелку прямо в мировой точке или у края экрана.
        if (_system.TryGetPointerMapCoordinates(pointer, out var coords) && coords.MapId == args.MapId)
        {
            if (args.WorldAABB.Contains(coords.Position))
            {
                var center = _eye.WorldToScreen(coords.Position);
                var bounce = MathF.Abs(MathF.Sin(elapsed * 6.5f)) * 7f * scale;
                var size = PointerSize * scale;

                DrawPointerWorld(handle, center + new Vector2(1f, 1f), size, bounce, shadow);
                DrawPointerWorld(handle, center, size, bounce, color);

                if (!string.IsNullOrWhiteSpace(pointer.TargetName))
                {
                    var labelPos = center + new Vector2(size * 0.7f, -size * 1.8f - bounce);
                    handle.DrawString(_font, labelPos + new Vector2(1f, 1f), pointer.TargetName, shadow);
                    handle.DrawString(_font, labelPos, pointer.TargetName, color);
                }
            }
            else
            {
                DrawOffscreenPointer(handle, args.ViewportBounds, coords.Position, color, shadow, scale);
            }

            return;
        }

        // Вид интерьера (или внешняя карта недоступна в PVS): только экранный HUD-индикатор по предвычисленному курсу.
        DrawInteriorPointerHud(handle, args.ViewportBounds, pointer, color, shadow, alpha, scale);
    }

    private static void DrawPointerWorld(DrawingHandleScreen handle, Vector2 c, float s, float bounce, Color color)
    {
        // Точка/крестик ровно на цели.
        var tick = s * 0.35f;
        handle.DrawLine(c + new Vector2(-tick, 0f), c + new Vector2(tick, 0f), color);
        handle.DrawLine(c + new Vector2(0f, -tick), c + new Vector2(0f, tick), color);

        // Подпрыгивающий вниз указатель над целью — визуально отличается от янтарного ромба метки.
        var tip = c + new Vector2(0f, -s * 0.45f - bounce);
        var topLeft = tip + new Vector2(-s * 0.65f, -s * 0.95f);
        var topRight = tip + new Vector2(s * 0.65f, -s * 0.95f);
        var shaftTop = tip + new Vector2(0f, -s * 1.55f);

        handle.DrawLine(topLeft, tip, color);
        handle.DrawLine(topRight, tip, color);
        handle.DrawLine(topLeft, topRight, color);
        handle.DrawLine(tip, shaftTop, color);
    }

    private void DrawOffscreenPointer(
        DrawingHandleScreen handle,
        UIBox2i viewport,
        Vector2 worldPos,
        Color color,
        Color shadow,
        float scale)
    {
        var screenCenter = new Vector2(viewport.Left + viewport.Width * 0.5f, viewport.Top + viewport.Height * 0.5f);
        var targetScreen = _eye.WorldToScreen(worldPos);
        var dir = targetScreen - screenCenter;
        if (dir.LengthSquared() < 1e-4f)
            return;

        dir = Vector2.Normalize(dir);
        var margin = 42f * scale;
        var halfW = Math.Max(1f, viewport.Width * 0.5f - margin);
        var halfH = Math.Max(1f, viewport.Height * 0.5f - margin);

        var tX = MathF.Abs(dir.X) > 1e-4f ? halfW / MathF.Abs(dir.X) : float.MaxValue;
        var tY = MathF.Abs(dir.Y) > 1e-4f ? halfH / MathF.Abs(dir.Y) : float.MaxValue;
        var edgePos = screenCenter + dir * MathF.Min(tX, tY);

        var s = PointerSize * 0.9f * scale;
        DrawDirectionalChevron(handle, edgePos + new Vector2(1f, 1f), dir, s, shadow);
        DrawDirectionalChevron(handle, edgePos, dir, s, color);
    }

    private void DrawInteriorPointerHud(
        DrawingHandleScreen handle,
        UIBox2i viewport,
        DutyTankPointerData pointer,
        Color color,
        Color shadow,
        float alpha,
        float scale)
    {
        var text = string.IsNullOrWhiteSpace(pointer.TargetName)
            ? Loc.GetString("duty-tank-pointer-interior-hud",
                ("hour", pointer.Hour),
                ("distance", pointer.DistanceMeters))
            : Loc.GetString("duty-tank-pointer-interior-hud-target",
                ("target", pointer.TargetName),
                ("hour", pointer.Hour),
                ("distance", pointer.DistanceMeters));

        var textDims = handle.GetDimensions(_font, text, 1f);
        var padX = 10f * scale;
        var padY = 6f * scale;
        var chevronSpace = 22f * scale;
        var totalW = textDims.X + padX * 2f + chevronSpace;
        var totalH = MathF.Max(textDims.Y, 16f * scale) + padY * 2f;

        // Сверху по центру — не пересекается с прицелом (50%), QTE (64%) и селектором оружия (снизу).
        var centerX = viewport.Left + viewport.Width * 0.5f;
        var topY = viewport.Top + 68f * scale;
        var box = new UIBox2(centerX - totalW * 0.5f, topY, centerX + totalW * 0.5f, topY + totalH);

        handle.DrawRect(box, HudBgColor.WithAlpha(alpha * 0.78f));
        handle.DrawRect(box, color.WithAlpha(alpha * 0.9f), filled: false);

        // Относительный угол от носа корпуса: 0 = прямо вперёд (вверх на экране), +по часовой (вправо).
        var dir = new Vector2(MathF.Sin(pointer.RelativeAngleRad), -MathF.Cos(pointer.RelativeAngleRad));
        var chevronCenter = new Vector2(box.Left + padX + 7f * scale, box.Top + totalH * 0.5f);
        DrawDirectionalChevron(handle, chevronCenter + new Vector2(1f, 1f), dir, 7f * scale, shadow);
        DrawDirectionalChevron(handle, chevronCenter, dir, 7f * scale, color);

        var textPos = new Vector2(box.Left + padX + chevronSpace, box.Top + (totalH - textDims.Y) * 0.5f);
        handle.DrawString(_font, textPos + new Vector2(1f, 1f), text, shadow);
        handle.DrawString(_font, textPos, text, color);
    }

    private static void DrawDirectionalChevron(DrawingHandleScreen handle, Vector2 center, Vector2 dir, float size, Color color)
    {
        var perp = new Vector2(-dir.Y, dir.X);
        var tip = center + dir * size;
        var backLeft = center - dir * (size * 0.55f) + perp * (size * 0.65f);
        var backRight = center - dir * (size * 0.55f) - perp * (size * 0.65f);

        handle.DrawLine(backLeft, tip, color);
        handle.DrawLine(backRight, tip, color);
        handle.DrawLine(backLeft, backRight, color);
    }

    private static void DrawMarker(DrawingHandleScreen handle, Vector2 c, float s, Color color)
    {
        var top = c + new Vector2(0f, -s);
        var right = c + new Vector2(s, 0f);
        var bottom = c + new Vector2(0f, s);
        var left = c + new Vector2(-s, 0f);

        handle.DrawLine(top, right, color);
        handle.DrawLine(right, bottom, color);
        handle.DrawLine(bottom, left, color);
        handle.DrawLine(left, top, color);

        // Короткое перекрестие в центре — точка, куда именно ткнул командир.
        var tick = s * 0.35f;
        handle.DrawLine(c + new Vector2(-tick, 0f), c + new Vector2(tick, 0f), color);
        handle.DrawLine(c + new Vector2(0f, -tick), c + new Vector2(0f, tick), color);
    }
}
