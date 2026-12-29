// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Crew;

/// <summary>
/// Авторитетное состояние боевого/аварийного напряжения конкретного танка (независимо по машинам).
/// Вычисляет тон <see cref="DutyTankMarkTone"/> (Regular / Combat / Panic) на основе реальных повреждений,
/// пожара, отказа критических узлов, состояния экипажа и окна недавнего боя с гистерезисом восстановления.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankCombatStateComponent : Component
{
    /// <summary>Время последнего реального попадания по корпусу или узлам.</summary>
    [ViewVariables]
    public TimeSpan? LastHitTime;

    /// <summary>Время последней тяжёлой аварии/паники (пожар, критическая поломка, тяжелая потеря экипажа).</summary>
    [ViewVariables]
    public TimeSpan? LastPanicTriggerTime;

    /// <summary>Последнее зафиксированное значение целостности корпуса для обнаружения урона.</summary>
    [ViewVariables]
    public float? LastHullIntegrity;

    /// <summary>Гистерезис состояния корпуса (предотвращает дребезг у границы порога).</summary>
    [ViewVariables]
    public bool HullInPanic;

    [ViewVariables]
    public bool HullInCombat;

    /// <summary>Гистерезис состояния модулей.</summary>
    [ViewVariables]
    public bool ModulesInCombat;
}

/// <summary>
/// Единый серверный оценщик боевого и аварийного состояния танка Т-90М.
/// Переиспользуется и голосовым каналом экипажа, и докладами дальности по меткам командира.
/// </summary>
public sealed class DutyTankCombatStateSystem : EntitySystem
{
    [Dependency] private DutyTankCrewMembershipSystem _crewMembership = default!;
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Окно сохранения боевого тона после последнего попадания/урона.</summary>
    public static readonly TimeSpan CombatHoldWindow = TimeSpan.FromSeconds(20);

    /// <summary>Окно короткого удержания паники после снятия критического триггера (пожар потушен, пробитие).</summary>
    public static readonly TimeSpan PanicHoldWindow = TimeSpan.FromSeconds(8);

    // Пороги с гистерезисом: вход строже выхода, чтобы тон не «мигал» на границе.
    public const float PanicHullEnterFraction = 0.35f;
    public const float PanicHullExitFraction = 0.45f;
    public const float CombatHullEnterFraction = 0.90f;
    public const float CombatHullExitFraction = 0.95f;
    public const float CombatModuleEnterFraction = 0.90f;
    public const float CombatModuleExitFraction = 0.95f;

    /// <summary>Минимальный урон члена экипажа, чтобы удерживать боевой тон (совпадает с порогом автодоклада ранения).</summary>
    public const float MinorCrewInjuryThreshold = 10f;
    private static readonly FixedPoint2 MinorCrewInjuryThresholdFp = FixedPoint2.New(MinorCrewInjuryThreshold);

    /// <summary>Минимальный урон пробития, который кратковременно удерживает панику.</summary>
    private const float PanicPenetratingDamageThreshold = 55f;

    private static readonly DutyTankModule[] CriticalModules =
    {
        DutyTankModule.Engine,
        DutyTankModule.Autoloader,
        DutyTankModule.TurretDrive,
        DutyTankModule.GunBreech,
        DutyTankModule.AmmoRack,
    };

    private static readonly DutyTankModule[] AllModules = Enum.GetValues<DutyTankModule>();

    private EntityQuery<DamageableComponent> _damageQuery;
    private readonly HashSet<EntityUid> _crewBuffer = new();

    public override void Initialize()
    {
        _damageQuery = GetEntityQuery<DamageableComponent>();

        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        var query = EntityQueryEnumerator<DutyTankCombatStateComponent>();
        while (query.MoveNext(out var uid, out _))
            RemCompDeferred<DutyTankCombatStateComponent>(uid);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        if (TerminatingOrDeleted(ev.Tank))
            return;

        if (ev.New < ev.Old)
        {
            var state = EnsureComp<DutyTankCombatStateComponent>(ev.Tank);
            var now = _timing.CurTime;
            state.LastHitTime = now;

            // Отказ критического узла фиксирует кратковременное окно паники.
            if (ev.Old > 0f && ev.New <= 0f && Array.IndexOf(CriticalModules, ev.Module) >= 0)
                state.LastPanicTriggerTime = now;
        }
    }

    private void OnFireChanged(ref DutyTankFireChangedEvent ev)
    {
        if (TerminatingOrDeleted(ev.Tank))
            return;

        var state = EnsureComp<DutyTankCombatStateComponent>(ev.Tank);
        if (ev.OnFire)
            state.LastPanicTriggerTime = _timing.CurTime;
    }

    /// <summary>
    /// Фиксирует реальное попадание по танку (включая непробития и рикошеты).
    /// </summary>
    public void RecordHit(EntityUid tank, bool penetrated = false, float damage = 0f, TimeSpan? now = null)
    {
        if (TerminatingOrDeleted(tank))
            return;

        var timestamp = now ?? _timing.CurTime;
        var state = EnsureComp<DutyTankCombatStateComponent>(tank);
        state.LastHitTime = timestamp;

        if (penetrated && damage >= PanicPenetratingDamageThreshold)
            state.LastPanicTriggerTime = timestamp;
    }

    /// <summary>
    /// Фиксирует ранение или тяжёлую потерю в экипаже танка.
    /// </summary>
    public void RecordCrewCasualty(EntityUid tank, bool fatalOrCritical, TimeSpan? now = null)
    {
        if (TerminatingOrDeleted(tank))
            return;

        var timestamp = now ?? _timing.CurTime;
        var state = EnsureComp<DutyTankCombatStateComponent>(tank);
        state.LastHitTime = timestamp;

        if (fatalOrCritical)
            state.LastPanicTriggerTime = timestamp;
    }

    /// <summary>
    /// Возвращает актуальный эмоциональный тон танка (<see cref="DutyTankMarkTone"/>)
    /// без внешней информации о целях.
    /// </summary>
    public DutyTankMarkTone EvaluateState(EntityUid tank, TimeSpan? now = null)
    {
        return EvaluateState(tank, hasExternalCombatThreat: false, now);
    }

    /// <summary>
    /// Возвращает актуальный эмоциональный тон танка (<see cref="DutyTankMarkTone"/>)
    /// с учётом видимой командиром внешней угрозы (без утечки скрытых целей).
    /// </summary>
    public DutyTankMarkTone EvaluateState(EntityUid tank, bool hasExternalCombatThreat, TimeSpan? now = null)
    {
        if (TerminatingOrDeleted(tank))
            return DutyTankMarkTone.Regular;

        var timestamp = now ?? _timing.CurTime;
        var state = EnsureComp<DutyTankCombatStateComponent>(tank);

        // Обновляем дельту целостности корпуса.
        float? hullFraction = null;
        if (TryComp<HardpointIntegrityComponent>(tank, out var hull) && hull.MaxIntegrity > 0f)
        {
            if (state.LastHullIntegrity is { } previous && hull.Integrity < previous - 0.01f)
                state.LastHitTime = timestamp;

            state.LastHullIntegrity = hull.Integrity;
            hullFraction = hull.Integrity / hull.MaxIntegrity;
        }

        // Обновляем гистерезис корпуса.
        if (hullFraction is { } frac)
        {
            if (frac < PanicHullEnterFraction)
                state.HullInPanic = true;
            else if (frac >= PanicHullExitFraction)
                state.HullInPanic = false;

            if (frac < CombatHullEnterFraction)
                state.HullInCombat = true;
            else if (frac >= CombatHullExitFraction)
                state.HullInCombat = false;
        }
        else
        {
            state.HullInPanic = false;
            state.HullInCombat = false;
        }

        // Проверяем узлы и пожар.
        var anyCriticalDown = false;
        var anyModuleEnterCombat = false;
        var allModulesExitCombat = true;
        var onFire = false;

        if (TryComp<DutyTankModulesComponent>(tank, out var modules))
        {
            onFire = modules.OnFire;

            foreach (var critical in CriticalModules)
            {
                if (!_modules.IsWorking(tank, critical, modules))
                {
                    anyCriticalDown = true;
                    break;
                }
            }

            foreach (var module in AllModules)
            {
                var moduleFrac = _modules.GetFraction(tank, module, modules);
                if (moduleFrac < CombatModuleEnterFraction)
                    anyModuleEnterCombat = true;
                if (moduleFrac < CombatModuleExitFraction)
                    allModulesExitCombat = false;
            }
        }

        if (anyModuleEnterCombat)
            state.ModulesInCombat = true;
        else if (allModulesExitCombat)
            state.ModulesInCombat = false;

        // Проверяем экипаж.
        _crewBuffer.Clear();
        _crewMembership.GetCrewMembers(tank, _crewBuffer);

        var anyCrewIncapacitated = false;
        var anyMinorCrewInjury = false;
        foreach (var member in _crewBuffer)
        {
            if (TerminatingOrDeleted(member))
                continue;

            if (_mobState.IsIncapacitated(member))
            {
                anyCrewIncapacitated = true;
                break;
            }

            if (_damageQuery.TryComp(member, out var dmg) && _damageable.GetTotalDamage((member, dmg)) >= MinorCrewInjuryThresholdFp)
                anyMinorCrewInjury = true;
        }
        _crewBuffer.Clear();

        // --- Уровень Panic ---
        if (onFire || anyCriticalDown || state.HullInPanic || anyCrewIncapacitated)
            return DutyTankMarkTone.Panic;

        if (state.LastPanicTriggerTime is { } lastPanic && timestamp - lastPanic <= PanicHoldWindow)
            return DutyTankMarkTone.Panic;

        // --- Уровень Combat ---
        if (state.HullInCombat || state.ModulesInCombat || anyMinorCrewInjury || hasExternalCombatThreat)
            return DutyTankMarkTone.Combat;

        if (state.LastHitTime is { } lastHit && timestamp - lastHit <= CombatHoldWindow)
            return DutyTankMarkTone.Combat;

        return DutyTankMarkTone.Regular;
    }

    /// <summary>
    /// Чистый расчёт гистерезиса по доле прочности (для модульного тестирования).
    /// </summary>
    public static bool UpdateThresholdHysteresis(bool currentState, float value, float enterBelow, float exitAtOrAbove)
    {
        if (value < enterBelow)
            return true;

        if (value >= exitAtOrAbove)
            return false;

        return currentState;
    }
}
