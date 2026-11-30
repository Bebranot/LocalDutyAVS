// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Drugs;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Drugs;

/// <summary>
/// Клиентская часть эффектов веществ: сглаживает сетевые интенсивности классов
/// (сервер шлёт их ступеньками раз в ~0.5 с) и переводит их в униформы шейдера.
/// Каждый класс даёт свои физиологические признаки, а не общую «радугу»:
/// например, опиоид сужает зрачки (темнее по краям) и роняет веки, а психоделик
/// заставляет картинку «дышать». Плюс лёгкое покачивание камеры для каннабиноида и диссоциатива.
/// </summary>
public sealed partial class DutyDrugOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayMan = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>Скорость доводки отображаемых значений до сетевых, ед./с: шаги сервера не видны.</summary>
    private const float SmoothRate = 0.6f;

    /// <summary>Ниже этого суммарного уровня оверлей не рисуется вовсе (лишний проход по экрану).</summary>
    private const float ActiveThreshold = 0.01f;

    private DutyDrugOverlay _overlay = default!;
    private bool _reducedMotion;

    // Отображаемые (сглаженные) интенсивности.
    private float _stim, _opioid, _canna, _psy, _diss, _crash;

    private float _huePhase;

    // «Клевание носом»: веки на пике опиоида периодически падают на секунду-две.
    private float _nodTimer = 10f;
    private float _nodElapsed = -1f;
    private float _nodDuration;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new DutyDrugOverlay();
        _overlayMan.AddOverlay(_overlay);

        // Та же настройка «уменьшить движение», что глушила радужный оверлей.
        Subs.CVar(_cfg, CCVars.DisableRainbowOverlay, v => _reducedMotion = v, true);

        SubscribeLocalEvent<DutyDrugStateComponent, GetEyeOffsetEvent>(OnGetEyeOffset);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayMan.RemoveOverlay(_overlay);
    }

    /// <summary>
    /// Сглаженная интенсивность опиоида у локального игрока — ей гасятся вспышки боли.
    /// </summary>
    public float LocalOpioid => _opioid;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        TryComp<DutyDrugStateComponent>(_player.LocalEntity, out var state);

        var step = SmoothRate * frameTime;
        _stim = Approach(_stim, state?.Stimulant ?? 0f, step);
        _opioid = Approach(_opioid, state?.Opioid ?? 0f, step);
        _canna = Approach(_canna, state?.Cannabinoid ?? 0f, step);
        _psy = Approach(_psy, state?.Psychedelic ?? 0f, step);
        _diss = Approach(_diss, state?.Dissociative ?? 0f, step);
        _crash = Approach(_crash, state?.StimCrash ?? 0f, step);

        var total = _stim + _opioid + _canna + _psy + _diss + _crash;
        _overlay.Active = total > ActiveThreshold;
        if (!_overlay.Active)
        {
            _nodElapsed = -1f;
            _huePhase = 0f;
            return;
        }

        var motion = _reducedMotion ? 0f : 1f;

        // Стимулятор: мидриаз — свет режет глаза, картинка чуть контрастнее. Слабо, без «кайфа».
        // Отходняк: мир сереет и тускнеет.
        // Опиоид: миоз и седация — темнее и мягче по краям, тёплый тон.
        // Каннабиноид: краски ярче, мягкая виньетка, медленное плавание.
        // Психоделик: насыщенность, дыхание стен, дрейф оттенка, цветные кромки на пике.
        // Диссоциатив: обесцвечивание, туннель, двоение.
        _overlay.Saturation = 1f + 0.05f * _stim + 0.25f * _canna + 0.45f * _psy
                              - 0.1f * _opioid - 0.5f * _diss - 0.3f * _crash;
        _overlay.Contrast = 1f + 0.08f * _stim + 0.05f * _psy - 0.05f * _opioid - 0.06f * _crash;
        _overlay.Highlight = 0.6f * _stim + 0.2f * _psy;
        _overlay.Warmth = 0.6f * _opioid + 0.25f * _canna;
        _overlay.Vignette = 0.55f * _opioid + 0.3f * _canna + 0.6f * _diss + 0.2f * _crash;
        _overlay.Tunnel = Math.Clamp(0.25f * _opioid + 0.7f * _diss, 0f, 1f);
        _overlay.EdgeBlur = Math.Clamp(0.5f * _opioid + 0.2f * _canna + 0.6f * _diss, 0f, 1f);
        _overlay.Warp = 0.9f * _psy * motion;
        _overlay.Wobble = (0.6f * _canna + 0.5f * _diss) * motion;
        _overlay.Chroma = (SmoothStep(0.5f, 1f, _psy) + 0.3f * _diss) * motion;
        _overlay.Ghost = SmoothStep(0.2f, 1f, _diss);

        // Оттенок плывёт медленно и возвращается, а не крутится по кругу радугой.
        _huePhase += frameTime * 0.25f;
        _overlay.HueShift = MathF.Sin(_huePhase) * 0.9f * _psy * motion;

        _overlay.Fade = UpdateNod(frameTime) + 0.05f * _crash;
    }

    /// <summary>
    /// «Провал век» на сильном опиоиде: через случайные 8–20 с экран на 1–2 с плавно темнеет
    /// и возвращается — как будто персонаж клюёт носом. Чем сильнее доза, тем глубже провал.
    /// </summary>
    private float UpdateNod(float frameTime)
    {
        var depth = Math.Clamp((_opioid - 0.55f) * 1.6f, 0f, 0.7f);
        if (depth <= 0f)
        {
            _nodElapsed = -1f;
            return 0f;
        }

        if (_nodElapsed < 0f)
        {
            _nodTimer -= frameTime;
            if (_nodTimer > 0f)
                return 0f;

            _nodElapsed = 0f;
            _nodDuration = _random.NextFloat(1f, 2f);
        }

        _nodElapsed += frameTime;
        var t = _nodElapsed / _nodDuration;
        if (t >= 1f)
        {
            _nodElapsed = -1f;
            _nodTimer = _random.NextFloat(8f, 20f);
            return 0f;
        }

        // Медленно опускаются, резко поднимаются: персонаж «просыпается».
        var envelope = t < 0.75f ? SmoothStep(0f, 0.75f, t) : 1f - (t - 0.75f) / 0.25f;
        return depth * envelope;
    }

    private void OnGetEyeOffset(Entity<DutyDrugStateComponent> ent, ref GetEyeOffsetEvent args)
    {
        if (ent.Owner != _player.LocalEntity || _reducedMotion)
            return;

        var amount = 0.5f * _canna + _diss;
        if (amount <= 0.01f)
            return;

        // Медленное покачивание «оторванного» восприятия: мир чуть отстаёт и плывёт.
        var t = (float) _timing.RealTime.TotalSeconds;
        var offset = new Vector2(MathF.Sin(t * 0.6f), MathF.Cos(t * 0.45f)) * (0.08f * amount);
        args.Offset += offset;
    }

    private static float Approach(float current, float target, float step)
    {
        if (current < target)
            return MathF.Min(current + step, target);
        return MathF.Max(current - step, target);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
