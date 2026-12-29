// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared._Duty.Tank.Turret;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;

namespace Content.Client._Duty.Tank.Turret;

/// <summary>
/// Компактная полоска проверки тайминга (QTE) досылания снаряда в боевом режиме.
/// Располагается строго под прицелом и выше селектора вооружения, не перекрывая сетку и метки командира.
/// </summary>
public sealed class DutyTankAutoloaderQteOverlay : Overlay
{
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private const float BaseBarWidth = 220f;
    private const float BaseBarHeight = 12f;

    private static readonly Color TrackFill = Color.FromHex("#0D1510").WithAlpha(0.86f);
    private static readonly Color TrackBorder = Color.FromHex("#4F6B56").WithAlpha(0.9f);
    private static readonly Color ZoneFill = Color.FromHex("#4AD67F").WithAlpha(0.36f);
    private static readonly Color ZoneEdge = Color.FromHex("#85FFB3").WithAlpha(0.95f);
    private static readonly Color NeedleColor = Color.FromHex("#F4FFF6");
    private static readonly Color SuccessColor = Color.FromHex("#5BFF94");
    private static readonly Color MissColor = Color.FromHex("#E07B5C");
    private static readonly Color LabelColor = Color.FromHex("#C9EBD3");
    private static readonly Color ShadowColor = Color.Black.WithAlpha(0.8f);

    private readonly DutyTankAutoloaderQteSystem _system;
    private readonly Font _font;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public DutyTankAutoloaderQteOverlay(DutyTankAutoloaderQteSystem system)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        _font = IoCManager.Resolve<IResourceCache>().NotoStack(variation: "Bold", size: 11);
        ZIndex = 152;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_system.TryGetOverlayState(out var state))
            return;

        var bounds = args.ViewportBounds;
        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var handle = args.ScreenHandle;
        var scale = Math.Max(0.75f, _ui.RootControl.UIScale);
        var centerX = bounds.Left + width * 0.5f;
        var centerY = bounds.Top + height * 0.5f;

        // Размещение согласовано с селектором вооружения: выше нижней панели и ниже прицела.
        var barY = Math.Clamp(bounds.Top + height * 0.64f, centerY + 72f * scale, bounds.Bottom - 160f * scale);
        var barWidth = BaseBarWidth * scale;
        var barHeight = BaseBarHeight * scale;
        var left = centerX - barWidth * 0.5f;
        var right = left + barWidth;
        var top = barY - barHeight * 0.5f;
        var bottom = top + barHeight;

        var alpha = state.ShowActiveBar ? 1f : state.FeedbackAlpha;
        var trackRect = new UIBox2(left, top, right, bottom);

        // Фон и рамка трека.
        handle.DrawRect(trackRect, TrackFill.WithAlpha(TrackFill.A * alpha));
        handle.DrawRect(trackRect, TrackBorder.WithAlpha(TrackBorder.A * alpha), filled: false);

        // Зона успешного нажатия.
        var zoneLeft = left + barWidth * state.WindowStartNorm;
        var zoneRight = left + barWidth * state.WindowEndNorm;
        var zoneColor = state.Result switch
        {
            DutyTankQteResult.Success => SuccessColor.WithAlpha(0.65f * alpha),
            DutyTankQteResult.Miss => ZoneFill.WithAlpha(0.20f * alpha),
            _ => ZoneFill.WithAlpha(ZoneFill.A * alpha),
        };
        var edgeColor = state.Result switch
        {
            DutyTankQteResult.Success => SuccessColor.WithAlpha(alpha),
            DutyTankQteResult.Miss => MissColor.WithAlpha(0.7f * alpha),
            _ => ZoneEdge.WithAlpha(ZoneEdge.A * alpha),
        };

        if (zoneRight > zoneLeft + 1f)
        {
            var zoneRect = new UIBox2(zoneLeft, top + scale, zoneRight, bottom - scale);
            handle.DrawRect(zoneRect, zoneColor);
            handle.DrawLine(new Vector2(zoneLeft, top), new Vector2(zoneLeft, bottom), edgeColor);
            handle.DrawLine(new Vector2(zoneRight, top), new Vector2(zoneRight, bottom), edgeColor);
        }

        // Индикатор-бегунок (при попадании/промахе фиксируется в точке клика).
        var needleX = left + barWidth * state.Progress;
        var needleHalf = Math.Max(1.5f, 1.5f * scale);
        var needleColor = state.Result switch
        {
            DutyTankQteResult.Success => SuccessColor.WithAlpha(alpha),
            DutyTankQteResult.Miss => MissColor.WithAlpha(alpha),
            _ => NeedleColor.WithAlpha(alpha),
        };
        var needleRect = new UIBox2(needleX - needleHalf, top - 2.5f * scale, needleX + needleHalf, bottom + 2.5f * scale);
        handle.DrawRect(needleRect, needleColor);

        // Короткая подпись над полоской.
        var text = state.Result switch
        {
            DutyTankQteResult.Success => Loc.GetString("duty-tank-qte-success"),
            DutyTankQteResult.Miss => Loc.GetString("duty-tank-qte-miss"),
            _ => Loc.GetString("duty-tank-qte-hint"),
        };
        var textColor = state.Result switch
        {
            DutyTankQteResult.Success => SuccessColor.WithAlpha(alpha),
            DutyTankQteResult.Miss => MissColor.WithAlpha(alpha),
            _ => LabelColor.WithAlpha(0.92f * alpha),
        };

        var textSize = handle.GetDimensions(_font, text, 1f);
        var textPos = new Vector2(centerX - textSize.X * 0.5f, top - textSize.Y - 4f * scale);
        var shadowOffset = new Vector2(1f, 1f);
        handle.DrawString(_font, textPos + shadowOffset, text, ShadowColor.WithAlpha(ShadowColor.A * alpha));
        handle.DrawString(_font, textPos, text, textColor);
    }
}
