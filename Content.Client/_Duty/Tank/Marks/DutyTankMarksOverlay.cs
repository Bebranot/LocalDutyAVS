// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Marks;

/// <summary>
/// Ромб с перекрестием и номером поверх мира. Рисуем в экранном пространстве: так размер метки и подписи
/// не зависит от зума командирского обзора, а текст в мировом пространстве не выводится.
/// Новых текстур не нужно — только линии.
/// </summary>
public sealed class DutyTankMarksOverlay : Overlay
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    private const float FadeSeconds = 5f;
    private const float Size = 11f;

    private static readonly Color MarkColor = Color.FromHex("#ffb020");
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
        if (_system.GetVisibleMarks() is not { Count: > 0 } marks)
            return;

        var handle = args.ScreenHandle;
        var now = _timing.CurTime;
        var scale = _ui.RootControl.UIScale;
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
