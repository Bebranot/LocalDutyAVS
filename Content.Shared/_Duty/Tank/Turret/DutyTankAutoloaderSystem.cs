// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.RMCVehicle.Gun;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Автомат заряжания: пушка стреляет, только если именно её тип заряжен. Выбор другого типа, выстрел и первый
/// выстрел «с завода» (экипаж зарядил до боя) обрабатываются здесь; состояние меняет только сервер.
/// </summary>
public sealed partial class DutyTankAutoloaderSystem : EntitySystem
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan HintInterval = TimeSpan.FromSeconds(2.5);

    /// <summary>В какой момент цикла слышен досыл снаряда.</summary>
    private const float RamFraction = 0.55f;

    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private DutyTankTurretPowerSystem _power = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;
    [Dependency] private VehicleWeaponsSystem _weapons = default!;

    private TimeSpan _nextPoll;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankCannonComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<DutyTankCannonComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<DutyTankCannonComponent, DutyGetGunCooldownEvent>(OnGetCooldown);
        SubscribeLocalEvent<DutyTankAutoloaderComponent, EntRemovedFromContainerMessage>(OnCannonRemoved);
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
            auto.LoadingTarget = null;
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
        var pollDue = now >= _nextPoll;
        var query = EntityQueryEnumerator<DutyTankAutoloaderComponent>();
        while (query.MoveNext(out var uid, out var auto))
        {
            if (auto.LoadingTarget is not { } target)
                continue;

            if (!Exists(target))
            {
                auto.LoadingTarget = null;
                Dirty(uid, auto);
                continue;
            }

            if (!_turret.TryGetVehicle(uid, out var tank))
                continue;

            // Питание или узел АЗ изменились на полпути: срок пересчитываем, а не оставляем прежний,
            // иначе полоска у наводчика и реальный выстрел разойдутся.
            if (pollDue)
                RescaleIfModeChanged((uid, auto), tank, target, now);

            if (!auto.RamPlayed && now >= auto.LoadStart + (auto.LoadEnd - auto.LoadStart) * RamFraction)
            {
                auto.RamPlayed = true;
                _audio.PlayPvs(auto.RamSound, tank);
                var ramming = new DutyTankCannonRammingEvent(tank, target);
                RaiseLocalEvent(ref ramming);
            }

            if (now >= auto.LoadEnd)
                FinishLoading((uid, auto), tank, target);
        }

        // Наводчик сменил хардпоинт — запускаем заряжание нового типа.
        if (!pollDue)
            return;

        _nextPoll = now + PollInterval;
        var operators = EntityQueryEnumerator<VehicleWeaponsOperatorComponent>();
        while (operators.MoveNext(out _, out var op))
        {
            if (op.SelectedWeapon is not { } selected || !HasComp<DutyTankCannonComponent>(selected))
                continue;

            if (!TryGetLoader(selected, out var turretUid, out var auto, out var tank))
                continue;

            OnSelected((turretUid, auto), tank, selected);
        }
    }

    private void OnSelected(Entity<DutyTankAutoloaderComponent> loader, EntityUid tank, EntityUid cannon)
    {
        var auto = loader.Comp;
        if (auto.ChamberedSlot == cannon || auto.LoadingTarget == cannon)
            return;

        if (GetAmmo(cannon) <= 0)
            return;

        if (TryChamberInitially(loader, cannon))
            return;

        StartLoading(loader, tank, cannon);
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
        if (ammo > 0 && TryChamberInitially(loader, ent.Owner))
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

        auto.ChamberedSlot = null;
        auto.LastType = ent.Owner;
        Dirty(turretUid, auto);

        var fired = new DutyTankCannonFiredEvent(tank, ent.Owner);
        RaiseLocalEvent(ref fired);

        // После выстрела автомат сам досылает следующий того же типа.
        if (GetAmmo(ent.Owner) > 0)
            StartLoading((turretUid, auto), tank, ent.Owner);
        else
            _weapons.RefreshVehicleWeaponsUi(tank);
    }

    /// <summary>
    /// Первый раз (в стволе ничего не было и не заряжалось) считаем снаряд заряженным сразу: экипаж зарядил до боя.
    /// </summary>
    private bool TryChamberInitially(Entity<DutyTankAutoloaderComponent> loader, EntityUid cannon)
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
        Dirty(loader.Owner, auto);
        return true;
    }

    private void StartLoading(Entity<DutyTankAutoloaderComponent> loader, EntityUid tank, EntityUid cannon)
    {
        var auto = loader.Comp;
        var sameType = auto.LastType == cannon;
        var seconds = GetLoadSeconds(auto, tank, sameType, out var mode);

        var now = _timing.CurTime;
        // Снаряд в стволе (если он другого типа) возвращается в укладку: боезапас лежит в хардпоинтах и не тратится.
        auto.ChamberedSlot = null;
        auto.LoadingTarget = cannon;
        auto.LoadStart = now;
        auto.LoadEnd = now + TimeSpan.FromSeconds(seconds);
        auto.RamPlayed = false;
        auto.LoadMode = mode;
        Dirty(loader.Owner, auto);

        if (_net.IsServer)
        {
            var loading = new DutyTankCannonLoadingEvent(tank, cannon);
            RaiseLocalEvent(ref loading);
        }

        _audio.PlayPvs(auto.EjectorSound, tank);
        if (!sameType)
            _audio.PlayPvs(auto.CarouselSound, tank);

        _weapons.RefreshVehicleWeaponsUi(tank);
    }

    /// <summary>Длительность заряжания и режим, по которому она посчитана (0 вручную, 1 штатно, 2 узел ниже 50 %).</summary>
    private float GetLoadSeconds(DutyTankAutoloaderComponent auto, EntityUid tank, bool sameType, out int mode)
    {
        if (!_power.IsPowered(tank, DutyTankModule.Autoloader))
        {
            mode = 0;
            return auto.ManualTime;
        }

        var seconds = sameType ? auto.SameTypeTime : auto.ChangeTypeTime;
        if (_power.GetFraction(tank, DutyTankModule.Autoloader) < 0.5f)
        {
            mode = 2;
            return seconds * auto.DamagedMultiplier;
        }

        mode = 1;
        return seconds;
    }

    private void RescaleIfModeChanged(
        Entity<DutyTankAutoloaderComponent> loader,
        EntityUid tank,
        EntityUid cannon,
        TimeSpan now)
    {
        var auto = loader.Comp;
        var seconds = GetLoadSeconds(auto, tank, auto.LastType == cannon, out var mode);
        if (mode == auto.LoadMode)
            return;

        // Сохраняем долю уже выполненной работы: если цикл был на 40 %, он и останется на 40 % от нового срока.
        var oldTotal = (auto.LoadEnd - auto.LoadStart).TotalSeconds;
        var progress = oldTotal > 0.0
            ? Math.Clamp((now - auto.LoadStart).TotalSeconds / oldTotal, 0.0, 1.0)
            : 0.0;

        auto.LoadMode = mode;
        auto.LoadStart = now - TimeSpan.FromSeconds(seconds * progress);
        auto.LoadEnd = auto.LoadStart + TimeSpan.FromSeconds(seconds);
        Dirty(loader.Owner, auto);
        _weapons.RefreshVehicleWeaponsUi(tank);
    }

    /// <summary>
    /// Настоящая готовность пушки для полоски у наводчика: пока этот тип заряжается, отдаём остаток и полный срок.
    /// Если снаряд уже в казённике, остаётся обычный темп стрельбы.
    /// </summary>
    private void OnGetCooldown(Entity<DutyTankCannonComponent> ent, ref DutyGetGunCooldownEvent args)
    {
        if (!TryGetLoader(ent.Owner, out var turretUid, out var auto, out _))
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
        auto.LoadingTarget = null;

        // Пока шёл цикл, пушку могли вынуть из башни или заменить: заряжать нечего.
        if (!TryGetLoader(cannon, out var holder, out _, out _) || holder != loader.Owner)
        {
            Dirty(loader.Owner, auto);
            _weapons.RefreshVehicleWeaponsUi(tank);
            return;
        }

        if (GetAmmo(cannon) <= 0)
        {
            Dirty(loader.Owner, auto);
            _weapons.RefreshVehicleWeaponsUi(tank);
            return;
        }

        auto.ChamberedSlot = cannon;
        auto.LastType = cannon;
        Dirty(loader.Owner, auto);
        _weapons.RefreshVehicleWeaponsUi(tank);

        _audio.PlayPvs(auto.EndSound, tank);

        var loaded = new DutyTankCannonLoadedEvent(tank, cannon);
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
