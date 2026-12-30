using System;
using System.Collections.Generic;
using Content.Shared._Duty.RMCVehicle.Gun;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared.Buckle.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.UserInterface;
using Content.Shared.Vehicle.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Network;

namespace Content.Shared._RMC14.Vehicle;

public sealed partial class VehicleWeaponsSystem
{
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly DutyTankTurretPowerSystem _turretPower = default!;

    internal void RefreshVehicleWeaponsUi(EntityUid vehicle)
    {
        if (_net.IsClient)
            return;

        if (!TryComp(vehicle, out VehicleWeaponsComponent? weapons))
            return;

        UpdateWeaponsUiForAllOperators(vehicle, weapons);
    }

    private void OnWeaponsUiOpened(Entity<VehicleWeaponsSeatComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!Equals(args.UiKey, VehicleWeaponsUiKey.Key))
            return;

        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var vehicle) || vehicle == null)
            return;

        var vehicleUid = vehicle.Value;
        if (!TryComp(vehicleUid, out VehicleWeaponsComponent? weapons))
            return;

        var viewer = args.Actor;
        if (viewer == default || !Exists(viewer))
            return;

        if (!CanAccessWeaponsUi(ent.Owner, ent.Comp))
        {
            _ui.CloseUi(ent.Owner, VehicleWeaponsUiKey.Key, viewer);
            return;
        }

        UpdateWeaponsUi(ent.Owner, vehicleUid, weapons, operatorUid: viewer);
    }

    private void OnWeaponsUiClosed(Entity<VehicleWeaponsSeatComponent> ent, ref BoundUIClosedEvent args)
    {
        if (!Equals(args.UiKey, VehicleWeaponsUiKey.Key))
            return;
    }

    private void OnWeaponsSelect(Entity<VehicleWeaponsSeatComponent> ent, ref VehicleWeaponsSelectMessage args)
    {
        if (!Equals(args.UiKey, VehicleWeaponsUiKey.Key))
            return;

        if (args.Actor == default || !Exists(args.Actor))
            return;

        if (!TryComp(args.Actor, out BuckleComponent? buckle) || buckle.BuckledTo != ent.Owner)
            return;

        if (!CanAccessWeaponsUi(ent.Owner, ent.Comp) || !CanUseHardpointActions(args.Actor, forUi: true))
            return;

        var mountedWeapon = args.MountedEntity != null
            ? GetEntity(args.MountedEntity.Value)
            : (EntityUid?) null;

        TrySelectHardpoint(ent.Owner, args.Actor, mountedWeapon, fromUi: true, keepSelected: args.KeepSelected);
    }

    private void OnWeaponsStabilization(Entity<VehicleWeaponsSeatComponent> ent, ref VehicleWeaponsStabilizationMessage args)
    {
        if (!Equals(args.UiKey, VehicleWeaponsUiKey.Key))
            return;

        if (args.Actor == default || !Exists(args.Actor))
            return;

        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var vehicle) || vehicle == null)
            return;

        var vehicleUid = vehicle.Value;
        if (!TryComp(vehicleUid, out VehicleWeaponsComponent? weapons) || weapons.Operator != args.Actor)
            return;

        if (!TryComp(args.Actor, out BuckleComponent? buckle) || buckle.BuckledTo != ent.Owner)
            return;

        if (!CanAccessWeaponsUi(ent.Owner, ent.Comp))
            return;

        HardpointSlotsComponent? hardpoints = null;
        ItemSlotsComponent? itemSlots = null;
        if (!Resolve(vehicleUid, ref hardpoints, logMissing: false) ||
            !Resolve(vehicleUid, ref itemSlots, logMissing: false))
        {
            return;
        }

        if (!weapons.OperatorSelections.TryGetValue(args.Actor, out var selectedWeapon) ||
            !Exists(selectedWeapon))
        {
            return;
        }

        if (!TryComp(selectedWeapon, out VehicleTurretComponent? turret) ||
            !_turret.TryResolveRotationTarget(selectedWeapon, out var targetUid, out var targetTurret))
        {
            return;
        }

        if (!targetTurret.RotateToCursor)
            return;

        targetTurret.StabilizedRotation = args.Enabled;
        var vehicleRot = _transform.GetWorldRotation(vehicleUid);
        var currentWorld = (targetTurret.WorldRotation + vehicleRot).Reduced();
        if (args.Enabled)
            targetTurret.TargetRotation = currentWorld;
        else
            targetTurret.TargetRotation = targetTurret.WorldRotation;
        Dirty(targetUid, targetTurret);

        UpdateWeaponsUiForAllOperators(vehicleUid, weapons, hardpoints, itemSlots);
    }

    private void OnWeaponsAutoMode(Entity<VehicleWeaponsSeatComponent> ent, ref VehicleWeaponsAutoModeMessage args)
    {
        if (!Equals(args.UiKey, VehicleWeaponsUiKey.Key))
            return;

        if (args.Actor == default || !Exists(args.Actor))
            return;

        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var vehicle) || vehicle == null)
            return;

        var vehicleUid = vehicle.Value;
        if (!TryComp(vehicleUid, out VehicleWeaponsComponent? weapons) || weapons.Operator != args.Actor)
            return;

        if (!TryComp(args.Actor, out BuckleComponent? buckle) || buckle.BuckledTo != ent.Owner)
            return;

        if (!CanAccessWeaponsUi(ent.Owner, ent.Comp))
            return;

        // _Duty: развёртываемой техники (автотурель) из RMC не портировали — переключателю нечего менять.
        UpdateWeaponsUiForAllOperators(vehicleUid, weapons);
    }

    private void UpdateWeaponsUi(
        EntityUid seat,
        EntityUid vehicle,
        VehicleWeaponsComponent? weapons = null,
        HardpointSlotsComponent? hardpoints = null,
        ItemSlotsComponent? itemSlots = null,
        EntityUid? operatorUid = null)
    {
        if (_net.IsClient)
            return;

        if (!TryComp(seat, out VehicleWeaponsSeatComponent? seatComp))
            return;

        if (!CanAccessWeaponsUi(seat, seatComp))
        {
            seatComp.Ui = new VehicleWeaponsUiState(
                GetNetEntity(vehicle),
                new List<VehicleWeaponsUiEntry>(),
                false,
                false,
                false,
                false,
                canOperate: false,
                isLookingOutside: false,
                allowUiSelection: false);
            Dirty(seat, seatComp);

            if (operatorUid is { } blockedUid && Exists(blockedUid))
                _ui.CloseUi(seat, VehicleWeaponsUiKey.Key, blockedUid);

            return;
        }

        if (!Resolve(vehicle, ref weapons, logMissing: false))
            return;

        if (!Resolve(vehicle, ref hardpoints, logMissing: false))
            return;

        if (!Resolve(vehicle, ref itemSlots, logMissing: false))
            return;

        if (operatorUid == null)
            operatorUid = weapons.Operator;

        VehicleWeaponsSeatComponent? operatorSeatComp = null;
        if (operatorUid != null)
            TryGetUserWeaponsSeat(operatorUid.Value, out _, out operatorSeatComp);

        EntityUid? operatorSelection = null;
        if (operatorUid != null &&
            weapons.OperatorSelections.TryGetValue(operatorUid.Value, out var selectedWeapon))
        {
            operatorSelection = selectedWeapon;
        }

        if (operatorSelection == null &&
            operatorUid != null &&
            operatorSeatComp != null &&
            !operatorSeatComp.AllowUiSelection &&
            weapons.Operator is { } primaryOperator &&
            weapons.OperatorSelections.TryGetValue(primaryOperator, out var primarySelection))
        {
            operatorSelection = primarySelection;
        }

        var mountedSlots = _topology.GetMountedSlots(vehicle, hardpoints, itemSlots);
        var entries = new List<VehicleWeaponsUiEntry>(mountedSlots.Count);
        var hullDestroyed = TryComp(vehicle, out HardpointIntegrityComponent? frameIntegrity) &&
                            frameIntegrity.Integrity <= 0f;
        var isLookingOutside = operatorUid == null ||
                               !TryComp(operatorUid.Value, out VehicleViewToggleComponent? viewToggle) ||
                               viewToggle.IsOutside;
        var allowUiSelection = seatComp.AllowUiSelection && (operatorSeatComp == null || operatorSeatComp.AllowUiSelection);
        var canUseHardpointActions = !hullDestroyed &&
                                     (operatorUid == null || CanUseHardpointActions(operatorUid.Value, forUi: true));

        var hasAutoloader = TryFindAutoloader(vehicle, mountedSlots, itemSlots, out var autoloader);
        var autoloaderPowered = !hasAutoloader || _turretPower.IsPowered(vehicle, DutyTankModule.Autoloader);
        var autoloaderDamaged = hasAutoloader && autoloaderPowered &&
                                _turretPower.GetFraction(vehicle, DutyTankModule.Autoloader) < 0.5f;
        var loadMode = (byte) (!autoloaderPowered ? 0 : autoloaderDamaged ? 2 : 1);

        // _Duty: сведения о роли командира и активном приказе по вооружению/боеприпасам.
        var canIssueCommanderOrders = CanSeatIssueCommanderOrders(seat, seatComp);
        var hasActiveOrder = TryGetActiveCommanderOrder(vehicle, out var activeOrder);
        VehicleWeaponsSeatComponent? gunnerSeatComp = null;
        if (canIssueCommanderOrders && TryGetPrimaryGunner(vehicle, out _, out _, out var resolvedGunnerSeat))
            gunnerSeatComp = resolvedGunnerSeat;

        EntityUid? chamberedEntity = hasAutoloader ? autoloader!.ChamberedSlot : null;
        if (chamberedEntity is { } c && !Exists(c))
            chamberedEntity = null;

        EntityUid? loadingTargetEntity = hasAutoloader ? autoloader!.LoadingTarget : null;
        if (loadingTargetEntity is { } lt && !Exists(lt))
            loadingTargetEntity = null;

        foreach (var mountedSlot in mountedSlots)
        {
            if (!IsWeaponHardpointCandidate(mountedSlot))
                continue;

            var canCommanderOrder = canIssueCommanderOrders &&
                                    !hullDestroyed &&
                                    mountedSlot.Item != null &&
                                    !IsHardpointTypeAllowed(seatComp, mountedSlot.HardpointType) &&
                                    (gunnerSeatComp == null || IsHardpointTypeAllowed(gunnerSeatComp, mountedSlot.HardpointType));
            var isCommanderOrdered = hasActiveOrder &&
                                     mountedSlot.Item != null &&
                                     mountedSlot.Item.Value == activeOrder.MountedWeapon;

            entries.Add(CreateMountedSlotUiEntry(
                mountedSlot,
                weapons,
                operatorUid,
                operatorSelection,
                canUseHardpointActions,
                operatorSeatComp,
                hullDestroyed,
                hasAutoloader,
                autoloaderPowered,
                autoloaderDamaged,
                loadMode,
                chamberedEntity,
                loadingTargetEntity,
                autoloader,
                canCommanderOrder,
                isCommanderOrdered));
        }

        var canToggleStabilization = false;
        var stabilizationEnabled = false;
        var canToggleAuto = false;
        var autoEnabled = false;

        var canControlToggles = !hullDestroyed && operatorUid != null && weapons.Operator == operatorUid;
        if (canControlToggles &&
            operatorSelection != null &&
            Exists(operatorSelection.Value) &&
            TryComp(operatorSelection.Value, out VehicleTurretComponent? selectedTurret) &&
            _turret.TryResolveRotationTarget(operatorSelection.Value, out _, out var targetTurret))
        {
            stabilizationEnabled = targetTurret.StabilizedRotation;
            canToggleStabilization = targetTurret.RotateToCursor;
        }

        // _Duty: VehicleDeployable (автотурель) не портирован — кнопка авторежима всегда скрыта.

        seatComp.Ui = new VehicleWeaponsUiState(
            GetNetEntity(vehicle),
            entries,
            canToggleStabilization,
            stabilizationEnabled,
            canToggleAuto,
            autoEnabled,
            canOperate: canUseHardpointActions,
            isLookingOutside: isLookingOutside,
            allowUiSelection: allowUiSelection,
            hullDestroyed: hullDestroyed,
            hasAutoloader: hasAutoloader,
            autoloaderPowered: autoloaderPowered,
            autoloaderDamaged: autoloaderDamaged,
            chamberedWeapon: chamberedEntity != null ? GetNetEntity(chamberedEntity.Value) : null,
            loadingTargetWeapon: loadingTargetEntity != null ? GetNetEntity(loadingTargetEntity.Value) : null,
            loadStart: hasAutoloader ? autoloader!.LoadStart : TimeSpan.Zero,
            loadEnd: hasAutoloader ? autoloader!.LoadEnd : TimeSpan.Zero,
            loadMode: loadMode,
            canIssueCommanderOrders: canIssueCommanderOrders,
            commanderOrderId: hasActiveOrder ? activeOrder.OrderId : 0,
            commanderOrderWeapon: hasActiveOrder ? GetNetEntity(activeOrder.MountedWeapon) : null,
            commanderOrderSlotId: hasActiveOrder ? activeOrder.SlotId : null,
            commanderOrderStart: hasActiveOrder ? activeOrder.StartTime : TimeSpan.Zero,
            commanderOrderEnd: hasActiveOrder ? activeOrder.EndTime : TimeSpan.Zero);
        Dirty(seat, seatComp);
    }

    private bool TryFindAutoloader(
        EntityUid vehicle,
        IReadOnlyList<VehicleMountedSlot> mountedSlots,
        ItemSlotsComponent itemSlots,
        out DutyTankAutoloaderComponent? autoloader)
    {
        foreach (var mountedSlot in mountedSlots)
        {
            if (mountedSlot.Item is not { } item || !HasComp<DutyTankCannonComponent>(item))
                continue;

            if (_container.TryGetContainingContainer((item, null), out var container) &&
                TryComp(container.Owner, out DutyTankAutoloaderComponent? found))
            {
                autoloader = found;
                return true;
            }
        }

        if (_itemSlots.TryGetSlot((vehicle, itemSlots), "primary", out var primarySlot) &&
            primarySlot.Item is { } turret &&
            TryComp(turret, out DutyTankAutoloaderComponent? primaryAuto))
        {
            autoloader = primaryAuto;
            return true;
        }

        autoloader = null;
        return false;
    }

    /// <summary>
    /// Остаток и полная длительность перезарядки оружия, с. Берётся большее из темпа стрельбы (<c>Gun.NextFire</c>)
    /// и перезарядки, о которой сообщил обработчик <see cref="DutyGetGunCooldownEvent"/> (автомат заряжания танка).
    /// </summary>
    private void GetGunCooldown(EntityUid weapon, GunComponent gun, out float remaining, out float total)
    {
        remaining = 0f;
        total = gun.FireRateModified > 0f ? 1f / gun.FireRateModified : 0f;

        var left = gun.NextFire - _timing.CurTime;
        if (left > TimeSpan.Zero)
            remaining = (float) left.TotalSeconds;

        var ev = new DutyGetGunCooldownEvent();
        RaiseLocalEvent(weapon, ref ev);
        if (!ev.Handled)
            return;

        remaining = Math.Max(remaining, ev.Remaining);
        total = Math.Max(total, ev.Total);
    }

    private VehicleWeaponsUiEntry CreateMountedSlotUiEntry(
        VehicleMountedSlot mountedSlot,
        VehicleWeaponsComponent weapons,
        EntityUid? operatorUid,
        EntityUid? operatorSelection,
        bool canUseHardpointActions,
        VehicleWeaponsSeatComponent? operatorSeatComp,
        bool hullDestroyed,
        bool hasAutoloader,
        bool autoloaderPowered,
        bool autoloaderDamaged,
        byte loadMode,
        EntityUid? chamberedEntity,
        EntityUid? loadingTargetEntity,
        DutyTankAutoloaderComponent? autoloader,
        bool canCommanderOrder,
        bool isCommanderOrdered)
    {
        var slotAllowed = operatorSeatComp == null || IsHardpointTypeAllowed(operatorSeatComp, mountedSlot.HardpointType);
        var sharedSelection = IsSharedHardpointType(mountedSlot.HardpointType);
        var hasItem = mountedSlot.Item != null;
        var item = mountedSlot.Item;
        string? installedName = null;
        NetEntity? installedEntity = null;

        if (item != null)
        {
            installedName = Name(item.Value);
            installedEntity = GetNetEntity(item.Value);
        }

        var operatorName = (string?) null;
        var operatorIsSelf = false;
        EntityUid slotOperator = default;
        var hasOperator = item != null && weapons.HardpointOperators.TryGetValue(item.Value, out slotOperator);
        if (hasOperator)
        {
            operatorName = Name(slotOperator);
            operatorIsSelf = operatorUid != null && slotOperator == operatorUid.Value;
        }

        var selectable = canUseHardpointActions &&
                         slotAllowed &&
                         item != null &&
                         HasComp<VehicleTurretComponent>(item.Value);
        if (selectable && hasOperator && !operatorIsSelf && !sharedSelection)
            selectable = false;

        var selected = item != null &&
                       operatorSelection != null &&
                       operatorSelection.Value == item.Value;

        var ammoCount = 0;
        var ammoCapacity = 0;
        var hasAmmo = false;
        var cooldownRemaining = 0f;
        var cooldownTotal = 0f;
        var isOnCooldown = false;

        if (item != null && TryComp(item.Value, out GunComponent? gun))
        {
            var ammoEv = new GetAmmoCountEvent();
            RaiseLocalEvent(item.Value, ref ammoEv);
            ammoCount = ammoEv.Count;
            ammoCapacity = ammoEv.Capacity;
            hasAmmo = ammoEv.Capacity > 0;

            // _Duty: перезарядка может быть не от темпа стрельбы, а от автомата заряжания (см. GetGunCooldown).
            GetGunCooldown(item.Value, gun, out cooldownRemaining, out cooldownTotal);
            isOnCooldown = cooldownRemaining > 0.001f;
        }

        var magazineSize = 0;
        var storedMagazines = 0;
        var maxStoredMagazines = 0;
        var hasMagazineData = false;
        var integrity = 0f;
        var maxIntegrity = 0f;
        var hasIntegrity = false;

        if (item != null && TryComp(item.Value, out VehicleHardpointAmmoComponent? hardpointAmmo))
        {
            magazineSize = Math.Max(1, hardpointAmmo.MagazineSize);
            if (TryComp(item.Value, out BallisticAmmoProviderComponent? ammoProvider))
                magazineSize = _hardpointAmmo.GetMagazineSize(hardpointAmmo, ammoProvider);

            storedMagazines = _hardpointAmmo.GetStoredRounds(hardpointAmmo, magazineSize);
            maxStoredMagazines = _hardpointAmmo.GetMaxStoredRounds(hardpointAmmo, magazineSize);
            hasMagazineData = hardpointAmmo.MagazineSize > 0 || hardpointAmmo.MaxStoredMagazines > 0;
        }

        if (item != null && TryComp(item.Value, out HardpointIntegrityComponent? hardpointIntegrity))
        {
            integrity = hardpointIntegrity.Integrity;
            maxIntegrity = hardpointIntegrity.MaxIntegrity;
            hasIntegrity = true;
        }

        var usesAutoloader = item != null && hasAutoloader && HasComp<DutyTankCannonComponent>(item.Value);
        var isChambered = usesAutoloader && item != null && chamberedEntity == item.Value;
        var isLoadingTarget = usesAutoloader && item != null && loadingTargetEntity == item.Value;

        if (usesAutoloader && isLoadingTarget && autoloader != null)
        {
            cooldownRemaining = (float) Math.Max(0.0, (autoloader.LoadEnd - _timing.CurTime).TotalSeconds);
            cooldownTotal = (float) Math.Max(0.0, (autoloader.LoadEnd - autoloader.LoadStart).TotalSeconds);
            isOnCooldown = cooldownRemaining > 0.001f;
        }

        var (shortName, iconPath, iconState, role) = ResolveWeaponPresentation(item, installedName, usesAutoloader, mountedSlot.HardpointType.Id);
        var loadState = ComputeLoadState(
            hasItem,
            hullDestroyed,
            hasIntegrity,
            integrity,
            maxIntegrity,
            hasOperator,
            operatorIsSelf,
            sharedSelection,
            slotAllowed,
            canUseHardpointActions,
            selected,
            usesAutoloader,
            isChambered,
            isLoadingTarget,
            loadingTargetEntity != null,
            chamberedEntity != null,
            autoloaderPowered,
            autoloaderDamaged,
            loadMode,
            hasAmmo,
            ammoCount,
            storedMagazines,
            isOnCooldown,
            cooldownRemaining);

        return new VehicleWeaponsUiEntry(
            mountedSlot.CompositeId,
            mountedSlot.HardpointType.Id,
            installedEntity,
            installedName,
            installedEntity,
            hasItem,
            selectable,
            selected,
            ammoCount,
            ammoCapacity,
            hasAmmo,
            magazineSize,
            storedMagazines,
            maxStoredMagazines,
            hasMagazineData,
            operatorName,
            operatorIsSelf,
            integrity,
            maxIntegrity,
            hasIntegrity,
            cooldownRemaining,
            cooldownTotal,
            isOnCooldown,
            shortName,
            iconPath,
            iconState,
            role,
            usesAutoloader,
            isChambered,
            isLoadingTarget,
            loadState,
            usesAutoloader ? loadMode : (byte) 1,
            canCommanderOrder,
            isCommanderOrdered);
    }

    private (string? ShortName, string? IconPath, string? IconState, VehicleWeaponRole Role) ResolveWeaponPresentation(
        EntityUid? item,
        string? installedName,
        bool usesAutoloader,
        string hardpointTypeId)
    {
        var role = VehicleWeaponRole.Other;
        if (usesAutoloader)
            role = VehicleWeaponRole.MainGun;
        else if (hardpointTypeId == "HardpointTypeLauncher")
            role = VehicleWeaponRole.Coaxial;
        else if (hardpointTypeId == "HardpointTypeSecondary")
            role = VehicleWeaponRole.Remote;

        if (item == null || !TryComp(item.Value, out MetaDataComponent? meta) || meta.EntityPrototype is not { } proto)
            return (installedName, null, null, role);

        var id = proto.ID;
        if (id.StartsWith("DutyHardpointT90CannonAPFSDS", StringComparison.Ordinal))
            return (Loc.GetString("duty-tank-weapons-short-apfsds"), "_Duty/Tank/parts.rsi", "shell_apfsds", VehicleWeaponRole.MainGun);

        if (id.StartsWith("DutyHardpointT90CannonHEFrag", StringComparison.Ordinal))
            return (Loc.GetString("duty-tank-weapons-short-hefrag"), "_Duty/Tank/parts.rsi", "shell_hefrag", VehicleWeaponRole.MainGun);

        if (id.StartsWith("DutyHardpointT90CannonHEAT", StringComparison.Ordinal))
            return (Loc.GetString("duty-tank-weapons-short-heat"), "_Duty/Tank/parts.rsi", "shell_heat", VehicleWeaponRole.MainGun);

        if (id.StartsWith("DutyHardpointT90PKT", StringComparison.Ordinal))
            return (Loc.GetString("duty-tank-weapons-short-pkt"), "_Duty/Tank/parts.rsi", "pktm", VehicleWeaponRole.Coaxial);

        if (id.StartsWith("DutyHardpointT90Kord", StringComparison.Ordinal))
            return (Loc.GetString("duty-tank-weapons-short-kord"), "_Duty/Tank/parts.rsi", "kord", VehicleWeaponRole.Remote);

        return (installedName, null, null, role);
    }

    private static VehicleWeaponLoadState ComputeLoadState(
        bool hasItem,
        bool hullDestroyed,
        bool hasIntegrity,
        float integrity,
        float maxIntegrity,
        bool hasOperator,
        bool operatorIsSelf,
        bool sharedSelection,
        bool slotAllowed,
        bool canUseHardpointActions,
        bool selected,
        bool usesAutoloader,
        bool isChambered,
        bool isLoadingTarget,
        bool anyLoading,
        bool anyChambered,
        bool autoloaderPowered,
        bool autoloaderDamaged,
        byte loadMode,
        bool hasAmmo,
        int ammoCount,
        int storedMagazines,
        bool isOnCooldown,
        float cooldownRemaining)
    {
        if (!hasItem)
            return VehicleWeaponLoadState.Unavailable;

        if (hullDestroyed || (hasIntegrity && integrity <= 0f))
            return VehicleWeaponLoadState.Destroyed;

        if (hasOperator && !operatorIsSelf && !sharedSelection)
            return VehicleWeaponLoadState.Occupied;

        if (!slotAllowed || !canUseHardpointActions)
            return VehicleWeaponLoadState.Unavailable;

        var totalRounds = Math.Max(0, ammoCount) + Math.Max(0, storedMagazines);
        var isDamaged = hasIntegrity && maxIntegrity > 0f && integrity / maxIntegrity < 0.5f;

        if (usesAutoloader)
        {
            if (isLoadingTarget)
            {
                return loadMode switch
                {
                    0 => VehicleWeaponLoadState.ManualLoading,
                    2 => VehicleWeaponLoadState.DamagedLoading,
                    _ => VehicleWeaponLoadState.Loading,
                };
            }

            if (isChambered)
                return selected ? VehicleWeaponLoadState.Ready : VehicleWeaponLoadState.ChamberedNotSelected;

            if (hasAmmo && totalRounds <= 0)
                return VehicleWeaponLoadState.Empty;

            if (!autoloaderPowered)
                return VehicleWeaponLoadState.NoPower;

            if (isDamaged)
                return VehicleWeaponLoadState.Damaged;

            if (anyChambered || anyLoading)
                return VehicleWeaponLoadState.OtherChambered;

            return VehicleWeaponLoadState.None;
        }

        if (hasAmmo && totalRounds <= 0)
            return VehicleWeaponLoadState.Empty;

        if (isDamaged)
            return VehicleWeaponLoadState.Damaged;

        if (isOnCooldown && cooldownRemaining > 0.25f)
            return VehicleWeaponLoadState.Loading;

        return VehicleWeaponLoadState.Ready;
    }

    private void UpdateWeaponsUiForAllOperators(
        EntityUid vehicle,
        VehicleWeaponsComponent weapons,
        HardpointSlotsComponent? hardpoints = null,
        ItemSlotsComponent? itemSlots = null,
        bool refreshActions = false)
    {
        var query = EntityQueryEnumerator<VehicleWeaponsOperatorComponent>();
        while (query.MoveNext(out var operatorUid, out var operatorComp))
        {
            if (operatorComp.Vehicle != vehicle)
                continue;

            if (!TryGetUserWeaponsSeat(operatorUid, out var seat, out var seatComp))
                continue;

            if (refreshActions)
                RefreshHardpointActions(operatorUid, vehicle, weapons, operatorComp, hardpoints, itemSlots);

            if (!CanAccessWeaponsUi(seat, seatComp))
            {
                _ui.CloseUi(seat, VehicleWeaponsUiKey.Key, operatorUid);
                continue;
            }

            UpdateWeaponsUi(seat, vehicle, weapons, hardpoints, itemSlots, operatorUid);
        }
    }
}
