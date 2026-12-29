// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared.GameTicking;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._Duty.Tank.Turret;

/// <summary>
/// Клиентская система лёгкого пула визуальных гильз и анимации пролёта поддонов Т-90М.
/// Хранит компактный ограниченный список, кеширует текстуры RSI и очищает устаревшие записи без нагрузки на сервер.
/// </summary>
public sealed class DutyTankCasingVisualSystem : EntitySystem
{
    private const int MaxVisualCasings = 220;
    private const float PixelsPerMeter = 32f;

    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly List<VisualCasing> _casings = new();
    private readonly Dictionary<(string Rsi, string State), Texture> _textureCache = new();
    private DutyTankCasingOverlay _flyingOverlay = default!;
    private DutyTankCasingOverlay _landedOverlay = default!;

    internal IReadOnlyList<VisualCasing> Casings => _casings;

    internal readonly record struct VisualCasing(
        MapId MapId,
        Vector2 StartPos,
        Vector2 EndPos,
        Angle StartAngle,
        Angle EndAngle,
        float SpinRate,
        float ArcHeight,
        float FlightDuration,
        float LingerDuration,
        TimeSpan StartTime,
        Texture Texture,
        Vector2 WorldSize,
        Color Color,
        bool HitWall);

    public override void Initialize()
    {
        SubscribeNetworkEvent<DutyTankCasingEjectedEvent>(OnCasingEjected);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        _flyingOverlay = new DutyTankCasingOverlay(this, flyingPass: true);
        _landedOverlay = new DutyTankCasingOverlay(this, flyingPass: false);
        _overlays.AddOverlay(_flyingOverlay);
        _overlays.AddOverlay(_landedOverlay);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_flyingOverlay);
        _overlays.RemoveOverlay(_landedOverlay);
        _casings.Clear();
        _textureCache.Clear();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _casings.Clear();
    }

    private void OnCasingEjected(DutyTankCasingEjectedEvent ev)
    {
        if (ev.MapId == MapId.Nullspace ||
            string.IsNullOrEmpty(ev.RsiPath) ||
            string.IsNullOrEmpty(ev.RsiState))
        {
            return;
        }

        if (!float.IsFinite(ev.StartPos.X) || !float.IsFinite(ev.StartPos.Y) ||
            !float.IsFinite(ev.EndPos.X) || !float.IsFinite(ev.EndPos.Y))
        {
            return;
        }

        var texture = GetCachedTexture(ev.RsiPath, ev.RsiState);
        var worldSize = new Vector2(
            texture.Width / PixelsPerMeter * MathF.Max(0.1f, ev.Scale.X),
            texture.Height / PixelsPerMeter * MathF.Max(0.1f, ev.Scale.Y));

        EnsureCapacity();

        _casings.Add(new VisualCasing(
            ev.MapId,
            ev.StartPos,
            ev.EndPos,
            ev.StartAngle,
            ev.EndAngle,
            ev.SpinRate,
            ev.ArcHeight,
            MathF.Max(0.08f, ev.FlightDuration),
            MathF.Max(0f, ev.LingerDuration),
            _timing.CurTime,
            texture,
            worldSize,
            ev.Color,
            ev.HitWall));
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_casings.Count == 0)
            return;

        var now = _timing.CurTime;
        for (var i = _casings.Count - 1; i >= 0; i--)
        {
            var c = _casings[i];
            var totalLife = c.FlightDuration + c.LingerDuration;
            if ((now - c.StartTime).TotalSeconds >= totalLife)
                _casings.RemoveAt(i);
        }
    }

    private void EnsureCapacity()
    {
        if (_casings.Count < MaxVisualCasings)
            return;

        var now = _timing.CurTime;
        // Сначала вытесняем самую старую уже лежащую гильзу, не обрывая полёт свежих.
        var removeIdx = -1;
        for (var i = 0; i < _casings.Count; i++)
        {
            if ((now - _casings[i].StartTime).TotalSeconds >= _casings[i].FlightDuration)
            {
                removeIdx = i;
                break;
            }
        }

        _casings.RemoveAt(removeIdx >= 0 ? removeIdx : 0);
    }

    private Texture GetCachedTexture(string rsiPath, string rsiState)
    {
        var key = (rsiPath, rsiState);
        if (_textureCache.TryGetValue(key, out var cached))
            return cached;

        var texture = _sprite.Frame0(new SpriteSpecifier.Rsi(new ResPath(rsiPath), rsiState));
        _textureCache[key] = texture;
        return texture;
    }
}
