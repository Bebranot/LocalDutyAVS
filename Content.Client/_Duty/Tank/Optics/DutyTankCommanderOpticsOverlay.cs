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
/// Лёгкая прицельная сетка и рамка наблюдения при активном режиме оптики командира.
/// Не мешает прицеливанию, постановке меток СКМ и читаемости поля боя; рисуется под метками экипажа.
/// </summary>
public sealed class DutyTankCommanderOpticsOverlay : Overlay
{
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private static readonly Color FrameColor = Color.FromHex("#0a120d").WithAlpha(0.26f);
    private static readonly Color BorderColor = Color.FromHex("#5c9c6b").WithAlpha(0.32f);
    private static readonly Color ReticleColor = Color.FromHex("#9ee0ad").WithAlpha(0.55f);
    private static readonly Color TextColor = Color.FromHex("#b9ecc4").WithAlpha(0.85f);
    private static readonly Color ShadowColor = Color.Black.WithAlpha(0.65f);

    private readonly DutyTankCommanderOpticsSystem _system;
    private readonly Font _font;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public DutyTankCommanderOpticsOverlay(DutyTankCommanderOpticsSystem system)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        _font = IoCManager.Resolve<IResourceCache>().NotoStack(variation: "Bold", size: 11);
        ZIndex = 149;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_system.TryGetActiveOptics(out _, out _))
            return;

        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var scale = _ui.RootControl.UIScale;
        var center = new Vector2(bounds.Left + width * 0.5f, bounds.Top + height * 0.5f);

        // Тонкие затемнённые полосы по краям — лёгкий эффект канала наблюдения без «чёрной трубы».
        var sideBand = MathF.Max(18f * scale, width * 0.045f);
        var topBand = MathF.Max(14f * scale, height * 0.04f);
        handle.DrawRect(new UIBox2(bounds.Left, bounds.Top, bounds.Left + sideBand, bounds.Bottom), FrameColor);
        handle.DrawRect(new UIBox2(bounds.Right - sideBand, bounds.Top, bounds.Right, bounds.Bottom), FrameColor);
        handle.DrawRect(new UIBox2(bounds.Left + sideBand, bounds.Top, bounds.Right - sideBand, bounds.Top + topBand), FrameColor);
        handle.DrawRect(new UIBox2(bounds.Left + sideBand, bounds.Bottom - topBand, bounds.Right - sideBand, bounds.Bottom), FrameColor);

        // Угловые скобы рамки.
        var padX = 24f * scale;
        var padY = 20f * scale;
        var corner = 32f * scale;
        DrawCorner(handle, new Vector2(bounds.Left + padX, bounds.Top + padY), corner, corner, BorderColor);
        DrawCorner(handle, new Vector2(bounds.Right - padX, bounds.Top + padY), -corner, corner, BorderColor);
        DrawCorner(handle, new Vector2(bounds.Left + padX, bounds.Bottom - padY), corner, -corner, BorderColor);
        DrawCorner(handle, new Vector2(bounds.Right - padX, bounds.Bottom - padY), -corner, -corner, BorderColor);

        // Ненавязчивая дальномерная сетка в центре.
        var gap = 10f * scale;
        var arm = 26f * scale;
        var shadowOffset = new Vector2(1f, 1f);

        DrawReticleLines(handle, center + shadowOffset, gap, arm, scale, ShadowColor);
        DrawReticleLines(handle, center, gap, arm, scale, ReticleColor);

        // Короткие подписи режима и подсказка по СКМ.
        var modeText = Loc.GetString("duty-tank-optics-hud-active");
        var hintText = Loc.GetString("duty-tank-optics-hud-hint");

        var modeSize = handle.GetDimensions(_font, modeText, 1f);
        var modePos = new Vector2(center.X - modeSize.X * 0.5f, bounds.Top + topBand + 10f * scale);
        handle.DrawString(_font, modePos + shadowOffset, modeText, ShadowColor);
        handle.DrawString(_font, modePos, modeText, TextColor);

        var hintSize = handle.GetDimensions(_font, hintText, 1f);
        var hintPos = new Vector2(center.X - hintSize.X * 0.5f, bounds.Bottom - topBand - hintSize.Y - 10f * scale);
        handle.DrawString(_font, hintPos + shadowOffset, hintText, ShadowColor);
        handle.DrawString(_font, hintPos, hintText, TextColor.WithAlpha(0.75f));
    }

    private static void DrawReticleLines(
        DrawingHandleScreen handle,
        Vector2 c,
        float gap,
        float arm,
        float scale,
        Color color)
    {
        // Основные штрихи креста.
        handle.DrawLine(c + new Vector2(-gap - arm, 0f), c + new Vector2(-gap, 0f), color);
        handle.DrawLine(c + new Vector2(gap, 0f), c + new Vector2(gap + arm, 0f), color);
        handle.DrawLine(c + new Vector2(0f, -gap - arm), c + new Vector2(0f, -gap), color);
        handle.DrawLine(c + new Vector2(0f, gap), c + new Vector2(0f, gap + arm), color);

        // Мил-риски по горизонтали.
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

        // Тонкая точка в центре.
        handle.DrawCircle(c, 1.5f * scale, color, filled: true);
    }

    private static void DrawCorner(DrawingHandleScreen handle, Vector2 origin, float dx, float dy, Color color)
    {
        handle.DrawLine(origin, origin + new Vector2(dx, 0f), color);
        handle.DrawLine(origin, origin + new Vector2(0f, dy), color);
    }
}
