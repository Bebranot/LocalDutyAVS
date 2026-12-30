// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.CombatFeedback;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.CombatFeedback;

/// <summary>
/// Экранный оверлей боевой обратной связи Т-90М.
/// Рисуется под прицельной сеткой, метками командира и QTE (ZIndex = 147),
/// использует только периферийные импульсы и жёстко ограниченное число частиц (без полноэкранных вспышек).
/// </summary>
public sealed class DutyTankCombatFeedbackOverlay : Overlay
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    public const int MaxParticles = 40;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    private struct Pulse
    {
        public DutyTankFeedbackKind Kind;
        public float Severity;
        public Vector2 EdgeDir; // нормализованное направление стороны экрана (X, Y)
        public TimeSpan Start;
        public float Duration;
        public bool IsOptics;
    }

    private struct Particle
    {
        public bool Active;
        public Vector2 PosNorm; // 0..1 в пределах viewport
        public Vector2 VelNorm; // 0..1 / сек
        public float Life;
        public float MaxLife;
        public float Size;
        public Color Color;
        public bool IsStreak;
    }

    private readonly List<Pulse> _pulses = new(8);
    private readonly Particle[] _particles = new Particle[MaxParticles];
    private int _nextParticleIndex;
    private uint _rngState = 0x9E3779B9u;

    private bool _reducedMotion;
    private bool _disableFlash;
    private bool _disableBlur;

    private float _fireGlowTarget;
    private float _fireGlow;
    private float _severeDamageTarget;
    private float _severeDamage;
    private float _shockTint;
    private float _shockTintTarget;
    private bool _suppressed;

    public bool Suppressed
    {
        get => _suppressed;
        set
        {
            _suppressed = value;
            if (value)
                ClearEffects();
        }
    }

    public DutyTankCombatFeedbackOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = 147;

        _cfg.OnValueChanged(CCVars.ReducedMotion, OnReducedMotionChanged, invokeImmediately: true);
        _cfg.OnValueChanged(CCVars.DisableFlashEffect, OnDisableFlashChanged, invokeImmediately: true);
        _cfg.OnValueChanged(CCVars.DisableBlurryVision, OnDisableBlurChanged, invokeImmediately: true);
    }

    private void OnReducedMotionChanged(bool value) => _reducedMotion = value;
    private void OnDisableFlashChanged(bool value) => _disableFlash = value;
    private void OnDisableBlurChanged(bool value) => _disableBlur = value;

    protected override void DisposeBehavior()
    {
        _cfg.UnsubValueChanged(CCVars.ReducedMotion, OnReducedMotionChanged);
        _cfg.UnsubValueChanged(CCVars.DisableFlashEffect, OnDisableFlashChanged);
        _cfg.UnsubValueChanged(CCVars.DisableBlurryVision, OnDisableBlurChanged);
        ClearEffects();
        base.DisposeBehavior();
    }

    public void ClearEffects()
    {
        _pulses.Clear();
        for (var i = 0; i < _particles.Length; i++)
            _particles[i].Active = false;

        _fireGlow = 0f;
        _fireGlowTarget = 0f;
        _severeDamage = 0f;
        _severeDamageTarget = 0f;
        _shockTint = 0f;
        _shockTintTarget = 0f;
    }

    public void SetPersistentState(bool onFire, bool severeDamage, float shockStrength)
    {
        _fireGlowTarget = onFire ? 1f : 0f;
        _severeDamageTarget = severeDamage ? 1f : 0f;
        _shockTintTarget = Math.Clamp(shockStrength, 0f, 1f);
    }

    public void Step(float frameTime)
    {
        var dt = Math.Clamp(frameTime, 0f, 0.1f);
        if (dt <= 0f)
            return;

        _fireGlow = MoveToward(_fireGlow, _fireGlowTarget, dt * 1.4f);
        _severeDamage = MoveToward(_severeDamage, _severeDamageTarget, dt * 1.1f);
        _shockTint = MoveToward(_shockTint, _shockTintTarget, dt * 2.2f);

        for (var i = 0; i < _particles.Length; i++)
        {
            if (!_particles[i].Active)
                continue;

            _particles[i].Life += dt;
            if (_particles[i].Life >= _particles[i].MaxLife)
            {
                _particles[i].Active = false;
                continue;
            }

            _particles[i].PosNorm += _particles[i].VelNorm * dt;
            _particles[i].VelNorm *= MathF.Max(0f, 1f - dt * 1.6f);
        }

        var now = _timing.RealTime;
        for (var i = _pulses.Count - 1; i >= 0; i--)
        {
            if ((float) (now - _pulses[i].Start).TotalSeconds >= _pulses[i].Duration)
                _pulses.RemoveAt(i);
        }
    }

    public void PushEvent(
        DutyTankFeedbackKind kind,
        DutyTankFeedbackPerspective perspective,
        float severity,
        DutyTankArmorSector sector,
        bool isOpticsModule,
        bool hasShrapnel)
    {
        if (_suppressed || perspective == DutyTankFeedbackPerspective.ExteriorObserver)
            return;

        var clamped = Math.Clamp(severity, 0f, 1f);
        var duration = kind switch
        {
            DutyTankFeedbackKind.CannonFire => 0.18f,
            DutyTankFeedbackKind.CoaxSustainedFire => 0.09f,
            DutyTankFeedbackKind.LightRicochet => 0.15f,
            DutyTankFeedbackKind.HeavyNonPenHit => 0.36f,
            DutyTankFeedbackKind.NearbyExplosion => 0.55f,
            DutyTankFeedbackKind.DirectRpgOrHeavyHit => 0.65f,
            DutyTankFeedbackKind.Penetration => 1.35f,
            DutyTankFeedbackKind.ModuleDisabled => isOpticsModule ? 0.50f : 0.32f,
            DutyTankFeedbackKind.FireStart => 0.60f,
            DutyTankFeedbackKind.MobilityLoss => 0.38f,
            DutyTankFeedbackKind.SevereDamage => 0.70f,
            DutyTankFeedbackKind.Destroyed => 2.2f,
            _ => 0.25f,
        };

        var edgeDir = SectorToScreenEdge(sector, kind);
        if (_pulses.Count >= 8)
            _pulses.RemoveAt(0);

        _pulses.Add(new Pulse
        {
            Kind = kind,
            Severity = clamped,
            EdgeDir = edgeDir,
            Start = _timing.RealTime,
            Duration = duration,
            IsOptics = isOpticsModule,
        });

        // Частицы (строго ограниченные и только по краям / вдоль удара, центр прицела не закрывается).
        if (_reducedMotion && kind is DutyTankFeedbackKind.CannonFire or DutyTankFeedbackKind.CoaxSustainedFire or DutyTankFeedbackKind.LightRicochet)
            return;

        switch (kind)
        {
            case DutyTankFeedbackKind.LightRicochet:
                SpawnEdgeParticles(edgeDir, count: 4, speed: 0.25f, life: 0.22f, Color.FromHex("#FFDFA0"), streak: true);
                break;
            case DutyTankFeedbackKind.HeavyNonPenHit:
                SpawnEdgeParticles(edgeDir, count: 8, speed: 0.16f, life: 0.45f, Color.FromHex("#C2BFB4"), streak: false);
                break;
            case DutyTankFeedbackKind.NearbyExplosion:
                SpawnAmbientDust(count: 10, Color.FromHex("#B3AA9B"));
                break;
            case DutyTankFeedbackKind.DirectRpgOrHeavyHit:
                SpawnEdgeParticles(edgeDir, count: 14, speed: 0.34f, life: 0.52f, Color.FromHex("#FF9B4A"), streak: true);
                break;
            case DutyTankFeedbackKind.Penetration:
                var sparkCount = hasShrapnel ? 22 : 16;
                SpawnEdgeParticles(edgeDir, count: sparkCount, speed: 0.48f, life: 0.65f, Color.FromHex("#FFC066"), streak: true);
                SpawnAmbientDust(count: 6, Color.FromHex("#A89E90"));
                break;
            case DutyTankFeedbackKind.ModuleDisabled when isOpticsModule:
                SpawnEdgeParticles(Vector2.Zero, count: 8, speed: 0.22f, life: 0.30f, Color.FromHex("#7FD8FF"), streak: true);
                break;
            case DutyTankFeedbackKind.Destroyed:
                SpawnAmbientDust(count: 14, Color.FromHex("#FF8A45"));
                break;
        }
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (_suppressed)
            return false;

        if (_pulses.Count > 0 || _fireGlow > 0.01f || _severeDamage > 0.01f || _shockTint > 0.01f)
            return true;

        for (var i = 0; i < _particles.Length; i++)
        {
            if (_particles[i].Active)
                return true;
        }

        return false;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var bounds = args.ViewportBounds;
        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        var handle = args.ScreenHandle;
        var scale = Math.Max(0.75f, _ui.RootControl.UIScale);
        var now = _timing.RealTime;

        // 1. Постоянное мягкое затемнение периферии при критическом повреждении корпуса.
        if (_severeDamage > 0.01f)
            DrawEdgeVignette(handle, bounds, new Color(0.07f, 0.06f, 0.05f), _severeDamage * 0.16f, 0.09f);

        // 2. Пожар в МТО: медленное низкоинтенсивное тёплое свечение строго по нижнему краю.
        if (_fireGlow > 0.01f && !_disableFlash)
        {
            var pulse = _reducedMotion ? 0.75f : 0.65f + 0.35f * MathF.Sin((float) now.TotalSeconds * 4.2f);
            var bandH = height * 0.09f;
            var alpha = _fireGlow * pulse * 0.12f;
            handle.DrawRect(new UIBox2(bounds.Left, bounds.Bottom - bandH, bounds.Right, bounds.Bottom),
                new Color(0.92f, 0.28f, 0.08f, alpha));
        }

        // 3. Дезориентация/приглушение от серьёзной контузии — мягкая периферийная вуаль без перекрытия центра.
        if (_shockTint > 0.01f && !_disableBlur)
        {
            DrawEdgeVignette(handle, bounds, new Color(0.04f, 0.05f, 0.06f), _shockTint * 0.22f, 0.11f);
        }

        // 4. Дискретные импульсы событий.
        for (var i = 0; i < _pulses.Count; i++)
        {
            var p = _pulses[i];
            var t = Math.Clamp((float) (now - p.Start).TotalSeconds / MathF.Max(p.Duration, 0.01f), 0f, 1f);
            var fade = (1f - t) * (1f - t);

            switch (p.Kind)
            {
                case DutyTankFeedbackKind.CannonFire:
                    DrawDirectionalBand(handle, bounds, Vector2.UnitY, new Color(0.06f, 0.05f, 0.04f), fade * 0.14f * p.Severity, 0.06f);
                    break;

                case DutyTankFeedbackKind.CoaxSustainedFire:
                    DrawDirectionalBand(handle, bounds, Vector2.UnitY, new Color(0.08f, 0.07f, 0.06f), fade * 0.045f, 0.025f);
                    break;

                case DutyTankFeedbackKind.LightRicochet:
                    if (!_disableFlash)
                        DrawDirectionalBand(handle, bounds, p.EdgeDir, new Color(0.95f, 0.85f, 0.55f), fade * 0.10f, 0.045f);
                    break;

                case DutyTankFeedbackKind.HeavyNonPenHit:
                    DrawDirectionalBand(handle, bounds, p.EdgeDir, new Color(0.18f, 0.17f, 0.15f), fade * 0.22f * p.Severity, 0.08f);
                    break;

                case DutyTankFeedbackKind.NearbyExplosion:
                    DrawEdgeVignette(handle, bounds, new Color(0.10f, 0.08f, 0.06f), fade * 0.26f * p.Severity, 0.10f);
                    break;

                case DutyTankFeedbackKind.DirectRpgOrHeavyHit:
                    DrawEdgeVignette(handle, bounds, new Color(0.08f, 0.05f, 0.03f), fade * 0.28f * p.Severity, 0.11f);
                    if (!_disableFlash)
                        DrawDirectionalBand(handle, bounds, p.EdgeDir, new Color(1.0f, 0.52f, 0.16f), fade * 0.24f * p.Severity, 0.08f);
                    break;

                case DutyTankFeedbackKind.Penetration:
                    var breachFade = MathF.Max(0f, 1f - t * 2.4f);
                    DrawEdgeVignette(handle, bounds, new Color(0.12f, 0.03f, 0.02f), fade * 0.30f * p.Severity, 0.12f);
                    if (!_disableFlash && breachFade > 0.01f)
                        DrawDirectionalBand(handle, bounds, p.EdgeDir, new Color(1.0f, 0.42f, 0.18f), breachFade * 0.30f * p.Severity, 0.09f);
                    break;

                case DutyTankFeedbackKind.ModuleDisabled when p.IsOptics:
                    DrawOpticsBorderGlitch(handle, bounds, fade, (float) now.TotalSeconds, scale);
                    break;

                case DutyTankFeedbackKind.MobilityLoss:
                    DrawDirectionalBand(handle, bounds, Vector2.UnitY, new Color(0.45f, 0.24f, 0.08f), fade * 0.18f, 0.065f);
                    break;

                case DutyTankFeedbackKind.FireStart:
                    if (!_disableFlash)
                        DrawDirectionalBand(handle, bounds, Vector2.UnitY, new Color(0.95f, 0.32f, 0.10f), fade * 0.20f, 0.085f);
                    break;

                case DutyTankFeedbackKind.SevereDamage:
                    DrawEdgeVignette(handle, bounds, new Color(0.35f, 0.10f, 0.06f), fade * 0.24f, 0.10f);
                    break;

                case DutyTankFeedbackKind.Destroyed:
                    DrawEdgeVignette(handle, bounds, new Color(0.08f, 0.02f, 0.01f), fade * 0.46f, 0.16f);
                    if (!_disableFlash && t < 0.28f)
                    {
                        var flash = (1f - t / 0.28f) * 0.32f;
                        DrawEdgeVignette(handle, bounds, new Color(1.0f, 0.42f, 0.12f), flash, 0.11f);
                    }
                    break;
            }
        }

        // 5. Ограниченные частицы (пыль и искры по краям).
        for (var i = 0; i < _particles.Length; i++)
        {
            var pt = _particles[i];
            if (!pt.Active)
                continue;

            var lifeT = pt.Life / pt.MaxLife;
            var alpha = (1f - lifeT) * 0.65f;
            if (alpha <= 0.01f)
                continue;

            if (_disableFlash && pt.IsStreak)
                alpha *= 0.45f;

            var screenPos = new Vector2(
                bounds.Left + pt.PosNorm.X * width,
                bounds.Top + pt.PosNorm.Y * height);

            var color = pt.Color.WithAlpha(alpha);
            if (pt.IsStreak)
            {
                var tail = screenPos - pt.VelNorm * new Vector2(width, height) * 0.045f;
                handle.DrawLine(tail, screenPos, color);
            }
            else
            {
                handle.DrawCircle(screenPos, pt.Size * scale, color, filled: true);
            }
        }
    }

    private static void DrawEdgeVignette(
        DrawingHandleScreen handle,
        UIBox2i bounds,
        Color color,
        float alpha,
        float thicknessNorm)
    {
        if (alpha <= 0.004f)
            return;

        var w = bounds.Width;
        var h = bounds.Height;
        var side = w * thicknessNorm;
        var top = h * thicknessNorm;
        var outer = color.WithAlpha(alpha);
        var inner = color.WithAlpha(alpha * 0.42f);

        // Двухступенчатая полоса по периметру — мягче, чем резкий прямоугольник, и не трогает центр экрана.
        handle.DrawRect(new UIBox2(bounds.Left, bounds.Top, bounds.Left + side * 0.5f, bounds.Bottom), outer);
        handle.DrawRect(new UIBox2(bounds.Left + side * 0.5f, bounds.Top, bounds.Left + side, bounds.Bottom), inner);

        handle.DrawRect(new UIBox2(bounds.Right - side * 0.5f, bounds.Top, bounds.Right, bounds.Bottom), outer);
        handle.DrawRect(new UIBox2(bounds.Right - side, bounds.Top, bounds.Right - side * 0.5f, bounds.Bottom), inner);

        handle.DrawRect(new UIBox2(bounds.Left + side, bounds.Top, bounds.Right - side, bounds.Top + top * 0.5f), outer);
        handle.DrawRect(new UIBox2(bounds.Left + side, bounds.Top + top * 0.5f, bounds.Right - side, bounds.Top + top), inner);

        handle.DrawRect(new UIBox2(bounds.Left + side, bounds.Bottom - top * 0.5f, bounds.Right - side, bounds.Bottom), outer);
        handle.DrawRect(new UIBox2(bounds.Left + side, bounds.Bottom - top, bounds.Right - side, bounds.Bottom - top * 0.5f), inner);
    }

    private static void DrawDirectionalBand(
        DrawingHandleScreen handle,
        UIBox2i bounds,
        Vector2 edgeDir,
        Color color,
        float alpha,
        float thicknessNorm)
    {
        if (alpha <= 0.004f)
            return;

        var w = bounds.Width;
        var h = bounds.Height;
        var c = color.WithAlpha(alpha);

        if (edgeDir.LengthSquared() < 0.01f)
        {
            DrawEdgeVignette(handle, bounds, color, alpha * 0.7f, thicknessNorm);
            return;
        }

        if (MathF.Abs(edgeDir.Y) >= MathF.Abs(edgeDir.X))
        {
            var band = h * thicknessNorm;
            if (edgeDir.Y < 0f)
                handle.DrawRect(new UIBox2(bounds.Left, bounds.Top, bounds.Right, bounds.Top + band), c);
            else
                handle.DrawRect(new UIBox2(bounds.Left, bounds.Bottom - band, bounds.Right, bounds.Bottom), c);
        }
        else
        {
            var band = w * thicknessNorm;
            if (edgeDir.X < 0f)
                handle.DrawRect(new UIBox2(bounds.Left, bounds.Top, bounds.Left + band, bounds.Bottom), c);
            else
                handle.DrawRect(new UIBox2(bounds.Right - band, bounds.Top, bounds.Right, bounds.Bottom), c);
        }
    }

    private static void DrawOpticsBorderGlitch(
        DrawingHandleScreen handle,
        UIBox2i bounds,
        float fade,
        float time,
        float scale)
    {
        var w = bounds.Width;
        var h = bounds.Height;
        var stripColor = Color.FromHex("#7FD8FF").WithAlpha(fade * 0.34f);
        var bandW = MathF.Min(w * 0.14f, 110f * scale);

        for (var i = 0; i < 6; i++)
        {
            var yNorm = ((MathF.Sin(time * 37f + i * 2.1f) * 0.5f) + 0.5f);
            var y = bounds.Top + yNorm * h;
            var barH = 2.5f * scale;
            handle.DrawRect(new UIBox2(bounds.Left, y, bounds.Left + bandW * (0.4f + (i % 3) * 0.3f), y + barH), stripColor);
            handle.DrawRect(new UIBox2(bounds.Right - bandW * (0.4f + ((i + 1) % 3) * 0.3f), y + barH, bounds.Right, y + barH * 2f), stripColor);
        }
    }

    private static Vector2 SectorToScreenEdge(DutyTankArmorSector sector, DutyTankFeedbackKind kind)
    {
        if (kind == DutyTankFeedbackKind.CannonFire || kind == DutyTankFeedbackKind.CoaxSustainedFire)
            return Vector2.UnitY;

        return sector switch
        {
            DutyTankArmorSector.Front => -Vector2.UnitY,
            DutyTankArmorSector.Rear => Vector2.UnitY,
            DutyTankArmorSector.Left => -Vector2.UnitX,
            DutyTankArmorSector.Right => Vector2.UnitX,
            _ => Vector2.Zero,
        };
    }

    private void SpawnEdgeParticles(Vector2 edgeDir, int count, float speed, float life, Color color, bool streak)
    {
        if (edgeDir.LengthSquared() < 0.01f)
            edgeDir = new Vector2(NextFloat(-1f, 1f), NextFloat(-1f, 1f));

        for (var i = 0; i < count; i++)
        {
            Vector2 pos;
            Vector2 inward;
            if (MathF.Abs(edgeDir.Y) >= MathF.Abs(edgeDir.X))
            {
                pos = new Vector2(NextFloat(0.06f, 0.94f), edgeDir.Y < 0f ? NextFloat(0.0f, 0.06f) : NextFloat(0.94f, 1.0f));
                inward = new Vector2(NextFloat(-0.35f, 0.35f), edgeDir.Y < 0f ? 1f : -1f);
            }
            else
            {
                pos = new Vector2(edgeDir.X < 0f ? NextFloat(0.0f, 0.06f) : NextFloat(0.94f, 1.0f), NextFloat(0.06f, 0.94f));
                inward = new Vector2(edgeDir.X < 0f ? 1f : -1f, NextFloat(-0.35f, 0.35f));
            }

            AddParticle(pos, inward.Normalized() * speed * NextFloat(0.6f, 1.25f), life * NextFloat(0.65f, 1.15f), NextFloat(1.5f, 3.0f), color, streak);
        }
    }

    private void SpawnAmbientDust(int count, Color color)
    {
        for (var i = 0; i < count; i++)
        {
            // Пыль держим в крайнем кольце viewport, не загромождая прицел.
            var side = i % 4;
            var pos = side switch
            {
                0 => new Vector2(NextFloat(0.02f, 0.14f), NextFloat(0.08f, 0.92f)),
                1 => new Vector2(NextFloat(0.86f, 0.98f), NextFloat(0.08f, 0.92f)),
                2 => new Vector2(NextFloat(0.10f, 0.90f), NextFloat(0.02f, 0.14f)),
                _ => new Vector2(NextFloat(0.10f, 0.90f), NextFloat(0.86f, 0.98f)),
            };
            var vel = new Vector2(NextFloat(-0.06f, 0.06f), NextFloat(-0.03f, 0.08f));
            AddParticle(pos, vel, NextFloat(0.45f, 0.95f), NextFloat(1.8f, 3.4f), color, streak: false);
        }
    }

    private void AddParticle(Vector2 pos, Vector2 vel, float maxLife, float size, Color color, bool streak)
    {
        ref var slot = ref _particles[_nextParticleIndex];
        _nextParticleIndex = (_nextParticleIndex + 1) % _particles.Length;

        slot.Active = true;
        slot.PosNorm = pos;
        slot.VelNorm = vel;
        slot.Life = 0f;
        slot.MaxLife = MathF.Max(0.1f, maxLife);
        slot.Size = size;
        slot.Color = color;
        slot.IsStreak = streak;
    }

    private float NextFloat(float min, float max)
    {
        _rngState ^= _rngState << 13;
        _rngState ^= _rngState >> 17;
        _rngState ^= _rngState << 5;
        var norm = (_rngState & 0x00FFFFFFu) / (float) 0x01000000u;
        return min + (max - min) * norm;
    }

    private static float MoveToward(float current, float target, float maxDelta)
    {
        if (current < target)
            return MathF.Min(target, current + maxDelta);
        return MathF.Max(target, current - maxDelta);
    }
}
