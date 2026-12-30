// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.RMCVehicle.Gun;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.CombatMode;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Автомат заряжания: пушка стреляет, только если именно её тип заряжен. Выбор другого типа, выстрел, первый
/// выстрел «с завода» и авторитетная проверка тайминга (QTE) обрабатываются здесь; состояние меняет только сервер.
/// Механические звуки АЗ полностью ведёт <c>DutyTankCombatAudioSystem</c> по событиям цикла (без дублей PlayPvs).
/// </summary>
public sealed partial class DutyTankAutoloaderSystem : EntitySystem
{
    private static readonly TimeSpan HintInterval = TimeSpan.FromSeconds(2.5);

    /// <summary>В какой момент цикла начинается досыл снаряда.</summary>
    private const float RamFraction = 0.55f;

    /// <summary>Смещение начала и длительность раннего окна QTE (гарантирует полный бонус -0.5 с при обычном пинге).</summary>
    private const float QteStartFraction = 0.24f;
    private const float QteMinStartSeconds = 1.2f;
    private const float QteMaxStartSeconds = 2.2f;
    private const float QteWidthFraction = 0.16f;
    private const float QteMinWidthSeconds = 0.85f;
    private const float QteMaxWidthSeconds = 1.25f;
    private const float QtePostWindowSafetySeconds = 0.10f;

    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private DutyTankTurretPowerSystem _power = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;
    [Dependency] private VehicleWeaponsSystem _weapons = default!;

    private readonly Dictionary<EntityUid, EntityUid?> _lastSelectedWeapons = new();
    private readonly List<EntityUid> _staleOperators = new();
    private readonly HashSet<EntityUid> _seenOperators = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankCannonComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<DutyTankCannonComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<DutyTankCannonComponent, DutyGetGunCooldownEvent>(OnGetCooldown);
        SubscribeLocalEvent<DutyTankAutoloaderComponent, EntRemovedFromContainerMessage>(OnCannonRemoved);
        SubscribeLocalEvent<DutyTankAutoloaderComponent, ComponentShutdown>(OnLoaderShutdown);
        SubscribeLocalEvent<DutyTankAutoloaderComponent, EntityTerminatingEvent>(OnLoaderTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<DutyTankWeaponSelectedEvent>(OnWeaponSelectedEvent);
        SubscribeNetworkEvent<DutyTankAutoloaderQteAttemptEvent>(OnQteAttempt);
    }

    private void OnWeaponSelectedEvent(ref DutyTankWeaponSelectedEvent ev)
    {
        if (_net.IsClient)
            return;

        _lastSelectedWeapons[ev.Operator] = ev.MountedWeapon;
        if (!HasComp<DutyTankCannonComponent>(ev.MountedWeapon))
            return;

        if (!TryGetLoader(ev.MountedWeapon, out var turretUid, out var auto, out var tank))
            return;

        OnSelected((turretUid, auto), tank, ev.MountedWeapon, suppressUiRefresh: ev.SuppressUiRefresh);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _lastSelectedWeapons.Clear();
        _staleOperators.Clear();
        _seenOperators.Clear();
    }

    private void OnLoaderShutdown(Entity<DutyTankAutoloaderComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        CancelIfLoading(ent, DutyTankLoadCancelReason.TurretDetached, notifyUi: true);
    }

    private void OnLoaderTerminating(Entity<DutyTankAutoloaderComponent> ent, ref EntityTerminatingEvent args)
    {
        if (_net.IsClient)
            return;

        CancelIfLoading(ent, DutyTankLoadCancelReason.TurretDetached, notifyUi: true);
    }

    /// <summary>
    /// Хардпоинт вынули или снесли: ссылки на него в состоянии автомата не должны остаться,
    /// иначе по сети поедет uid удалённой пушки, а «заряжено» зависнет на призраке.
    /// </summary>
    private void OnCannonRemoved(Entity<DutyTankAutoloaderComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (_net.IsClient)
            return;

        var auto = ent.Comp;
        var removed = args.Entity;
        var changed = false;

        if (auto.ChamberedSlot == removed)
        {
            auto.ChamberedSlot = null;
            changed = true;
        }

        if (auto.LastType == removed)
        {
            auto.LastType = null;
            changed = true;
        }

        if (auto.LoadingTarget == removed)
        {
            _turret.TryGetVehicle(ent.Owner, out var cancelTank);
            CancelLoading(ent, cancelTank, removed, DutyTankLoadCancelReason.WeaponRemoved, notifyUi: false);
            changed = true;
        }

        if (!changed)
            return;

        Dirty(ent);
        if (_turret.TryGetVehicle(ent.Owner, out var tank))
            _weapons.RefreshVehicleWeaponsUi(tank);
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DutyTankAutoloaderComponent>();
        while (query.MoveNext(out var uid, out var auto))
        {
            if (auto.LoadingTarget is not { } target)
                continue;

            var loader = (uid, auto);
            if (!Exists(target) || TerminatingOrDeleted(target))
            {
                _turret.TryGetVehicle(uid, out var missingTank);
                CancelLoading(loader, missingTank, target, DutyTankLoadCancelReason.WeaponRemoved, notifyUi: true);
                continue;
            }

            if (!_turret.TryGetVehicle(uid, out var tank))
            {
                CancelLoading(loader, default, target, DutyTankLoadCancelReason.TurretDetached, notifyUi: false);
                continue;
            }

            // Питание, ЭМИ или узел АЗ изменились на полпути: пересчитываем срок сразу без задержки опроса,
            // сохраняя уже заработанный бонус QTE (-0.5 с) ровно один раз.
            RescaleIfModeChanged(loader, tank, target, now);

            // Если окно QTE истекло (с учётом максимальной компенсации задержки и допуска) — закрываем попытку.
            if (auto.QteActive && !auto.QteAttempted && now > GetQteServerCloseTime(auto))
            {
                auto.QteActive = false;
                Dirty(uid, auto);
                _weapons.RefreshVehicleWeaponsUi(tank);
            }

            if (!auto.RamPlayed && now >= auto.LoadStart + (auto.LoadEnd - auto.LoadStart) * RamFraction)
            {
                auto.RamPlayed = true;
                var ramming = new DutyTankCannonRammingEvent(tank, target, auto.CycleId);
                RaiseLocalEvent(ref ramming);
            }

            if (now >= auto.LoadEnd)
                FinishLoading(loader, tank, target);
        }

        // Отслеживаем смену выбранного оружия каждый тик (без искусственной задержки 0.25 с).
        _seenOperators.Clear();
        var operators = EntityQueryEnumerator<VehicleWeaponsOperatorComponent>();
        while (operators.MoveNext(out var opUid, out var op))
        {
            _seenOperators.Add(opUid);
            var selected = op.SelectedWeapon;
            var changed = !_lastSelectedWeapons.TryGetValue(opUid, out var prev) || prev != selected;
            _lastSelectedWeapons[opUid] = selected;

            if (selected is not { } selectedWeapon || !HasComp<DutyTankCannonComponent>(selectedWeapon))
                continue;

            if (!TryGetLoader(selectedWeapon, out var turretUid, out var auto, out var tank))
                continue;

            // Немедленно запускаем заряжание при смене выбора, а также если прошлый цикл закончился/был пуст.
            if (changed || (auto.ChamberedSlot != selectedWeapon && auto.LoadingTarget != selectedWeapon))
                OnSelected((turretUid, auto), tank, selectedWeapon);
        }

        if (_lastSelectedWeapons.Count > _seenOperators.Count)
        {
            _staleOperators.Clear();
            foreach (var uid in _lastSelectedWeapons.Keys)
            {
                if (!_seenOperators.Contains(uid))
                    _staleOperators.Add(uid);
            }

            for (var i = 0; i < _staleOperators.Count; i++)
                _lastSelectedWeapons.Remove(_staleOperators[i]);
        }
    }

    private void OnSelected(Entity<DutyTankAutoloaderComponent> loader, EntityUid tank, EntityUid cannon, bool suppressUiRefresh = false)
    {
        var auto = loader.Comp;
        if (auto.ChamberedSlot == cannon || auto.LoadingTarget == cannon)
            return;

        if (GetAmmo(cannon) <= 0)
            return;

        if (TryChamberInitially(loader, cannon, tank, suppressUiRefresh))
            return;

        StartLoading(loader, tank, cannon, suppressUiRefresh);
    }

    private void OnAttemptShoot(Entity<DutyTankCannonComponent> ent, ref AttemptShootEvent args)
    {
        if (args.Cancelled)
            return;

        if (!TryGetLoader(ent.Owner, out var turretUid, out var auto, out var tank))
            return;

        if (auto.ChamberedSlot == ent.Owner)
            return;

        var loader = (turretUid, auto);
        var ammo = GetAmmo(ent.Owner);
        if (ammo > 0 && TryChamberInitially(loader, ent.Owner, tank))
            return;

        args.Cancelled = true;
        if (_net.IsClient)
            return;

        var otherInBarrel = auto.ChamberedSlot != null;
        if (ammo > 0 && auto.LoadingTarget != ent.Owner)
            StartLoading(loader, tank, ent.Owner);

        var now = _timing.CurTime;
        if (now < auto.NextHint)
            return;

        auto.NextHint = now + HintInterval;
        if (ammo <= 0)
        {
            args.Message = Loc.GetString("duty-tank-autoloader-no-ammo");
            return;
        }

        var seconds = (int) Math.Ceiling(Math.Max(0.0, (auto.LoadEnd - now).TotalSeconds));
        args.Message = otherInBarrel
            ? Loc.GetString("duty-tank-autoloader-other-shell", ("seconds", seconds))
            : Loc.GetString("duty-tank-autoloader-loading", ("seconds", seconds));
    }

    private void OnGunShot(Entity<DutyTankCannonComponent> ent, ref GunShotEvent args)
    {
        if (_net.IsClient)
            return;

        if (!TryGetLoader(ent.Owner, out var turretUid, out var auto, out var tank) ||
            auto.ChamberedSlot != ent.Owner)
        {
            return;
        }

        var firedCycleId = auto.CycleId;
        auto.ChamberedSlot = null;
        auto.LastType = ent.Owner;
        Dirty(turretUid, auto);

        var fired = new DutyTankCannonFiredEvent(tank, ent.Owner, firedCycleId);
        RaiseLocalEvent(ref fired);

        // После выстрела автомат сам досылает следующий того же типа.
        if (GetAmmo(ent.Owner) > 0)
            StartLoading((turretUid, auto), tank, ent.Owner);
        else
            _weapons.RefreshVehicleWeaponsUi(tank);
    }

    private void OnQteAttempt(DutyTankAutoloaderQteAttemptEvent msg, EntitySessionEventArgs args)
    {
        if (_net.IsClient)
            return;

        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        if (!TryGetEntity(msg.Turret, out var turretUid) ||
            !TryComp(turretUid.Value, out DutyTankAutoloaderComponent? auto))
        {
            return;
        }

        var pingMs = Math.Max(0.0, (double) args.SenderSession.Ping);
        if (!TryAttemptQte((turretUid.Value, auto), user, msg.CycleId, pingMs, out var result))
            return;

        RaiseNetworkEvent(
            new DutyTankAutoloaderQteResultEvent(msg.Turret, auto.CycleId, result, auto.LoadEnd),
            args.SenderSession);
    }

    /// <summary>
    /// Авторитетная проверка попытки QTE на сервере. Никогда не доверяет времени, флагу успеха или длительности от клиента.
    /// Попытка расходуется ровно один раз на цикл. Успех сокращает текущий <see cref="DutyTankAutoloaderComponent.LoadEnd"/> ровно на 0.5 с.
    /// </summary>
    public bool TryAttemptQte(
        Entity<DutyTankAutoloaderComponent> loader,
        EntityUid user,
        uint cycleId,
        double pingMs,
        out DutyTankQteResult result)
    {
        result = DutyTankQteResult.None;
        if (_net.IsClient)
            return false;

        var auto = loader.Comp;
        if (cycleId == 0 || cycleId != auto.CycleId)
            return false;

        if (auto.LoadingTarget is not { } target || !Exists(target) || TerminatingOrDeleted(target))
            return false;

        if (!auto.QteActive || auto.QteAttempted)
            return false;

        if (!_turret.TryGetVehicle(loader.Owner, out var tank) || TerminatingOrDeleted(tank))
            return false;

        if (!IsOperatorAuthorizedForQte(user, tank, target))
            return false;

        var now = _timing.CurTime;
        var oneWayMs = Math.Clamp(pingMs * 0.5, 0.0, DutyTankAutoloaderComponent.MaxLatencyCompensation.TotalMilliseconds);
        var effectiveTime = now - TimeSpan.FromMilliseconds(oneWayMs);
        if (effectiveTime < auto.LoadStart)
            effectiveTime = auto.LoadStart;

        var inWindow = effectiveTime >= auto.QteWindowStart - DutyTankAutoloaderComponent.JitterTolerance &&
                       effectiveTime <= auto.QteWindowEnd + DutyTankAutoloaderComponent.JitterTolerance;

        auto.QteAttempted = true;
        auto.QteActive = false;
        auto.QteResultAt = now;

        if (inWindow)
        {
            auto.QteSucceeded = true;
            auto.QteResult = DutyTankQteResult.Success;
            if (!auto.QteBonusApplied)
            {
                auto.QteBonusApplied = true;
                auto.LoadEnd -= DutyTankAutoloaderComponent.QteBonusDuration;
            }
        }
        else
        {
            auto.QteSucceeded = false;
            auto.QteResult = DutyTankQteResult.Miss;
        }

        result = auto.QteResult;
        if (!TerminatingOrDeleted(loader.Owner))
            Dirty(loader.Owner, auto);
        _weapons.RefreshVehicleWeaponsUi(tank);
        return true;
    }

    /// <summary>Проверка допуска оператора к попытке QTE: живой наводчик в боевом режиме, снаружи, с выбранной заряжающейся пушкой.</summary>
    public bool IsOperatorAuthorizedForQte(EntityUid user, EntityUid tank, EntityUid loadingCannon)
    {
        if (!Exists(user) || TerminatingOrDeleted(user) || !_mobState.IsAlive(user))
            return false;

        if (!_combat.IsInCombatMode(user))
            return false;

        if (!HasComp<DutyTankCannonComponent>(loadingCannon))
            return false;

        if (!TryComp(user, out VehicleWeaponsOperatorComponent? op) ||
            op.Vehicle != tank ||
            op.SelectedWeapon != loadingCannon)
        {
            return false;
        }

        if (!TryComp(user, out BuckleComponent? buckle) ||
            buckle.BuckledTo is not { } seat ||
            !HasComp<VehicleWeaponsSeatComponent>(seat))
        {
            return false;
        }

        if (TryComp(user, out VehicleViewToggleComponent? viewToggle) && !viewToggle.IsOutside)
            return false;

        return true;
    }

    /// <summary>Снимок состояния автомата заряжания для UI селектора вооружения и внешних проверок.</summary>
    public bool TryGetWeaponLoaderState(EntityUid weapon, out DutyTankAutoloaderWeaponState state)
    {
        state = default;
        if (!HasComp<DutyTankCannonComponent>(weapon))
            return false;

        if (!TryGetLoader(weapon, out var turretUid, out var auto, out _))
            return false;

        state = new DutyTankAutoloaderWeaponState(
            IsMainCannon: true,
            TurretUid: turretUid,
            ChamberedSlot: auto.ChamberedSlot,
            LoadingTarget: auto.LoadingTarget,
            LastType: auto.LastType,
            IsChambered: auto.ChamberedSlot == weapon,
            IsLoading: auto.LoadingTarget == weapon,
            CycleId: auto.CycleId,
            LoadStart: auto.LoadStart,
            LoadEnd: auto.LoadEnd,
            Mode: auto.LoadMode,
            QteActive: auto.QteActive,
            QteAttempted: auto.QteAttempted,
            QteSucceeded: auto.QteSucceeded,
            QteBonusApplied: auto.QteBonusApplied,
            QteResult: auto.QteResult);
        return true;
    }

    /// <summary>
    /// Первый раз (в стволе ничего не было и не заряжалось) считаем снаряд заряженным сразу: экипаж зарядил до боя.
    /// События Loading/Loaded при этом не поднимаются.
    /// </summary>
    private bool TryChamberInitially(Entity<DutyTankAutoloaderComponent> loader, EntityUid cannon, EntityUid tank, bool suppressUiRefresh = false)
    {
        var auto = loader.Comp;

        // Ссылки на удалённые пушки за «занято» не считаем.
        if (auto.ChamberedSlot is { } chambered && !Exists(chambered))
            auto.ChamberedSlot = null;
        if (auto.LoadingTarget is { } loading && !Exists(loading))
            auto.LoadingTarget = null;
        if (auto.LastType is { } last && !Exists(last))
            auto.LastType = null;

        if (auto.ChamberedSlot != null || auto.LoadingTarget != null || auto.LastType != null)
            return false;

        auto.ChamberedSlot = cannon;
        auto.LastType = cannon;
        ResetQteFields(auto);
        if (!TerminatingOrDeleted(loader.Owner))
            Dirty(loader.Owner, auto);
        if (!suppressUiRefresh)
            _weapons.RefreshVehicleWeaponsUi(tank);
        return true;
    }

    private void StartLoading(Entity<DutyTankAutoloaderComponent> loader, EntityUid tank, EntityUid cannon, bool suppressUiRefresh = false)
    {
        var auto = loader.Comp;

        // Смена типа во время уже идущего цикла — сначала чисто отменяем старый цикл с его CycleId.
        if (auto.LoadingTarget is { } previousTarget && auto.CycleId != 0)
            RaiseCancelledEvent(auto, tank, previousTarget, auto.CycleId, DutyTankLoadCancelReason.Superseded);

        var sameType = auto.LastType == cannon;
        var seconds = GetLoadSeconds(auto, tank, sameType, out var mode);

        var now = _timing.CurTime;
        var duration = TimeSpan.FromSeconds(seconds);
        var cycleId = NextCycleId(auto);

        // Снаряд в стволе (если он другого типа) возвращается в укладку: боезапас лежит в хардпоинтах и не тратится.
        auto.ChamberedSlot = null;
        auto.LoadingTarget = cannon;
        auto.CycleId = cycleId;
        auto.LoadStart = now;
        auto.LoadEnd = now + duration;
        auto.BaseLoadDuration = seconds;
        auto.RamPlayed = false;
        auto.LoadMode = mode;

        ConfigureQteWindow(auto, now, seconds);

        if (!TerminatingOrDeleted(loader.Owner))
            Dirty(loader.Owner, auto);

        if (_net.IsServer)
        {
            var loading = new DutyTankCannonLoadingEvent(
                tank,
                cannon,
                cycleId,
                IsTypeChange: !sameType,
                Mode: mode,
                Duration: duration);
            RaiseLocalEvent(ref loading);
        }

        if (!suppressUiRefresh)
            _weapons.RefreshVehicleWeaponsUi(tank);
    }

    private void CancelIfLoading(Entity<DutyTankAutoloaderComponent> loader, DutyTankLoadCancelReason reason, bool notifyUi)
    {
        if (loader.Comp.LoadingTarget is not { } target)
            return;

        _turret.TryGetVehicle(loader.Owner, out var tank);
        CancelLoading(loader, tank, target, reason, notifyUi);
    }

    private void CancelLoading(
        Entity<DutyTankAutoloaderComponent> loader,
        EntityUid tank,
        EntityUid cannon,
        DutyTankLoadCancelReason reason,
        bool notifyUi)
    {
        var auto = loader.Comp;
        var cycleId = auto.CycleId;

        auto.LoadingTarget = null;
        auto.BaseLoadDuration = 0f;
        auto.RamPlayed = false;
        ResetQteFields(auto);

        if (cycleId != 0 && tank != EntityUid.Invalid)
            RaiseCancelledEvent(auto, tank, cannon, cycleId, reason);

        if (!TerminatingOrDeleted(loader.Owner))
            Dirty(loader.Owner, auto);

        if (notifyUi && tank != EntityUid.Invalid && Exists(tank) && !TerminatingOrDeleted(tank))
            _weapons.RefreshVehicleWeaponsUi(tank);
    }

    private void RaiseCancelledEvent(
        DutyTankAutoloaderComponent auto,
        EntityUid tank,
        EntityUid cannon,
        uint cycleId,
        DutyTankLoadCancelReason reason)
    {
        if (!_net.IsServer || cycleId == 0)
            return;

        auto.LastCancelledCycleId = cycleId;
        auto.LastCancelledCannon = cannon;
        auto.LastCancelReason = reason;

        var cancelled = new DutyTankCannonLoadCancelledEvent(tank, cannon, cycleId, reason);
        RaiseLocalEvent(ref cancelled);
    }

    private static uint NextCycleId(DutyTankAutoloaderComponent auto)
    {
        unchecked
        {
            auto.CycleId++;
            if (auto.CycleId == 0)
                auto.CycleId = 1;
        }

        return auto.CycleId;
    }

    private static void ConfigureQteWindow(DutyTankAutoloaderComponent auto, TimeSpan loadStart, float baseSeconds)
    {
        ResetQteFields(auto);

        if (baseSeconds < DutyTankAutoloaderComponent.MinQteLoadSeconds)
            return;

        var startOffset = Math.Clamp(baseSeconds * QteStartFraction, QteMinStartSeconds, QteMaxStartSeconds);
        var width = Math.Clamp(baseSeconds * QteWidthFraction, QteMinWidthSeconds, QteMaxWidthSeconds);

        // Правый край окна обязан оставлять запас под полную компенсацию сети + ровно 0.5 с бонуса + тик.
        var maxEndOffset = baseSeconds
                           - (float) DutyTankAutoloaderComponent.QteBonusDuration.TotalSeconds
                           - (float) DutyTankAutoloaderComponent.MaxLatencyCompensation.TotalSeconds
                           - (float) DutyTankAutoloaderComponent.JitterTolerance.TotalSeconds
                           - QtePostWindowSafetySeconds;

        if (maxEndOffset <= 0.35f)
            return;

        var endOffset = Math.Min(startOffset + width, maxEndOffset);
        if (endOffset - startOffset < 0.35f)
            startOffset = Math.Max(0.15f, endOffset - Math.Min(width, endOffset - 0.15f));

        if (endOffset - startOffset < 0.25f)
            return;

        auto.QteWindowStart = loadStart + TimeSpan.FromSeconds(startOffset);
        auto.QteWindowEnd = loadStart + TimeSpan.FromSeconds(endOffset);
        auto.QteActive = true;
    }

    private static void ResetQteFields(DutyTankAutoloaderComponent auto)
    {
        auto.QteWindowStart = TimeSpan.Zero;
        auto.QteWindowEnd = TimeSpan.Zero;
        auto.QteActive = false;
        auto.QteAttempted = false;
        auto.QteSucceeded = false;
        auto.QteBonusApplied = false;
        auto.QteResult = DutyTankQteResult.None;
        auto.QteResultAt = TimeSpan.Zero;
    }

    private static TimeSpan GetQteServerCloseTime(DutyTankAutoloaderComponent auto)
    {
        return auto.QteWindowEnd
               + DutyTankAutoloaderComponent.MaxLatencyCompensation
               + DutyTankAutoloaderComponent.JitterTolerance;
    }

    /// <summary>Длительность заряжания и режим, по которому она посчитана (вручную / штатно / узел ниже 50 %).</summary>
    private float GetLoadSeconds(
        DutyTankAutoloaderComponent auto,
        EntityUid tank,
        bool sameType,
        out DutyTankAutoloaderMode mode)
    {
        if (!_power.IsPowered(tank, DutyTankModule.Autoloader))
        {
            mode = DutyTankAutoloaderMode.Manual;
            return auto.ManualTime;
        }

        var seconds = sameType ? auto.SameTypeTime : auto.ChangeTypeTime;
        if (_power.GetFraction(tank, DutyTankModule.Autoloader) < 0.5f)
        {
            mode = DutyTankAutoloaderMode.Damaged;
            return seconds * auto.DamagedMultiplier;
        }

        mode = DutyTankAutoloaderMode.Normal;
        return seconds;
    }

    private void RescaleIfModeChanged(
        Entity<DutyTankAutoloaderComponent> loader,
        EntityUid tank,
        EntityUid cannon,
        TimeSpan now)
    {
        var auto = loader.Comp;
        var newBaseSeconds = GetLoadSeconds(auto, tank, auto.LastType == cannon, out var mode);
        if (mode == auto.LoadMode)
            return;

        // Считаем долю работы по базовому (без бонуса QTE) сроку: тогда пересчёт идемпотентен,
        // а уже заработанный бонус -0.5 с сохраняется ровно один раз и не теряется при переключении режимов.
        var oldBaseSeconds = auto.BaseLoadDuration > 0f
            ? auto.BaseLoadDuration
            : (float) Math.Max(0.0,
                (auto.LoadEnd - auto.LoadStart).TotalSeconds
                + (auto.QteBonusApplied ? DutyTankAutoloaderComponent.QteBonusDuration.TotalSeconds : 0.0));

        var rawProgress = oldBaseSeconds > 0f
            ? Math.Clamp((now - auto.LoadStart).TotalSeconds / oldBaseSeconds, 0.0, 1.0)
            : 0.0;

        var oldStart = auto.LoadStart;
        var oldWinStartFrac = oldBaseSeconds > 0f
            ? Math.Clamp((auto.QteWindowStart - oldStart).TotalSeconds / oldBaseSeconds, 0.0, 1.0)
            : 0.0;
        var oldWinEndFrac = oldBaseSeconds > 0f
            ? Math.Clamp((auto.QteWindowEnd - oldStart).TotalSeconds / oldBaseSeconds, 0.0, 1.0)
            : 0.0;

        var newRawStart = now - TimeSpan.FromSeconds(newBaseSeconds * rawProgress);
        var newRawEnd = newRawStart + TimeSpan.FromSeconds(newBaseSeconds);
        var bonus = auto.QteBonusApplied ? DutyTankAutoloaderComponent.QteBonusDuration : TimeSpan.Zero;

        auto.LoadMode = mode;
        auto.BaseLoadDuration = newBaseSeconds;
        auto.LoadStart = newRawStart;
        auto.LoadEnd = newRawEnd - bonus;

        // Если попытка ещё не сделана — пропорционально переносим окно QTE на новый срок без рывка индикатора.
        if (auto.QteActive && !auto.QteAttempted)
        {
            if (newBaseSeconds < DutyTankAutoloaderComponent.MinQteLoadSeconds || oldWinEndFrac <= oldWinStartFrac)
            {
                auto.QteActive = false;
            }
            else
            {
                var maxEndOffset = newBaseSeconds
                                   - (float) DutyTankAutoloaderComponent.QteBonusDuration.TotalSeconds
                                   - (float) DutyTankAutoloaderComponent.MaxLatencyCompensation.TotalSeconds
                                   - (float) DutyTankAutoloaderComponent.JitterTolerance.TotalSeconds
                                   - QtePostWindowSafetySeconds;
                var newWinStart = newRawStart + TimeSpan.FromSeconds(newBaseSeconds * oldWinStartFrac);
                var newWinEnd = newRawStart + TimeSpan.FromSeconds(Math.Min(newBaseSeconds * oldWinEndFrac, maxEndOffset));

                if (newWinEnd > newWinStart + TimeSpan.FromSeconds(0.25) && now <= newWinEnd + DutyTankAutoloaderComponent.MaxLatencyCompensation + DutyTankAutoloaderComponent.JitterTolerance)
                {
                    auto.QteWindowStart = newWinStart;
                    auto.QteWindowEnd = newWinEnd;
                }
                else
                {
                    auto.QteActive = false;
                }
            }
        }

        if (!TerminatingOrDeleted(loader.Owner))
            Dirty(loader.Owner, auto);
        _weapons.RefreshVehicleWeaponsUi(tank);
    }

    /// <summary>
    /// Настоящая готовность пушки для полоски у наводчика: пока этот тип заряжается, отдаём остаток и полный срок.
    /// Если снаряд уже в казённике, остаётся обычный темп стрельбы.
    /// </summary>
    private void OnGetCooldown(Entity<DutyTankCannonComponent> ent, ref DutyGetGunCooldownEvent args)
    {
        if (!TryGetLoader(ent.Owner, out _, out var auto, out _))
            return;

        if (auto.LoadingTarget != ent.Owner)
            return;

        args.Handled = true;
        args.Remaining = (float) Math.Max(0.0, (auto.LoadEnd - _timing.CurTime).TotalSeconds);
        args.Total = (float) Math.Max(0.0, (auto.LoadEnd - auto.LoadStart).TotalSeconds);
    }

    private void FinishLoading(Entity<DutyTankAutoloaderComponent> loader, EntityUid tank, EntityUid cannon)
    {
        var auto = loader.Comp;
        var cycleId = auto.CycleId;
        var qteSucceeded = auto.QteSucceeded;

        // Пока шёл цикл, пушку могли вынуть из башни или заменить: заряжать нечего.
        if (!TryGetLoader(cannon, out var holder, out _, out _) || holder != loader.Owner)
        {
            CancelLoading(loader, tank, cannon, DutyTankLoadCancelReason.WeaponRemoved, notifyUi: true);
            return;
        }

        if (GetAmmo(cannon) <= 0)
        {
            CancelLoading(loader, tank, cannon, DutyTankLoadCancelReason.NoAmmo, notifyUi: true);
            return;
        }

        auto.LoadingTarget = null;
        auto.BaseLoadDuration = 0f;
        auto.QteActive = false;
        auto.ChamberedSlot = cannon;
        auto.LastType = cannon;
        if (!TerminatingOrDeleted(loader.Owner))
            Dirty(loader.Owner, auto);
        _weapons.RefreshVehicleWeaponsUi(tank);

        var loaded = new DutyTankCannonLoadedEvent(tank, cannon, cycleId, qteSucceeded);
        RaiseLocalEvent(ref loaded);

        var message = Loc.GetString("duty-tank-autoloader-loaded", ("type", Name(cannon)));
        var operators = EntityQueryEnumerator<VehicleWeaponsOperatorComponent>();
        while (operators.MoveNext(out var uid, out var op))
        {
            if (op.Vehicle == tank && op.SelectedWeapon is { } selected && HasComp<DutyTankCannonComponent>(selected))
                _popup.PopupEntity(message, uid, uid);
        }
    }

    private bool TryGetLoader(
        EntityUid cannon,
        out EntityUid turretUid,
        out DutyTankAutoloaderComponent auto,
        out EntityUid tank)
    {
        turretUid = default;
        auto = default!;
        tank = default;

        if (!_container.TryGetContainingContainer((cannon, null), out var container))
            return false;

        if (!TryComp(container.Owner, out DutyTankAutoloaderComponent? found))
            return false;

        if (!_turret.TryGetVehicle(container.Owner, out tank))
            return false;

        turretUid = container.Owner;
        auto = found;
        return true;
    }

    private int GetAmmo(EntityUid cannon)
    {
        var ev = new GetAmmoCountEvent();
        RaiseLocalEvent(cannon, ref ev);
        return ev.Count;
    }
}
