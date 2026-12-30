// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.RMCVehicle.Gun;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared.Buckle.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.GameTicking;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Localization;
using Robust.Shared.Player;

namespace Content.Shared._RMC14.Vehicle;

// _Duty: расширение VehicleWeaponsSystem под Т-90М:
// 1) событие выбора оружия для GunSystem;
// 2) выбор БОПС по умолчанию при посадке наводчика (с сохранением реального состояния АЗ/БК);
// 3) авторитетные приказы командира на выбор вооружения/боеприпасов (срок 5 с, ранняя очистка, проверки и очистка).
public sealed partial class VehicleWeaponsSystem
{
    private readonly record struct ActiveCommanderWeaponOrder(
        uint OrderId,
        EntityUid Commander,
        EntityUid Gunner,
        EntityUid MountedWeapon,
        string SlotId,
        TimeSpan StartTime,
        TimeSpan EndTime);

    private readonly Dictionary<EntityUid, ActiveCommanderWeaponOrder> _commanderOrders = new();
    private readonly Dictionary<EntityUid, uint> _commanderOrderSequences = new();
    private readonly List<EntityUid> _staleCommanderOrderVehicles = new();

    private void InitializeDuty()
    {
        SubscribeLocalEvent<VehicleWeaponsOperatorComponent, DutyGetGunEvent>(OnOperatorGetGun);
        SubscribeLocalEvent<VehicleWeaponsOperatorComponent, PlayerDetachedEvent>(OnOperatorDetached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartDuty);
    }

    private void OnRoundRestartDuty(RoundRestartCleanupEvent ev)
    {
        _commanderOrders.Clear();
        _commanderOrderSequences.Clear();
        _staleCommanderOrderVehicles.Clear();
    }

    private void OnOperatorDetached(Entity<VehicleWeaponsOperatorComponent> ent, ref PlayerDetachedEvent args)
    {
        if (_net.IsClient)
            return;

        if (ent.Comp.Vehicle is not { } vehicle)
            return;

        if (!_commanderOrders.TryGetValue(vehicle, out var order))
            return;

        if (order.Gunner != ent.Owner && order.Commander != ent.Owner)
            return;

        _commanderOrders.Remove(vehicle);
        RefreshVehicleWeaponsUi(vehicle);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient || _commanderOrders.Count == 0)
            return;

        var now = _timing.CurTime;
        _staleCommanderOrderVehicles.Clear();

        foreach (var (vehicle, order) in _commanderOrders)
        {
            if (IsCommanderOrderExpiredOrInvalid(vehicle, order, now))
                _staleCommanderOrderVehicles.Add(vehicle);
        }

        for (var i = 0; i < _staleCommanderOrderVehicles.Count; i++)
        {
            var vehicle = _staleCommanderOrderVehicles[i];
            _commanderOrders.Remove(vehicle);
            if (Exists(vehicle) && !TerminatingOrDeleted(vehicle))
                RefreshVehicleWeaponsUi(vehicle);
        }
    }

    private bool IsCommanderOrderExpiredOrInvalid(EntityUid vehicle, ActiveCommanderWeaponOrder order, TimeSpan now)
    {
        if (now >= order.EndTime)
            return true;

        if (!Exists(vehicle) || TerminatingOrDeleted(vehicle))
            return true;

        if (IsHullDestroyed(vehicle))
            return true;

        if (!Exists(order.MountedWeapon) || TerminatingOrDeleted(order.MountedWeapon))
            return true;

        if (IsWeaponDestroyed(order.MountedWeapon))
            return true;

        if (!Exists(order.Gunner) || TerminatingOrDeleted(order.Gunner) || !_mobState.IsAlive(order.Gunner))
            return true;

        if (!TryComp(order.Gunner, out BuckleComponent? gunnerBuckle) ||
            gunnerBuckle.BuckledTo is not { } gunnerSeat ||
            !TryComp(gunnerSeat, out VehicleWeaponsSeatComponent? gunnerSeatComp) ||
            !gunnerSeatComp.IsPrimaryOperatorSeat)
        {
            return true;
        }

        if (!_vehicle.TryGetVehicleFromInterior(gunnerSeat, out var gunnerVehicle) || gunnerVehicle != vehicle)
            return true;

        if (!TryGetWeaponAmmoTotal(order.MountedWeapon, out var hasAmmo, out var totalRounds) || (hasAmmo && totalRounds <= 0))
            return true;

        return false;
    }

    private void OnOperatorGetGun(Entity<VehicleWeaponsOperatorComponent> ent, ref DutyGetGunEvent args)
    {
        if (args.Gun != null || ent.Comp.Vehicle is not { } vehicle)
            return;

        if (TryGetSelectedWeaponForOperator(vehicle, ent.Owner, out var weapon))
            args.Gun = weapon;
    }

    #region Feature 5 — Выбор оружия наводчика по умолчанию

    /// <summary>
    /// При посадке на место наводчика выбирает 125-мм БОПС через авторитетный путь выбора.
    /// Для существующего танка сохраняет уже заряженный снаряд или идущий цикл заряжания.
    /// Не создаёт боеприпасы, не сбрасывает перезарядку и не забирает занятое другим оператором оружие.
    /// </summary>
    private void TrySelectDefaultGunnerWeapon(
        EntityUid seat,
        EntityUid actor,
        EntityUid vehicle,
        VehicleWeaponsComponent weapons,
        VehicleWeaponsSeatComponent seatComp)
    {
        if (_net.IsClient || !seatComp.IsPrimaryOperatorSeat || !CanAccessWeaponsUi(seat, seatComp))
            return;

        if (!TryComp(vehicle, out HardpointSlotsComponent? hardpoints) ||
            !TryComp(vehicle, out ItemSlotsComponent? itemSlots))
        {
            return;
        }

        if (IsHullDestroyed(vehicle))
            return;

        var mountedSlots = _topology.GetMountedSlots(vehicle, hardpoints, itemSlots);
        var hasAutoloader = TryFindAutoloader(vehicle, mountedSlots, itemSlots, out var autoloader);

        // 1. Существующий танк: сначала сохраняем идущий цикл заряжания или уже заряженный снаряд.
        if (hasAutoloader && autoloader != null)
        {
            if (autoloader.LoadingTarget is { } loading &&
                CanDefaultSelectWeapon(vehicle, actor, seatComp, weapons, loading, hardpoints, itemSlots, requireAmmo: false))
            {
                TrySelectHardpoint(seat, actor, loading, fromUi: true, keepSelected: true);
                var shortName = GetWeaponShortDisplayName(loading);
                _popup.PopupEntity($"Заряжание уже идёт: {shortName}.", seat, actor);
                return;
            }

            if (autoloader.ChamberedSlot is { } chambered &&
                CanDefaultSelectWeapon(vehicle, actor, seatComp, weapons, chambered, hardpoints, itemSlots, requireAmmo: false))
            {
                TrySelectHardpoint(seat, actor, chambered, fromUi: true, keepSelected: true);
                if (!IsApfsdsWeapon(chambered))
                {
                    var shortName = GetWeaponShortDisplayName(chambered);
                    _popup.PopupEntity($"В стволе уже заряжено: {shortName}.", seat, actor);
                }

                return;
            }
        }

        // 2. Свежий танк или пустой казённик: ищем лучший доступный вариант с приоритетом БОПС.
        EntityUid? apfsdsItem = null;
        var apfsdsUnavailableReason = (string?) null;

        EntityUid? bestHealthy = null;
        var bestHealthyRank = int.MaxValue;
        EntityUid? bestDamaged = null;
        var bestDamagedRank = int.MaxValue;

        foreach (var mountedSlot in mountedSlots)
        {
            if (!IsWeaponHardpointCandidate(mountedSlot) || mountedSlot.Item is not { } item)
                continue;

            if (!IsHardpointTypeAllowed(seatComp, mountedSlot.HardpointType))
                continue;

            var isApfsds = IsApfsdsWeapon(item);
            if (isApfsds)
                apfsdsItem = item;

            if (!IsSharedHardpointType(mountedSlot.HardpointType) &&
                weapons.HardpointOperators.TryGetValue(item, out var occupiedBy) &&
                occupiedBy != actor)
            {
                if (isApfsds)
                    apfsdsUnavailableReason = "занят другим оператором";
                continue;
            }

            if (IsWeaponDestroyed(item))
            {
                if (isApfsds)
                    apfsdsUnavailableReason = "выведен из строя";
                continue;
            }

            TryGetWeaponAmmoTotal(item, out var hasAmmo, out var totalRounds);
            if (hasAmmo && totalRounds <= 0)
            {
                if (isApfsds)
                    apfsdsUnavailableReason = "нет боеприпасов";
                continue;
            }

            var rank = GetDefaultWeaponPriorityRank(item, mountedSlot.HardpointType.Id);
            if (IsWeaponDamaged(item))
            {
                if (isApfsds)
                    apfsdsUnavailableReason = "повреждён";

                if (rank < bestDamagedRank)
                {
                    bestDamagedRank = rank;
                    bestDamaged = item;
                }
            }
            else
            {
                if (rank < bestHealthyRank)
                {
                    bestHealthyRank = rank;
                    bestHealthy = item;
                }
            }
        }

        if (bestHealthy is { } chosenHealthy)
        {
            TrySelectHardpoint(seat, actor, chosenHealthy, fromUi: true, keepSelected: true);

            if (hasAutoloader && !IsApfsdsWeapon(chosenHealthy))
            {
                var fallbackName = GetWeaponShortDisplayName(chosenHealthy);
                var reason = apfsdsItem == null
                    ? "БОПС не установлен"
                    : $"БОПС ({apfsdsUnavailableReason ?? "недоступен"})";
                _popup.PopupEntity($"{reason} — выбрано: {fallbackName}.", seat, actor, PopupType.SmallCaution);
            }

            return;
        }

        if (bestDamaged is { } chosenDamaged)
        {
            TrySelectHardpoint(seat, actor, chosenDamaged, fromUi: true, keepSelected: true);
            var name = GetWeaponShortDisplayName(chosenDamaged);
            if (IsApfsdsWeapon(chosenDamaged))
                _popup.PopupEntity($"Внимание: выбран повреждённый {name}.", seat, actor, PopupType.SmallCaution);
            else if (hasAutoloader)
            {
                var reason = apfsdsItem == null
                    ? "БОПС не установлен"
                    : $"БОПС ({apfsdsUnavailableReason ?? "недоступен"})";
                _popup.PopupEntity($"{reason} — выбрано повреждённое вооружение: {name}.", seat, actor, PopupType.SmallCaution);
            }

            return;
        }

        _popup.PopupEntity("Нет боеспособного вооружения с боеприпасами.", seat, actor, PopupType.SmallCaution);
    }

    private bool CanDefaultSelectWeapon(
        EntityUid vehicle,
        EntityUid actor,
        VehicleWeaponsSeatComponent seatComp,
        VehicleWeaponsComponent weapons,
        EntityUid weapon,
        HardpointSlotsComponent hardpoints,
        ItemSlotsComponent itemSlots,
        bool requireAmmo)
    {
        if (!Exists(weapon) || TerminatingOrDeleted(weapon))
            return false;

        if (!_topology.TryGetMountedSlotByItem(vehicle, weapon, out var mountedSlot, hardpoints, itemSlots) ||
            !IsWeaponHardpointCandidate(mountedSlot) ||
            !IsHardpointTypeAllowed(seatComp, mountedSlot.HardpointType))
        {
            return false;
        }

        if (!IsSharedHardpointType(mountedSlot.HardpointType) &&
            weapons.HardpointOperators.TryGetValue(weapon, out var occupiedBy) &&
            occupiedBy != actor)
        {
            return false;
        }

        if (IsWeaponDestroyed(weapon))
            return false;

        if (requireAmmo && TryGetWeaponAmmoTotal(weapon, out var hasAmmo, out var totalRounds) && hasAmmo && totalRounds <= 0)
            return false;

        return true;
    }

    private int GetDefaultWeaponPriorityRank(EntityUid item, string hardpointTypeId)
    {
        var protoId = MetaData(item).EntityPrototype?.ID;
        if (protoId != null)
        {
            if (protoId.StartsWith("DutyHardpointT90CannonAPFSDS", StringComparison.Ordinal))
                return 0;
            if (protoId.StartsWith("DutyHardpointT90CannonHEFrag", StringComparison.Ordinal))
                return 1;
            if (protoId.StartsWith("DutyHardpointT90CannonHEAT", StringComparison.Ordinal))
                return 2;
            if (protoId.StartsWith("DutyHardpointT90PKT", StringComparison.Ordinal))
                return 3;
            if (protoId.StartsWith("DutyHardpointT90Kord", StringComparison.Ordinal))
                return 4;
        }

        if (HasComp<DutyTankCannonComponent>(item))
            return 5;
        if (hardpointTypeId == "HardpointTypeLauncher")
            return 6;
        if (hardpointTypeId == "HardpointTypeSecondary")
            return 7;

        return 8;
    }

    private bool IsApfsdsWeapon(EntityUid item)
    {
        var protoId = MetaData(item).EntityPrototype?.ID;
        return protoId != null && protoId.StartsWith("DutyHardpointT90CannonAPFSDS", StringComparison.Ordinal);
    }

    #endregion

    #region Feature 6 — Приказы командира по вооружению и боеприпасам

    private void OnWeaponsOrder(Entity<VehicleWeaponsSeatComponent> ent, ref VehicleWeaponsOrderMessage args)
    {
        if (_net.IsClient || !Equals(args.UiKey, VehicleWeaponsUiKey.Key))
            return;

        if (args.Actor == default || !Exists(args.Actor) || TerminatingOrDeleted(args.Actor))
            return;

        if (!TryComp(args.Actor, out BuckleComponent? buckle) || buckle.BuckledTo != ent.Owner)
            return;

        if (!CanAccessWeaponsUi(ent.Owner, ent.Comp))
            return;

        if (!CanSeatIssueCommanderOrders(ent.Owner, ent.Comp))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Приказ по вооружению может отдать только командир.", args.MountedEntity);
            return;
        }

        if (!_mobState.IsAlive(args.Actor))
            return;

        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var vehicle) || vehicle == null)
            return;

        var vehicleUid = vehicle.Value;
        if (!TryComp(vehicleUid, out VehicleWeaponsComponent? weapons) ||
            !TryComp(vehicleUid, out HardpointSlotsComponent? hardpoints) ||
            !TryComp(vehicleUid, out ItemSlotsComponent? itemSlots))
        {
            return;
        }

        if (IsHullDestroyed(vehicleUid))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Корпус машины разрушен.", args.MountedEntity);
            return;
        }

        if (args.MountedEntity is not { Valid: true } netMounted ||
            !TryGetEntity(netMounted, out var mountedWeaponNullable) ||
            mountedWeaponNullable is not { } mountedWeapon ||
            !Exists(mountedWeapon) ||
            TerminatingOrDeleted(mountedWeapon))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Указанное вооружение не найдено.", args.MountedEntity);
            return;
        }

        if (!_topology.TryGetMountedSlotByItem(vehicleUid, mountedWeapon, out var mountedSlot, hardpoints, itemSlots) ||
            !IsWeaponHardpointCandidate(mountedSlot))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Указанное вооружение недоступно на этой машине.", args.MountedEntity);
            return;
        }

        // Собственное вооружение командира (например, Корд) выбирается напрямую, а не приказом наводчику.
        if (IsHardpointTypeAllowed(ent.Comp, mountedSlot.HardpointType))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Это ваше собственное вооружение — выбирайте его напрямую.", args.MountedEntity);
            return;
        }

        if (!TryGetPrimaryGunner(vehicleUid, out var gunnerUid, out _, out var gunnerSeatComp))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Нет наводчика на месте.", args.MountedEntity);
            return;
        }

        if (!IsHardpointTypeAllowed(gunnerSeatComp, mountedSlot.HardpointType))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Это вооружение недоступно наводчику.", args.MountedEntity);
            return;
        }

        if (!IsSharedHardpointType(mountedSlot.HardpointType) &&
            weapons.HardpointOperators.TryGetValue(mountedWeapon, out var currentOp) &&
            currentOp != gunnerUid)
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Орудие занято другим оператором.", args.MountedEntity);
            return;
        }

        if (IsWeaponDestroyed(mountedWeapon))
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Орудие выведено из строя.", args.MountedEntity);
            return;
        }

        if (TryGetWeaponAmmoTotal(mountedWeapon, out var hasAmmo, out var totalRounds) && hasAmmo && totalRounds <= 0)
        {
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Rejected,
                "Нет боеприпасов для этого орудия.", args.MountedEntity);
            return;
        }

        var displayName = GetWeaponShortDisplayName(mountedWeapon);

        // Если наводчик уже выбрал запрошенное оружие — подтверждаем без зависшей красной подсветки.
        if (TryGetSelectedWeaponForOperator(vehicleUid, gunnerUid, out var gunnerSelected) &&
            gunnerSelected == mountedWeapon)
        {
            ClearCommanderOrderIfMatches(vehicleUid, mountedWeapon);
            UpdateWeaponsUiForAllOperators(vehicleUid, weapons, hardpoints, itemSlots);
            SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.AlreadySelected,
                $"У наводчика уже выбрано: {displayName}.", args.MountedEntity);
            return;
        }

        var now = _timing.CurTime;
        var nextId = NextCommanderOrderId(vehicleUid);
        _commanderOrders[vehicleUid] = new ActiveCommanderWeaponOrder(
            nextId,
            args.Actor,
            gunnerUid,
            mountedWeapon,
            mountedSlot.CompositeId,
            now,
            now + VehicleWeaponsOrderDefaults.Duration);

        UpdateWeaponsUiForAllOperators(vehicleUid, weapons, hardpoints, itemSlots);
        SendOrderFeedback(ent.Owner, args.Actor, VehicleWeaponOrderFeedbackKind.Accepted,
            $"Приказ передан наводчику: {displayName}.", args.MountedEntity);

        var protoId = MetaData(mountedWeapon).EntityPrototype?.ID;
        var role = ResolveWeaponRole(mountedWeapon, mountedSlot.HardpointType.Id);
        var accepted = new DutyTankCommanderWeaponOrderAcceptedEvent(
            vehicleUid,
            args.Actor,
            gunnerUid,
            mountedWeapon,
            protoId,
            role,
            nextId);
        RaiseLocalEvent(ref accepted);
    }

    private bool TryGetActiveCommanderOrder(EntityUid vehicle, out ActiveCommanderWeaponOrder order)
    {
        if (!_commanderOrders.TryGetValue(vehicle, out order))
            return false;

        if (IsCommanderOrderExpiredOrInvalid(vehicle, order, _timing.CurTime))
        {
            _commanderOrders.Remove(vehicle);
            order = default;
            return false;
        }

        return true;
    }

    private void ClearCommanderOrderState(EntityUid vehicle)
    {
        _commanderOrders.Remove(vehicle);
        _commanderOrderSequences.Remove(vehicle);
    }

    private void ClearCommanderOrderIfMatches(EntityUid vehicle, EntityUid mountedWeapon)
    {
        if (_commanderOrders.TryGetValue(vehicle, out var order) && order.MountedWeapon == mountedWeapon)
            _commanderOrders.Remove(vehicle);
    }

    private void HandleSeatUnstrappedForCommanderOrder(EntityUid vehicle, EntityUid user, VehicleWeaponsSeatComponent seatComp)
    {
        if (!_commanderOrders.TryGetValue(vehicle, out var order))
            return;

        if (order.Commander == user || (seatComp.IsPrimaryOperatorSeat && order.Gunner == user))
            _commanderOrders.Remove(vehicle);
    }

    private void PruneCommanderOrderForSlots(EntityUid vehicle, HardpointSlotsComponent? hardpoints, ItemSlotsComponent? itemSlots)
    {
        if (!_commanderOrders.TryGetValue(vehicle, out var order))
            return;

        if (IsHullDestroyed(vehicle) ||
            !Exists(order.MountedWeapon) ||
            TerminatingOrDeleted(order.MountedWeapon) ||
            !Resolve(vehicle, ref hardpoints, logMissing: false) ||
            !Resolve(vehicle, ref itemSlots, logMissing: false) ||
            !_topology.TryGetMountedSlotByItem(vehicle, order.MountedWeapon, out var mountedSlot, hardpoints, itemSlots) ||
            !IsWeaponHardpointCandidate(mountedSlot) ||
            IsWeaponDestroyed(order.MountedWeapon))
        {
            _commanderOrders.Remove(vehicle);
        }
    }

    private bool CanSeatIssueCommanderOrders(EntityUid seat, VehicleWeaponsSeatComponent seatComp)
    {
        return !seatComp.IsPrimaryOperatorSeat &&
               seatComp.AllowUiSelection &&
               !HasComp<VehicleDriverSeatComponent>(seat);
    }

    private bool TryGetPrimaryGunner(
        EntityUid vehicle,
        out EntityUid gunnerUid,
        out EntityUid gunnerSeat,
        out VehicleWeaponsSeatComponent gunnerSeatComp)
    {
        gunnerUid = default;
        gunnerSeat = default;
        gunnerSeatComp = default!;

        var query = EntityQueryEnumerator<VehicleWeaponsOperatorComponent>();
        while (query.MoveNext(out var candidate, out var op))
        {
            if (op.Vehicle != vehicle || !Exists(candidate) || TerminatingOrDeleted(candidate))
                continue;

            if (!_mobState.IsAlive(candidate))
                continue;

            if (!TryGetUserWeaponsSeat(candidate, out var seat, out var seatComp) || !seatComp.IsPrimaryOperatorSeat)
                continue;

            gunnerUid = candidate;
            gunnerSeat = seat;
            gunnerSeatComp = seatComp;
            return true;
        }

        return false;
    }

    private void SendOrderFeedback(
        EntityUid seat,
        EntityUid recipient,
        VehicleWeaponOrderFeedbackKind kind,
        string message,
        NetEntity? mountedEntity)
    {
        _ui.ServerSendUiMessage(
            seat,
            VehicleWeaponsUiKey.Key,
            new VehicleWeaponsOrderFeedbackMessage(kind, message, mountedEntity),
            recipient);
    }

    private uint NextCommanderOrderId(EntityUid vehicle)
    {
        unchecked
        {
            var next = _commanderOrderSequences.TryGetValue(vehicle, out var cur) ? cur + 1 : 1;
            if (next == 0)
                next = 1;
            _commanderOrderSequences[vehicle] = next;
            return next;
        }
    }

    private bool IsHullDestroyed(EntityUid vehicle)
    {
        return TryComp(vehicle, out HardpointIntegrityComponent? frameIntegrity) && frameIntegrity.Integrity <= 0f;
    }

    private bool IsWeaponDestroyed(EntityUid weapon)
    {
        return TryComp(weapon, out HardpointIntegrityComponent? integrity) && integrity.Integrity <= 0f;
    }

    private bool IsWeaponDamaged(EntityUid weapon)
    {
        return TryComp(weapon, out HardpointIntegrityComponent? integrity) &&
               integrity.MaxIntegrity > 0f &&
               integrity.Integrity > 0f &&
               integrity.Integrity / integrity.MaxIntegrity < 0.5f;
    }

    private bool TryGetWeaponAmmoTotal(EntityUid weapon, out bool hasAmmo, out int totalRounds)
    {
        hasAmmo = false;
        totalRounds = 0;

        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(weapon, ref ammoEv);
        if (ammoEv.Capacity > 0)
        {
            hasAmmo = true;
            totalRounds += Math.Max(0, ammoEv.Count);
        }

        if (TryComp(weapon, out VehicleHardpointAmmoComponent? hardpointAmmo))
        {
            var magazineSize = Math.Max(1, hardpointAmmo.MagazineSize);
            if (TryComp(weapon, out Content.Shared.Weapons.Ranged.Components.BallisticAmmoProviderComponent? provider))
                magazineSize = _hardpointAmmo.GetMagazineSize(hardpointAmmo, provider);

            var stored = Math.Max(0, _hardpointAmmo.GetStoredRounds(hardpointAmmo, magazineSize));
            if (hardpointAmmo.MagazineSize > 0 || hardpointAmmo.MaxStoredMagazines > 0)
                hasAmmo = true;

            totalRounds += stored;
        }

        return true;
    }

    private VehicleWeaponRole ResolveWeaponRole(EntityUid item, string hardpointTypeId)
    {
        if (HasComp<DutyTankCannonComponent>(item))
            return VehicleWeaponRole.MainGun;
        if (hardpointTypeId == "HardpointTypeLauncher")
            return VehicleWeaponRole.Coaxial;
        if (hardpointTypeId == "HardpointTypeSecondary")
            return VehicleWeaponRole.Remote;
        return VehicleWeaponRole.Other;
    }

    private string GetWeaponShortDisplayName(EntityUid item)
    {
        var id = MetaData(item).EntityPrototype?.ID;
        if (id != null)
        {
            if (id.StartsWith("DutyHardpointT90CannonAPFSDS", StringComparison.Ordinal))
                return Loc.GetString("duty-tank-weapons-short-apfsds");
            if (id.StartsWith("DutyHardpointT90CannonHEFrag", StringComparison.Ordinal))
                return Loc.GetString("duty-tank-weapons-short-hefrag");
            if (id.StartsWith("DutyHardpointT90CannonHEAT", StringComparison.Ordinal))
                return Loc.GetString("duty-tank-weapons-short-heat");
            if (id.StartsWith("DutyHardpointT90PKT", StringComparison.Ordinal))
                return Loc.GetString("duty-tank-weapons-short-pkt");
            if (id.StartsWith("DutyHardpointT90Kord", StringComparison.Ordinal))
                return Loc.GetString("duty-tank-weapons-short-kord");
        }

        return Name(item);
    }

    #endregion
}
