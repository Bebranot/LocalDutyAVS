// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Duty.Heartbeat;
using Content.Shared._Duty.Drugs;
using Content.Shared._Duty.Heartbeat;
using Content.Shared.EntityEffects;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Drugs;

/// <summary>
/// Превращает тики метаболизма (<see cref="DutyDrugDose"/>) в плавное состояние под веществами:
/// нагрузка быстро копится и затухает, интенсивность догоняет её с разной скоростью по классам,
/// толерантность слегка гасит эффект при долгом употреблении. Геймплейных штрафов нет —
/// только сетевые значения для визуала клиента, фразы владельцу и пульс.
/// Подписка на (MobStateComponent, EntityEffectEvent&lt;DutyDrugDose&gt;) своя — дублей нет.
/// </summary>
public sealed partial class DutyDrugSystem : EntityEffectSystem<MobStateComponent, DutyDrugDose>
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private HeartbeatSystem _heartbeat = default!;

    private const float UpdateInterval = 0.5f;
    private const float MaxLoad = 1.5f;

    /// <summary>
    /// Множитель значений из YAML. Эффект срабатывает каждый тик метаболизма (~1 с), а scale почти
    /// всегда 1, поэтому сила дозы определяется числом тиков. С ним «Opioid: 0.3» у морфина
    /// (1 ед./с) даёт нагрузку ≈1.0 к концу 15 ед. и ≈0.4 от 5 ед., а значения в YAML читаются
    /// как относительная сила вещества, без мелких дробей.
    /// </summary>
    private const float YamlToLoadPerTick = 0.25f;

    // Период полураспада нагрузки ~20 с: ln2 / 20.
    private const float LoadDecayRate = 0.034657f;

    private const float ToleranceCap = 0.4f;
    private const float ToleranceGrowDiv = 600f;
    // 0.4 -> 0 за ~15 минут.
    private const float ToleranceDecayPerSec = ToleranceCap / 900f;

    private const float StimulantScale = 0.6f;
    private const float CrashPeakThreshold = 0.4f;
    private const float CrashDecaySeconds = 120f;

    private const float NetDeltaThreshold = 0.04f;
    private const float SnapZero = 0.02f;

    private const float PhraseThreshold = 0.25f;
    private const float StrongThreshold = 0.7f;
    private const float PhraseMin = 25f;
    private const float PhraseMax = 45f;

    // Постоянные времени сглаживания (секунды): рост / спад по классам.
    private static readonly float[] RiseTau = { 5f, 6f, 10f, 25f, 8f };
    private static readonly float[] FallTau = { 30f, 60f, 60f, 90f, 40f };

    private static readonly string[] ClassNames =
    {
        "stimulant", "opioid", "cannabinoid", "psychedelic", "dissociative",
    };

    // Сколько обычных / «сильных» вариантов фраз лежит в локали по классам (+ отходняк последним).
    private static readonly int[] NormalCount = { 5, 5, 5, 5, 4, 4 };
    private static readonly int[] StrongCount = { 3, 3, 2, 3, 2, 0 };

    // Компоненты нельзя снимать прямо во время перебора запроса — копим и снимаем после.
    private readonly List<EntityUid> _toRemove = new();

    private float _accumulator;

    /// <summary>
    /// args.Scale — доля ставки метаболизма, реально убранная за тик (0..1, обычно ровно 1,
    /// пока реагента хватает; меньше — на последнем остатке).
    /// </summary>
    protected override void Effect(Entity<MobStateComponent> entity, ref EntityEffectEvent<DutyDrugDose> args)
    {
        var effect = args.Effect;
        var scale = args.Scale;

        var load = EnsureComp<DutyDrugLoadComponent>(entity);
        EnsureComp<DutyDrugStateComponent>(entity);

        if (effect.Clear)
        {
            if (effect.Classes.Count == 0)
            {
                Reduce(load, DutyDrugClass.Psychedelic, 0.3f * scale);
                Reduce(load, DutyDrugClass.Dissociative, 0.3f * scale);
            }
            else
            {
                foreach (var (cls, value) in effect.Classes)
                {
                    Reduce(load, cls, value * scale);
                }
            }

            return;
        }

        foreach (var (cls, value) in effect.Classes)
        {
            var i = (int) cls;
            load.Load[i] = Math.Clamp(load.Load[i] + value * scale * YamlToLoadPerTick, 0f, MaxLoad);
        }
    }

    private static void Reduce(DutyDrugLoadComponent load, DutyDrugClass cls, float amount)
    {
        var i = (int) cls;
        load.Load[i] = Math.Max(0f, load.Load[i] - amount);
        load.Intensity[i] = Math.Max(0f, load.Intensity[i] - amount);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < UpdateInterval)
            return;

        var dt = _accumulator;
        _accumulator = 0f;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DutyDrugLoadComponent, DutyDrugStateComponent>();
        while (query.MoveNext(out var uid, out var load, out var state))
        {
            Step(uid, load, state, dt, now);
        }

        foreach (var uid in _toRemove)
        {
            RemComp<DutyDrugLoadComponent>(uid);
            RemComp<DutyDrugStateComponent>(uid);
        }

        _toRemove.Clear();
    }

    private void Step(EntityUid uid, DutyDrugLoadComponent load, DutyDrugStateComponent state, float dt, TimeSpan now)
    {
        var decay = MathF.Exp(-LoadDecayRate * dt);
        var maxIntensity = 0f;

        // Нагрузка, интенсивность и толерантность.
        for (var i = 0; i < DutyDrugLoadComponent.ClassCount; i++)
        {
            var l = load.Load[i] * decay;
            if (l < 0.005f)
                l = 0f;
            load.Load[i] = l;

            var target = Math.Clamp(l, 0f, 1f);
            var cur = load.Intensity[i];
            var tau = target > cur ? RiseTau[i] : FallTau[i];
            cur += (target - cur) * (1f - MathF.Exp(-dt / tau));
            if (cur < 0.005f && target == 0f)
                cur = 0f;
            load.Intensity[i] = cur;

            if (cur > maxIntensity)
                maxIntensity = cur;
        }

        if (maxIntensity > SnapZero)
            load.Tolerance = Math.Min(ToleranceCap, load.Tolerance + maxIntensity * dt / ToleranceGrowDiv);
        else
            load.Tolerance = Math.Max(0f, load.Tolerance - ToleranceDecayPerSec * dt);

        // Отходняк стимулятора: только визуал и фразы.
        var stim = load.Intensity[(int) DutyDrugClass.Stimulant];
        if (stim > load.StimPeak)
            load.StimPeak = stim;

        if (!load.CrashLatched && load.StimPeak > CrashPeakThreshold && stim < 0.5f * load.StimPeak)
        {
            load.StimCrash = Math.Max(load.StimCrash, Math.Min(1f, load.StimPeak));
            load.StimPeak = 0f;
            load.CrashLatched = true;
        }
        else if (load.StimCrash > 0f)
        {
            load.StimCrash = Math.Max(0f, load.StimCrash - dt / CrashDecaySeconds);
        }

        if (load.CrashLatched && stim < 0.05f)
        {
            load.CrashLatched = false;
            load.StimPeak = 0f;
        }

        // Итоговые сетевые значения.
        var k = 1f - load.Tolerance;
        var changed = false;
        var anyActive = load.StimCrash > 0f;

        for (var i = 0; i < DutyDrugLoadComponent.ClassCount; i++)
        {
            var cls = (DutyDrugClass) i;
            var v = load.Intensity[i] * k;
            if (cls == DutyDrugClass.Stimulant)
                v *= StimulantScale;
            if (v < SnapZero)
                v = 0f;

            if (v > 0f)
                anyActive = true;

            var old = state.Get(cls);
            if (MathF.Abs(v - old) > NetDeltaThreshold || (v == 0f) != (old == 0f))
            {
                state.Set(cls, v);
                changed = true;
            }
        }

        var crash = load.StimCrash < SnapZero ? 0f : load.StimCrash;
        if (MathF.Abs(crash - state.StimCrash) > NetDeltaThreshold || (crash == 0f) != (state.StimCrash == 0f))
        {
            state.StimCrash = crash;
            changed = true;
        }

        if (changed)
            Dirty(uid, state);

        // Пульс: заметный стимулятор держит лёгкое сердцебиение.
        var wantBeat = state.Stimulant > 0.5f ? HeartbeatLevel.Light : HeartbeatLevel.None;
        if (wantBeat != load.AppliedHeartbeat)
        {
            load.AppliedHeartbeat = wantBeat;
            _heartbeat.SetDrugMinLevel(uid, wantBeat);
        }

        if (anyActive)
        {
            TryPhrases(uid, load, state, now);
            return;
        }

        // Всё затихло: убираем компоненты, когда нет ни остатков нагрузки, ни толерантности.
        if (load.Tolerance > 0f)
            return;

        for (var i = 0; i < DutyDrugLoadComponent.ClassCount; i++)
        {
            if (load.Load[i] > 0f || load.Intensity[i] > 0f)
                return;
        }

        if (load.AppliedHeartbeat != HeartbeatLevel.None)
            _heartbeat.SetDrugMinLevel(uid, HeartbeatLevel.None);

        _toRemove.Add(uid);
    }

    private void TryPhrases(EntityUid uid, DutyDrugLoadComponent load, DutyDrugStateComponent state, TimeSpan now)
    {
        // Мёртвым и в крите внутренние ощущения не показываем.
        if (!_mobState.IsAlive(uid))
            return;

        for (var i = 0; i <= DutyDrugLoadComponent.CrashPhraseIndex; i++)
        {
            var isCrash = i == DutyDrugLoadComponent.CrashPhraseIndex;
            var value = isCrash ? state.StimCrash : state.Get((DutyDrugClass) i);
            if (value <= PhraseThreshold)
                continue;

            // Первый раз только планируем: сообщение не должно выскочить в ту же секунду, что и доза.
            if (load.NextPhrase[i] == TimeSpan.Zero)
            {
                load.NextPhrase[i] = now + TimeSpan.FromSeconds(_random.NextFloat(5f, 15f));
                continue;
            }

            if (now < load.NextPhrase[i])
                continue;

            load.NextPhrase[i] = now + TimeSpan.FromSeconds(_random.NextFloat(PhraseMin, PhraseMax));

            // Стимулятор в сети режется до 0.6, а «сильность» меряем по полной шкале.
            var level = i == (int) DutyDrugClass.Stimulant ? value / StimulantScale : value;
            var name = isCrash ? "crash" : ClassNames[i];

            string key;
            if (level > StrongThreshold && StrongCount[i] > 0 && _random.Prob(0.5f))
                key = $"duty-drug-{name}-strong-{_random.Next(1, StrongCount[i] + 1)}";
            else
                key = $"duty-drug-{name}-{_random.Next(1, NormalCount[i] + 1)}";

            // Только владельцу тела, чтобы окружающие не видели «внутренних» ощущений.
            _popup.PopupEntity(Loc.GetString(key), uid, uid, PopupType.Small);
        }
    }
}
