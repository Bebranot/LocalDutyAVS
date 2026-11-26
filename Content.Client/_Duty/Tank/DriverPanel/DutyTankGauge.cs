// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;
using Content.Client.Stylesheets;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.DriverPanel;

/// <summary>
/// Круглый стрелочный прибор щитка мехвода: шкала на 270 градусов с цветными зонами, деления,
/// стрелка (сглажена в <see cref="FrameUpdate"/>), подпись и числовое значение.
/// </summary>
public sealed class DutyTankGauge : Control
{
    public readonly record struct Zone(float From, float To, Color Color);

    private static readonly Color FaceColor = Color.FromHex("#0A0C0A");
    private static readonly Color RimColor = Color.FromHex("#4A5148");
    private static readonly Color TickColor = Color.FromHex("#E6E6DC");
    private static readonly Color NeedleColor = Color.FromHex("#E8742A");
    private static readonly Color TextColor = Color.FromHex("#F0B03C");
    private static readonly Color DeadColor = Color.FromHex("#5E645A");

    // Шкала начинается внизу слева (135 градусов в экранных координатах) и идёт по часовой на 270 градусов.
    private const float StartAngle = MathF.PI * 0.75f;
    private const float SweepAngle = MathF.PI * 1.5f;

    [Dependency] private IResourceCache _cache = default!;

    private readonly Font _tickFont;
    private readonly Font _valueFont;
    private readonly Font _captionFont;
    private readonly List<Vector2> _verts = new();

    private float _shown;
    private bool _snap = true;

    public string Caption = string.Empty;
    public string Unit = string.Empty;
    public float Min;
    public float Max = 100f;

    /// <summary>Шаг крупных делений; 0 — пятая часть шкалы.</summary>
    public float MajorStep;

    /// <summary>Подписи делений делятся на это число (тахометр показывает сотни).</summary>
    public float LabelDivisor = 1f;

    public string ValueFormat = "0";
    public Zone[] Zones = Array.Empty<Zone>();

    public float Target;

    /// <summary>Прибор обесточен: стрелка на нуле, цвета приглушены.</summary>
    public bool Dead;

    public DutyTankGauge()
    {
        IoCManager.InjectDependencies(this);
        _tickFont = _cache.NotoStack(variation: "Bold", size: 7);
        _valueFont = _cache.NotoStack(variation: "Bold", size: 11);
        _captionFont = _cache.NotoStack(variation: "Bold", size: 8);
        MinSize = new Vector2(96, 96);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        var goal = Dead ? Min : Math.Clamp(Target, Min, Max);
        if (_snap)
        {
            _shown = goal;
            _snap = false;
            return;
        }

        _shown += (goal - _shown) * MathF.Min(1f, args.DeltaSeconds * 7f);
    }

    private float Frac(float value)
    {
        var range = Max - Min;
        return range <= 0f ? 0f : Math.Clamp((value - Min) / range, 0f, 1f);
    }

    private static Vector2 Polar(Vector2 c, float angle, float r)
    {
        return c + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
    }

    private float AngleOf(float frac) => StartAngle + SweepAngle * frac;

    protected override void Draw(DrawingHandleScreen handle)
    {
        var scale = UIScale;
        var size = PixelSize;
        var radius = MathF.Min(size.X, size.Y) * 0.5f - 2f * scale;
        if (radius <= 4f)
            return;

        var c = new Vector2(size.X * 0.5f, size.Y * 0.5f);

        handle.DrawCircle(c, radius, RimColor);
        handle.DrawCircle(c, radius - 2f * scale, FaceColor);

        // Цветные зоны полосой под делениями.
        var zoneIn = radius * 0.80f;
        var zoneOut = radius * 0.90f;
        foreach (var zone in Zones)
        {
            var f0 = Frac(zone.From);
            var f1 = Frac(zone.To);
            if (f1 <= f0)
                continue;

            var color = Dead ? zone.Color.WithAlpha(0.25f) : zone.Color;
            var steps = Math.Max(1, (int) MathF.Ceiling((f1 - f0) * 48f));
            _verts.Clear();
            for (var i = 0; i < steps; i++)
            {
                var a0 = AngleOf(f0 + (f1 - f0) * i / steps);
                var a1 = AngleOf(f0 + (f1 - f0) * (i + 1) / steps);
                var p0 = Polar(c, a0, zoneIn);
                var p1 = Polar(c, a0, zoneOut);
                var p2 = Polar(c, a1, zoneOut);
                var p3 = Polar(c, a1, zoneIn);
                _verts.Add(p0);
                _verts.Add(p1);
                _verts.Add(p2);
                _verts.Add(p0);
                _verts.Add(p2);
                _verts.Add(p3);
            }

            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _verts, color);
        }

        DrawTicks(handle, c, radius, scale);

        // Подпись и значение в нижнем разрыве шкалы.
        var caption = Unit.Length > 0 ? $"{Caption}, {Unit}" : Caption;
        DrawCentered(handle, _captionFont, caption, c + new Vector2(0f, radius * 0.66f), scale,
            Dead ? DeadColor : TickColor);

        var valueText = Dead
            ? "--"
            : Target.ToString(ValueFormat, CultureInfo.InvariantCulture);
        DrawCentered(handle, _valueFont, valueText, c + new Vector2(0f, radius * 0.40f), scale,
            Dead ? DeadColor : TextColor);

        // Стрелка.
        var needleAngle = AngleOf(Frac(_shown));
        var needleColor = Dead ? DeadColor : NeedleColor;
        var tip = Polar(c, needleAngle, radius * 0.78f);
        var tail = Polar(c, needleAngle + MathF.PI, radius * 0.12f);
        var side = new Vector2(-MathF.Sin(needleAngle), MathF.Cos(needleAngle)) * (2.2f * scale);
        _verts.Clear();
        _verts.Add(tip);
        _verts.Add(c + side);
        _verts.Add(c - side);
        _verts.Add(tail + side);
        _verts.Add(tail - side);
        _verts.Add(c + side);
        _verts.Add(tail - side);
        _verts.Add(c + side);
        _verts.Add(c - side);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _verts, needleColor);
        handle.DrawCircle(c, 4.5f * scale, RimColor);
        handle.DrawCircle(c, 2.5f * scale, FaceColor);
    }

    private void DrawTicks(DrawingHandleScreen handle, Vector2 c, float radius, float scale)
    {
        var range = Max - Min;
        if (range <= 0f)
            return;

        var step = MajorStep > 0f ? MajorStep : range / 5f;
        var tickColor = Dead ? DeadColor : TickColor;
        var count = (int) MathF.Floor(range / step + 0.001f);

        for (var i = 0; i <= count; i++)
        {
            var value = Min + step * i;
            var a = AngleOf(Frac(value));
            handle.DrawLine(Polar(c, a, radius * 0.74f), Polar(c, a, radius * 0.92f), tickColor);

            var label = (value / LabelDivisor).ToString("0", CultureInfo.InvariantCulture);
            DrawCentered(handle, _tickFont, label, Polar(c, a, radius * 0.60f), scale, tickColor);

            // Две мелкие риски между крупными.
            if (i == count)
                continue;

            for (var m = 1; m <= 2; m++)
            {
                var mv = value + step * m / 3f;
                if (mv > Max)
                    break;

                var ma = AngleOf(Frac(mv));
                handle.DrawLine(Polar(c, ma, radius * 0.82f), Polar(c, ma, radius * 0.92f), tickColor);
            }
        }
    }

    private static void DrawCentered(DrawingHandleScreen handle, Font font, string text, Vector2 center, float scale,
        Color color)
    {
        var dims = handle.GetDimensions(font, text, scale);
        handle.DrawString(font, center - dims * 0.5f, text, scale, color);
    }
}
