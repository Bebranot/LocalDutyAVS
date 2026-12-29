using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Ghost;
using Content.Shared.Ghost.Components;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Popups;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared.Physics;

namespace Content.Shared._RMC14.Vehicle;

public sealed partial class VehicleSystem : EntitySystem
{
    private static readonly EntProtoId VehicleKey = "RMCVehicleKey";

    private const float CrashMinSpeedFraction = 0.9f;
    private const float CrashThrowSpeed = 10f;

    private static readonly SoundSpecifier XenoFrameBreachSound = new SoundCollectionSpecifier("XenoPry");

    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!; // _Duty: отстёгивание при вытаскивании из техники
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedEyeSystem _eye = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!; // _Duty: проверка досягаемости при вытаскивании
    [Dependency] private readonly SharedJobSystem _job = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly MapLoaderSystem _mapLoader = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SkillsSystem _skills = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly VehicleLockSystem _vehicleLock = default!;
    [Dependency] private readonly Content.Shared._Duty.Tank.Hatch.DutyTankHatchSystem _dutyHatch = default!; // _Duty: люк танка
    [Dependency] private readonly Content.Shared.Vehicle.Systems.VehicleSystem _vehicles = default!;
    [Dependency] private readonly VehicleViewToggleSystem _viewToggle = default!;

    private readonly HashSet<EntityUid> _intersecting = new();

    private EntityQuery<MeleeWeaponComponent> _meleeWeaponQuery;

    public override void Initialize()
    {
        InitializeDuty(); // _Duty: адаптер оператора под ванильный VehicleSystem
        _meleeWeaponQuery = GetEntityQuery<MeleeWeaponComponent>();

        SubscribeLocalEvent<VehicleEnterComponent, ActivateInWorldEvent>(OnVehicleEnterActivate);
        SubscribeLocalEvent<VehicleEnterComponent, ComponentShutdown>(OnVehicleEnterShutdown);
        SubscribeLocalEvent<VehicleExitComponent, ActivateInWorldEvent>(OnVehicleExitActivate);
        SubscribeLocalEvent<VehicleExitComponent, CanDropTargetEvent>(OnVehicleExitCanDropTarget); // _Duty: перетаскивание человека на выход
        SubscribeLocalEvent<VehicleExitComponent, DragDropTargetEvent>(OnVehicleExitDragDropTarget); // _Duty: вытаскивание человека наружу
        SubscribeLocalEvent<VehicleExitComponent, ComponentShutdown>(OnVehicleExitShutdown); // _Duty: сброс PendingExit
        SubscribeLocalEvent<VehicleEnterComponent, VehicleEnterDoAfterEvent>(OnVehicleEnterDoAfter);
        SubscribeLocalEvent<VehicleExitComponent, VehicleExitDoAfterEvent>(OnVehicleExitDoAfter);
        SubscribeLocalEvent<VehicleExitComponent, VehicleDragExitDoAfterEvent>(OnVehicleExitDragDoAfter); // _Duty: завершение вытаскивания

        SubscribeLocalEvent<VehicleDriverSeatComponent, StrapAttemptEvent>(OnDriverSeatStrapAttempt);
        SubscribeLocalEvent<VehicleDriverSeatComponent, StrappedEvent>(OnDriverSeatStrapped);
        SubscribeLocalEvent<VehicleDriverSeatComponent, UnstrappedEvent>(OnDriverSeatUnstrapped);

        SubscribeLocalEvent<VehicleOperatorComponent, OnVehicleEnteredEvent>(OnVehicleOperatorEntered);
        SubscribeLocalEvent<VehicleOperatorComponent, OnVehicleExitedEvent>(OnVehicleOperatorExited);
        SubscribeLocalEvent<VehicleInteriorOccupantComponent, ComponentStartup>(OnOccupantStartup);
        SubscribeLocalEvent<VehicleInteriorOccupantComponent, ComponentRemove>(OnOccupantRemove);
        SubscribeLocalEvent<VehicleInteriorOccupantComponent, MapUidChangedEvent>(OnOccupantMapChanged);
        SubscribeLocalEvent<VehicleInteriorOccupantComponent, MetaFlagRemoveAttemptEvent>(OnOccupantMetaFlagRemoveAttempt);
        SubscribeLocalEvent<HardpointIntegrityComponent, VehicleCanRunEvent>(OnFrameVehicleCanRun);

        SubscribeLocalEvent<VehicleDemolitionComponent, InteractUsingEvent>(OnDemolitionInteractUsing);
        SubscribeLocalEvent<VehicleDemolitionComponent, VehicleDemolitionDoAfterEvent>(OnDemolitionDoAfter);
    }

    private void OnVehicleEnterActivate(Entity<VehicleEnterComponent> ent, ref ActivateInWorldEvent args)
    {
        if (_net.IsClient)
            return;

        if (args.Handled)
            return;

        args.Handled = TryStartEnter(ent, args.User);
    }

    /// <summary>
    /// _Duty: начало посадки вынесено из обработчика клика, чтобы залезать можно было и через контекстное меню.
    /// </summary>
    public bool TryStartEnter(Entity<VehicleEnterComponent> ent, EntityUid user)
    {
        if (_net.IsClient)
            return false;

        if (IsEntryBlockedByLock(ent.Owner, user))
        {
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-locked"), user, user, PopupType.SmallCaution);
            return true;
        }

        if (!TryFindEntry(ent, user, out var entryIndex))
        {
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-use-doorway"), user, user);
            return false;
        }

        if (!HasComp<GhostComponent>(user) &&
            !TryPrepareEnter(ent, user, entryIndex, popup: true, out _, out _, out _, out _, out _))
        {
            return false;
        }

        if (HasComp<GhostComponent>(user))
            return TryEnter(ent, user, entryIndex);

        var interior = EnsureComp<VehicleInteriorComponent>(ent.Owner);

        if (!interior.EntryLocks.Add(entryIndex))
        {
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-busy"), user, user);
            return false;
        }

        var doAfter = new DoAfterArgs(EntityManager, user, GetEnterDoAfter(ent, user), new VehicleEnterDoAfterEvent { EntryIndex = entryIndex }, ent.Owner)
        {
            BreakOnMove = true,
            BreakOnDamage = false,
            NeedHand = false,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
        {
            interior.EntryLocks.Remove(entryIndex);
            return false;
        }

        if (CanBypassLockWithDestroyedFrame(ent.Owner, user))
            _audio.PlayPvs(XenoFrameBreachSound, ent.Owner);

        return true;
    }

    private float GetEnterDoAfter(Entity<VehicleEnterComponent> ent, EntityUid user)
    {
        if (HasComp<XenoComponent>(user))
            return ent.Comp.XenoEnterDoAfter;

        if (TryComp(user, out PullerComponent? puller) &&
            puller.Pulling is { } pulling &&
            pulling != ent.Owner)
        {
            return ent.Comp.DragEnterDoAfter;
        }

        return ent.Comp.EnterDoAfter;
    }

    private bool TryEnter(Entity<VehicleEnterComponent> ent, EntityUid user, int entryIndex = -1)
    {
        if (!TryPrepareEnter(ent, user, entryIndex, popup: true, out var interior, out var coords, out var isGhost, out var isXeno, out var pulled))
            return false;

        if (!isGhost)
            TrackOccupant(user, ent.Owner, isXeno);

        if (pulled is { } pulledUid)
            TrackOccupant(pulledUid, ent.Owner, HasComp<XenoComponent>(pulledUid));

        var targetMapCoords = _transform.ToMapCoordinates(coords);
        HandlePulling(user, targetMapCoords);
        return true;
    }

    private bool TryPrepareEnter(
        Entity<VehicleEnterComponent> ent,
        EntityUid user,
        int entryIndex,
        bool popup,
        [NotNullWhen(true)] out VehicleInteriorComponent? interior,
        out EntityCoordinates coords,
        out bool isGhost,
        out bool isXeno,
        out EntityUid? pulled)
    {
        interior = null;
        coords = default;
        isGhost = HasComp<GhostComponent>(user);
        isXeno = HasComp<XenoComponent>(user);
        pulled = null;

        if (IsEntryBlockedByLock(ent.Owner, user))
        {
            if (popup)
                _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-locked"), user, user, PopupType.SmallCaution);

            return false;
        }

        if (!EnsureInterior(ent, out interior))
            return false;

        if (!isGhost)
            PruneTrackedOccupants(ent.Owner, interior);

        if (!isGhost && isXeno)
        {
            if (!CanEnterAsXeno(ent, interior.Xenos, user))
            {
                if (popup)
                    _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-xeno-full"), user, user);

                return false;
            }
        }
        else if (!isGhost)
        {
            if (!CanEnterAsPassenger(ent, interior.Passengers, user))
            {
                if (popup)
                    _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-passenger-full"), user, user);

                return false;
            }
        }

        if (!TryGetInteriorEntryCoordinates(ent, entryIndex, out coords))
            return false;

        if (!isGhost &&
            TryComp(user, out PullerComponent? puller) &&
            puller.Pulling is { } pulling &&
            pulling != ent.Owner &&
            !HasComp<GhostComponent>(pulling))
        {
            pulled = pulling;
        }

        if (pulled is not { } pulledUid)
            return true;

        if (_whitelist.IsWhitelistPass(ent.Comp.PulledBlacklist, pulledUid))
        {
            if (popup)
                _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-pulled-forbidden", ("pulled", pulledUid)), user, user, PopupType.SmallCaution);

            return false;
        }

        var passengers = interior.Passengers;
        var xenos = interior.Xenos;

        if (isXeno && !xenos.Contains(user))
        {
            xenos = new HashSet<EntityUid>(xenos)
            {
                user,
            };
        }
        else if (!isXeno && !passengers.Contains(user))
        {
            passengers = new HashSet<EntityUid>(passengers)
            {
                user,
            };
        }

        var pulledAllowed = HasComp<XenoComponent>(pulledUid)
            ? CanEnterAsXeno(ent, xenos, pulledUid)
            : CanEnterAsPassenger(ent, passengers, pulledUid);

        if (pulledAllowed)
            return true;

        if (popup)
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-enter-pulled-full"), user, user);

        return false;
    }

    private bool EnsureInterior(Entity<VehicleEnterComponent> ent, [NotNullWhen(true)] out VehicleInteriorComponent? interior)
    {
        if (TryComp(ent.Owner, out interior) &&
            interior.MapId != MapId.Nullspace &&
            _map.MapExists(interior.MapId))
        {
            return true;
        }

        interior = null;
        if (_net.IsClient)
            return false;

        interior = EnsureComp<VehicleInteriorComponent>(ent.Owner);

        var deserializeOptions = new DeserializationOptions
        {
            InitializeMaps = true,
        };

        if (!_mapLoader.TryLoadMap(ent.Comp.InteriorPath, out var loadedMap, out _, deserializeOptions))
        {
            Log.Error($"[VehicleEnter] Failed to load interior for {ToPrettyString(ent.Owner)} at {ent.Comp.InteriorPath}");
            return false;
        }

        if (loadedMap is not { } map)
            return false;

        var mapId = map.Comp.MapId;
        var mapUid = map.Owner;

        EntityUid entryParent = map.Owner;
        EntityUid interiorGrid = EntityUid.Invalid;
        var gridEnum = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (gridEnum.MoveNext(out var gridUid, out _, out var gridXform))
        {
            if (gridXform.MapID != mapId)
                continue;

            entryParent = gridUid;
            interiorGrid = gridUid;
            break;
        }

        var entryCoords = new EntityCoordinates(entryParent, Vector2.Zero);

        var foundExit = false;
        var exitQuery = EntityQueryEnumerator<VehicleExitComponent, TransformComponent>();
        while (exitQuery.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapID != mapId)
                continue;

            entryCoords = xform.Coordinates;
            entryParent = xform.ParentUid.IsValid() ? xform.ParentUid : entryParent;
            foundExit = true;
            break;
        }

        if (!foundExit)
            Log.Warning($"[VehicleEnter] No VehicleExitComponent found in interior for {ToPrettyString(ent.Owner)} at {ent.Comp.InteriorPath}, using grid origin as fallback entry coordinates.");

        interior.Map = mapUid;
        interior.MapId = mapId;
        interior.Entry = entryCoords;
        interior.EntryParent = entryParent;
        interior.Grid = interiorGrid;
        interior.Passengers.Clear();
        interior.Xenos.Clear();

        var link = EnsureComp<VehicleInteriorLinkComponent>(mapUid);
        link.Vehicle = ent.Owner;
        Dirty(mapUid, link);

        SpawnVehicleInteriorKey(ent.Owner, mapId);

        return true;
    }

    private bool TryGetInteriorEntryCoordinates(
        Entity<VehicleEnterComponent> ent,
        int entryIndex,
        out EntityCoordinates targetCoords)
    {
        targetCoords = default;

        if (!EnsureInterior(ent, out var interior))
            return false;

        targetCoords = interior.Entry;

        if (entryIndex < 0 || entryIndex >= ent.Comp.EntryPoints.Count)
            return true;

        var entryPoint = ent.Comp.EntryPoints[entryIndex];
        if (entryPoint.InteriorCoords is not { } interiorCoord)
            return true;

        var parent = interior.Grid.IsValid() ? interior.Grid : interior.EntryParent;
        targetCoords = new EntityCoordinates(parent, interiorCoord);
        return true;
    }

    private void OnVehicleEnterShutdown(Entity<VehicleEnterComponent> ent, ref ComponentShutdown args)
    {
        CleanupInterior(ent.Owner);
    }

    private void CleanupInterior(EntityUid vehicle)
    {
        if (!TryComp(vehicle, out VehicleInteriorComponent? interior))
            return;

        // _Duty: перед удалением карты интерьера выносим всех, кто ещё внутри, иначе они удалятся вместе с картой.
        // Делаем до RemComp occupant-компонентов, пока трекинг цел.
        if (_net.IsServer)
            EjectOccupantsBeforeCleanup(vehicle, interior);

        foreach (var passenger in new List<EntityUid>(interior.Passengers))
        {
            if (TryComp(passenger, out VehicleInteriorOccupantComponent? occupant) &&
                occupant.Vehicle == vehicle)
            {
                RemComp<VehicleInteriorOccupantComponent>(passenger);
            }
        }

        foreach (var xeno in new List<EntityUid>(interior.Xenos))
        {
            if (TryComp(xeno, out VehicleInteriorOccupantComponent? occupant) &&
                occupant.Vehicle == vehicle)
            {
                RemComp<VehicleInteriorOccupantComponent>(xeno);
            }
        }

        if (interior.Map.IsValid() &&
            EntityManager.EntityExists(interior.Map) &&
            TryComp(interior.Map, out VehicleInteriorLinkComponent? link) &&
            link.Vehicle == vehicle)
        {
            RemComp<VehicleInteriorLinkComponent>(interior.Map);
        }

        RemComp<VehicleInteriorComponent>(vehicle);

        if (_net.IsClient)
            return;

        if (interior.MapId != MapId.Nullspace && _map.MapExists(interior.MapId))
        {
            _map.DeleteMap(interior.MapId);
        }
        else if (interior.Map.IsValid() && EntityManager.EntityExists(interior.Map))
        {
            Del(interior.Map);
        }
    }

    private void EjectOccupantsBeforeCleanup(EntityUid vehicle, VehicleInteriorComponent interior)
    {
        if (interior.MapId == MapId.Nullspace)
            return;

        var destination = _transform.GetMapCoordinates(vehicle);

        var occupants = new List<EntityUid>(interior.Passengers.Count + interior.Xenos.Count);
        occupants.AddRange(interior.Passengers);
        occupants.AddRange(interior.Xenos);

        foreach (var occupant in occupants)
        {
            if (TerminatingOrDeleted(occupant) || _transform.GetMapId(occupant) != interior.MapId)
                continue;

            if (destination.MapId != MapId.Nullspace)
                HandlePulling(occupant, destination);
            else
                _transform.AttachToGridOrMap(occupant);
        }
    }

    private void OnVehicleExitShutdown(Entity<VehicleExitComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.PendingExit = false;
    }

    private void OnVehicleExitActivate(Entity<VehicleExitComponent> ent, ref ActivateInWorldEvent args)
    {
        if (_net.IsClient)
            return;

        if (args.Handled)
            return;

        args.Handled = TryStartSelfExit(ent, args.User);
    }

    private bool TryStartSelfExit(Entity<VehicleExitComponent> ent, EntityUid user)
    {
        if (ent.Comp.PendingExit)
        {
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-exit-busy"), user, user);
            return false;
        }

        if (!TryComp(ent, out TransformComponent? exitXform) || exitXform.MapID == MapId.Nullspace)
            return false;

        if (!TryGetVehicleFromInterior(ent.Owner, out var vehicle) || vehicle is not { } vehicleUid)
            return false;

        if (!TryComp(vehicleUid, out VehicleEnterComponent? enter))
            return false;

        if (HasComp<GhostComponent>(user))
            return TryExit(ent, user);

        // _Duty-start: заваренный люк изнутри не открыть
        if (_dutyHatch.IsExitBlocked(vehicleUid))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-hatch-welded-shut"), user, user, PopupType.SmallCaution);
            return true;
        }
        // _Duty-end

        ent.Comp.PendingExit = true;

        var doAfter = new DoAfterArgs(EntityManager, user, enter.ExitDoAfter, new VehicleExitDoAfterEvent(), ent.Owner)
        {
            BreakOnMove = true,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
        {
            ent.Comp.PendingExit = false;
            return false;
        }

        return true;
    }

    // _Duty-start: перетаскивание человека (стоящего, пристёгнутого или без сознания) на точку выхода из салона
    private void OnVehicleExitCanDropTarget(Entity<VehicleExitComponent> ent, ref CanDropTargetEvent args)
    {
        if (args.Handled)
            return;

        if (args.Dragged == args.User)
        {
            args.CanDrop = TryGetVehicleFromInterior(ent.Owner, out var selfVehicle) &&
                           selfVehicle is { } sv &&
                           !TerminatingOrDeleted(sv) &&
                           HasComp<VehicleEnterComponent>(sv) &&
                           Transform(ent.Owner).MapID != MapId.Nullspace;
            args.Handled = true;
            return;
        }

        args.CanDrop = CanDragExitTarget(ent, args.User, args.Dragged, popup: false, out _, out _, out _);
        args.Handled = true;
    }

    private void OnVehicleExitDragDropTarget(Entity<VehicleExitComponent> ent, ref DragDropTargetEvent args)
    {
        if (args.Handled || _net.IsClient)
            return;

        if (args.Dragged == args.User)
        {
            args.Handled = TryStartSelfExit(ent, args.User);
            return;
        }

        args.Handled = TryStartDragExit(ent, args.User, args.Dragged);
    }

    private bool TryStartDragExit(Entity<VehicleExitComponent> ent, EntityUid user, EntityUid dragged)
    {
        if (ent.Comp.PendingExit)
        {
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-exit-busy"), user, user);
            return true;
        }

        if (!CanDragExitTarget(ent, user, dragged, popup: true, out var vehicleUid, out var enter, out _))
            return false;

        if (_dutyHatch.IsExitBlocked(vehicleUid))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-hatch-welded-shut"), user, user, PopupType.SmallCaution);
            return true;
        }

        // Проверяем, что выход наружу вообще возможен до запуска длительного действия (люк могли упереть в стену).
        if (!TryResolveExitMapCoordinates(ent, enter, vehicleUid, dragged, out _))
        {
            _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-blocked", ("target", dragged)), user, user, PopupType.SmallCaution);
            return true;
        }

        var delay = enter.DragEnterDoAfter > 0f ? enter.DragEnterDoAfter : enter.ExitDoAfter;
        ent.Comp.PendingExit = true;

        var doAfter = new DoAfterArgs(EntityManager, user, delay, new VehicleDragExitDoAfterEvent(), ent.Owner, target: ent.Owner, used: dragged)
        {
            BreakOnMove = true,
            BreakOnDamage = false,
            NeedHand = false,
            DistanceThreshold = SharedInteractionSystem.InteractionRange,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
        {
            ent.Comp.PendingExit = false;
            return false;
        }

        _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-started", ("target", dragged)), user, user);
        return true;
    }

    private bool CanDragExitTarget(
        Entity<VehicleExitComponent> ent,
        EntityUid user,
        EntityUid dragged,
        bool popup,
        out EntityUid vehicleUid,
        [NotNullWhen(true)] out VehicleEnterComponent? enter,
        [NotNullWhen(true)] out VehicleInteriorComponent? interior)
    {
        vehicleUid = EntityUid.Invalid;
        enter = null;
        interior = null;

        if (!user.Valid || !dragged.Valid || TerminatingOrDeleted(user) || TerminatingOrDeleted(dragged))
            return false;

        if (user == dragged)
            return false;

        if (HasComp<GhostComponent>(user) || HasComp<GhostComponent>(dragged))
            return false;

        if (!HasComp<MobStateComponent>(dragged))
            return false;

        if (!_dutyBlocker.CanInteract(user, ent.Owner) || !_dutyBlocker.CanComplexInteract(user))
            return false;

        if (!TryComp(ent, out TransformComponent? exitXform) || exitXform.MapID == MapId.Nullspace)
            return false;

        if (!TryGetVehicleFromInterior(ent.Owner, out var vehicle) ||
            vehicle is not { } resolvedVehicle ||
            TerminatingOrDeleted(resolvedVehicle))
        {
            return false;
        }

        if (!TryComp(resolvedVehicle, out enter) || !TryComp(resolvedVehicle, out interior))
            return false;

        if (interior.MapId == MapId.Nullspace || exitXform.MapID != interior.MapId)
            return false;

        // Оба должны физически находиться в интерьере ЭТОЙ машины (не в другой технике и не снаружи).
        if (Transform(user).MapID != interior.MapId || Transform(dragged).MapID != interior.MapId)
            return false;

        if (TryComp(user, out VehicleInteriorOccupantComponent? userOcc) && userOcc.Vehicle != resolvedVehicle)
            return false;

        if (TryComp(dragged, out VehicleInteriorOccupantComponent? dragOcc) && dragOcc.Vehicle != resolvedVehicle)
            return false;

        if (!_interaction.InRangeUnobstructed(user, ent.Owner, popup: popup) ||
            !_interaction.InRangeUnobstructed(user, dragged, popup: popup))
        {
            return false;
        }

        // Если вытаскиваемый пристёгнут к креслу — соблюдаем все правила отстёгивания.
        if (TryComp(dragged, out BuckleComponent? buckle) && buckle.Buckled)
        {
            if (!_buckle.CanUnbuckle((dragged, buckle), user, popup))
                return false;
        }

        vehicleUid = resolvedVehicle;
        return true;
    }

    private void OnVehicleExitDragDoAfter(Entity<VehicleExitComponent> ent, ref VehicleDragExitDoAfterEvent args)
    {
        ent.Comp.PendingExit = false;

        if (args.Handled)
            return;

        if (args.Cancelled)
        {
            if (_net.IsServer && args.Used is { } cancelledTarget && Exists(cancelledTarget))
                _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-cancelled", ("target", cancelledTarget)), args.User, args.User, PopupType.SmallCaution);

            return;
        }

        if (args.Used is not { } dragged || _net.IsClient)
            return;

        args.Handled = TryExitDragged(ent, args.User, dragged);
    }

    private bool TryExitDragged(Entity<VehicleExitComponent> ent, EntityUid user, EntityUid dragged)
    {
        if (!CanDragExitTarget(ent, user, dragged, popup: true, out var vehicleUid, out var enter, out _))
        {
            if (Exists(user) && Exists(dragged))
                _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-cancelled", ("target", dragged)), user, user, PopupType.SmallCaution);

            return false;
        }

        if (_dutyHatch.IsExitBlocked(vehicleUid))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-hatch-welded-shut"), user, user, PopupType.SmallCaution);
            return false;
        }

        // Сначала проверяем свободный выход по актуальному положению машины, чтобы не отстёгивать зря.
        if (!TryResolveExitMapCoordinates(ent, enter, vehicleUid, dragged, out var exitMapCoords))
        {
            _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-blocked", ("target", dragged)), user, user, PopupType.SmallCaution);
            return false;
        }

        if (TryComp(dragged, out BuckleComponent? buckle) && buckle.Buckled)
        {
            if (!_buckle.TryUnbuckle((dragged, buckle), user, popup: true))
            {
                _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-unbuckle-failed", ("target", dragged)), user, user, PopupType.SmallCaution);
                return false;
            }
        }

        // Рвём тягу с обеих сторон: вытаскивающий остаётся внутри, межкартовые соединения тяги не выживают.
        StopAllPullsForExit(dragged);

        _transform.SetMapCoordinates(dragged, exitMapCoords);

        if (TryComp(dragged, out EyeComponent? eye) && eye.Target == vehicleUid)
            _eye.SetTarget(dragged, null, eye);

        _viewToggle.DisableViewToggle(dragged, vehicleUid);
        UntrackOccupant(dragged, vehicleUid);

        _popup.PopupEntity(Loc.GetString("duty-vehicle-exit-drag-done", ("target", dragged)), user, user);
        return true;
    }

    private void StopAllPullsForExit(EntityUid exiting)
    {
        if (TryComp(exiting, out PullableComponent? pullable) && pullable.Puller is { } puller)
            _pulling.TryStopPull(exiting, pullable, puller);

        if (TryComp(exiting, out PullerComponent? exitingPuller) &&
            exitingPuller.Pulling is { } pulled &&
            TryComp(pulled, out PullableComponent? pulledPullable))
        {
            _pulling.TryStopPull(pulled, pulledPullable, exiting);
        }
    }
    // _Duty-end

    private bool TryFindEntry(Entity<VehicleEnterComponent> ent, EntityUid user, out int entryIndex)
    {
        entryIndex = -1;

        if (ent.Comp.EntryPoints.Count == 0)
            return true;

        // _Duty: EnterFromAnySide
        var bypassEntry = ent.Comp.EnterFromAnySide || HasComp<GhostComponent>(user) || IsFrameDestroyed(ent.Owner);

        var vehicleXform = Transform(ent.Owner);
        var userXform = Transform(user);

        if (vehicleXform.MapID != userXform.MapID || vehicleXform.MapID == MapId.Nullspace)
            return false;

        var vehiclePos = _transform.GetWorldPosition(vehicleXform);
        var userPos = _transform.GetWorldPosition(userXform);
        var delta = userPos - vehiclePos;
        // _Duty: delta мировая, поэтому и поворот мировой — с LocalRotation точка входа съезжала на повёрнутых гридах
        var localDelta = (-_transform.GetWorldRotation(vehicleXform)).RotateVec(delta);

        if (bypassEntry)
        {
            var closestDistance = float.MaxValue;
            var closestIndex = -1;

            for (var i = 0; i < ent.Comp.EntryPoints.Count; i++)
            {
                var entry = ent.Comp.EntryPoints[i];
                var distance = (localDelta - entry.Offset).LengthSquared();
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closestIndex = i;
                }
            }

            if (closestIndex >= 0)
            {
                entryIndex = closestIndex;
                return true;
            }

            return false;
        }

        for (var i = 0; i < ent.Comp.EntryPoints.Count; i++)
        {
            var entry = ent.Comp.EntryPoints[i];
            if ((localDelta - entry.Offset).Length() <= entry.Radius)
            {
                entryIndex = i;
                return true;
            }
        }

        return false;
    }

    private void OnVehicleEnterDoAfter(Entity<VehicleEnterComponent> ent, ref VehicleEnterDoAfterEvent args)
    {
        if (TryComp(ent.Owner, out VehicleInteriorComponent? interior))
            interior.EntryLocks.Remove(args.EntryIndex);

        if (args.Cancelled || args.Handled)
            return;

        args.Handled = TryEnter(ent, args.User, args.EntryIndex);
    }

    private bool TryExit(Entity<VehicleExitComponent> ent, EntityUid user)
    {
        if (!TryGetVehicleFromInterior(ent.Owner, out var vehicle) || vehicle is not { } vehicleUid)
            return false;

        if (!TryComp(vehicleUid, out VehicleEnterComponent? enter))
            return false;

        if (!TryResolveExitMapCoordinates(ent, enter, vehicleUid, user, out var exitMapCoords))
        {
            _popup.PopupEntity(Loc.GetString("rmc-vehicle-exit-blocked"), user, user, PopupType.SmallCaution);
            return false;
        }

        HandlePulling(user, exitMapCoords);
        UntrackOccupant(user, vehicleUid);
        return true;
    }

    /// <summary>
    /// _Duty: общий расчёт допустимой внешней точки выхода с учётом заблокированной кормы.
    /// </summary>
    private bool TryResolveExitMapCoordinates(
        Entity<VehicleExitComponent> ent,
        VehicleEnterComponent enter,
        EntityUid vehicleUid,
        EntityUid exiting,
        out MapCoordinates exitMapCoords)
    {
        exitMapCoords = default;

        if (!TryGetExitCoordinates(ent, enter, vehicleUid, out var exitCoords, out var primaryMapCoords))
            return false;

        if (HasComp<GhostComponent>(exiting) || !IsExitDestinationBlocked(exitCoords, vehicleUid, exiting))
        {
            exitMapCoords = primaryMapCoords;
            return true;
        }

        // _Duty: если корма упёрлась в стену, вылезаем на любой свободный тайл рядом, а не сидим взаперти
        if ((enter.EnterFromAnySide || IsFrameDestroyed(vehicleUid)) &&
            TryGetDestroyedExitCoordinates(vehicleUid, exiting, out var fallbackMapCoords))
        {
            exitMapCoords = fallbackMapCoords;
            return true;
        }

        return false;
    }

    private bool TryGetExitCoordinates(
        Entity<VehicleExitComponent> ent,
        VehicleEnterComponent enter,
        EntityUid vehicleUid,
        out EntityCoordinates exitCoords,
        out MapCoordinates exitMapCoords)
    {
        Vector2 offset;
        var entryIndex = ent.Comp.EntryIndex;
        if (entryIndex >= 0 && entryIndex < enter.EntryPoints.Count)
            offset = enter.EntryPoints[entryIndex].Offset;
        else
            offset = enter.ExitOffset;

        return TryGetExitCoordinatesForOffset(vehicleUid, offset, out exitCoords, out exitMapCoords);
    }

    private bool TryGetExitCoordinatesForOffset(
        EntityUid vehicleUid,
        Vector2 offset,
        out EntityCoordinates exitCoords,
        out MapCoordinates exitMapCoords)
    {
        exitCoords = default;
        exitMapCoords = default;

        var vehicleXform = Transform(vehicleUid);

        EntityUid? parent = vehicleXform.ParentUid;
        if (parent == null || !parent.Value.IsValid())
            parent = vehicleXform.MapUid;
        if (parent == null || !parent.Value.IsValid())
            return false;

        var rotated = vehicleXform.LocalRotation.RotateVec(offset);
        var position = vehicleXform.LocalPosition + rotated;

        exitCoords = new EntityCoordinates(parent.Value, position);
        exitMapCoords = _transform.ToMapCoordinates(exitCoords);
        return exitMapCoords.MapId != MapId.Nullspace;
    }

    private bool TryGetDestroyedExitCoordinates(EntityUid vehicle, EntityUid user, out MapCoordinates exitMapCoords)
    {
        exitMapCoords = default;

        var vehicleXform = Transform(vehicle);
        if (vehicleXform.GridUid is not { } gridUid ||
            !TryComp(gridUid, out MapGridComponent? grid))
            return false;

        var vehicleBounds = _lookup.GetWorldAABB(vehicle);
        var userBounds = _lookup.GetWorldAABB(user);
        var clearance = MathF.Max(userBounds.Width, userBounds.Height) / 2f;
        var searchBounds = vehicleBounds.Enlarged(grid.TileSize / 2f);
        var blockedBounds = vehicleBounds.Enlarged(clearance);

        foreach (var tile in _map.GetTilesIntersecting(gridUid, grid, searchBounds))
        {
            var candidateCoords = _turf.GetTileCenter(tile);
            var candidateMapCoords = _transform.ToMapCoordinates(candidateCoords);
            if (blockedBounds.Contains(candidateMapCoords.Position) ||
                IsExitDestinationBlocked(candidateCoords, vehicle, user))
            {
                continue;
            }

            exitMapCoords = candidateMapCoords;
            return true;
        }

        return false;
    }

    private bool IsExitDestinationBlocked(EntityCoordinates exitCoords, EntityUid vehicle, EntityUid user)
    {
        ScanTileHardBlockers(exitCoords, vehicle, user, out var mobBlocked, out var structureBlocked);
        return mobBlocked || structureBlocked;
    }

    private void ScanTileHardBlockers(
        EntityCoordinates tileCoords,
        EntityUid vehicle,
        EntityUid user,
        out bool mobBlocked,
        out bool structureBlocked)
    {
        mobBlocked = false;
        structureBlocked = false;

        if (!_turf.TryGetTileRef(tileCoords, out var tileRef))
            return;

        var gridUid = tileRef.Value.GridUid;
        if (!TryComp(gridUid, out MapGridComponent? gridComp))
            return;

        var xformQuery = GetEntityQuery<TransformComponent>();
        var fixtureQuery = GetEntityQuery<FixturesComponent>();
        var gridXform = Transform(gridUid);
        var (gridPos, gridRot, matrix) = _transform.GetWorldPositionRotationMatrix(gridXform, xformQuery);

        var size = gridComp.TileSize;
        var indices = tileRef.Value.GridIndices;
        var localPos = new Vector2(indices.X * size + (size / 2f), indices.Y * size + (size / 2f));
        var worldPos = Vector2.Transform(localPos, matrix);

        var tileAabb = Box2.UnitCentered.Scale(0.95f * size).Translated(localPos);
        var worldBox = new Box2Rotated(Box2.UnitCentered.Scale(0.95f * size).Translated(worldPos), gridRot, worldPos);

        _intersecting.Clear();
        _lookup.GetEntitiesIntersecting(gridUid, worldBox, _intersecting, LookupFlags.Dynamic | LookupFlags.Static);
        foreach (var ent in _intersecting)
        {
            if (ent == vehicle || ent == user)
                continue;

            if (!fixtureQuery.TryGetComponent(ent, out var fixtures))
                continue;

            var entXform = xformQuery.GetComponent(ent);
            var (pos, rot) = _transform.GetWorldPositionRotation(entXform, xformQuery);
            rot -= gridRot;
            pos = (-gridRot).RotateVec(pos - gridPos);

            var fixtureTransform = new Transform(pos, (float) rot.Theta);

            var overlaps = false;
            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (!fixture.Hard)
                    continue;

                if ((fixture.CollisionLayer & (int) CollisionGroup.MobMask) == 0)
                    continue;

                for (var i = 0; i < fixture.Shape.ChildCount; i++)
                {
                    var intersection = fixture.Shape.ComputeAABB(fixtureTransform, i).Intersect(tileAabb);
                    if (intersection.Width * intersection.Height > 0.1f)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (overlaps)
                    break;
            }

            if (!overlaps)
                continue;

            if (HasComp<MobStateComponent>(ent))
                mobBlocked = true;
            else
                structureBlocked = true;
        }
    }

    private void OnVehicleExitDoAfter(Entity<VehicleExitComponent> ent, ref VehicleExitDoAfterEvent args)
    {
        ent.Comp.PendingExit = false;

        if (args.Cancelled || args.Handled)
            return;

        // _Duty-start: люк могли заварить, пока шёл doafter выхода
        if (!HasComp<GhostComponent>(args.User) &&
            TryGetVehicleFromInterior(ent.Owner, out var vehicle) &&
            vehicle is { } vehicleUid &&
            _dutyHatch.IsExitBlocked(vehicleUid))
        {
            if (_net.IsServer)
                _popup.PopupEntity(Loc.GetString("duty-tank-hatch-welded-shut"), args.User, args.User, PopupType.SmallCaution);

            args.Handled = true;
            return;
        }
        // _Duty-end

        args.Handled = TryExit(ent, args.User);
    }

    private void OnOccupantStartup(Entity<VehicleInteriorOccupantComponent> ent, ref ComponentStartup args)
    {
        _meta.AddFlag(ent, MetaDataFlags.ExtraTransformEvents);
    }

    private void OnOccupantRemove(Entity<VehicleInteriorOccupantComponent> ent, ref ComponentRemove args)
    {
        _meta.RemoveFlag(ent, MetaDataFlags.ExtraTransformEvents);

        if (ent.Comp.Vehicle.IsValid())
            UnregisterTrackedOccupant(ent.Comp.Vehicle, ent.Owner, ent.Comp.IsXeno);
    }

    private void OnOccupantMapChanged(Entity<VehicleInteriorOccupantComponent> ent, ref MapUidChangedEvent args)
    {
        if (ent.Comp.Vehicle == EntityUid.Invalid)
            return;

        if (TryComp(ent.Comp.Vehicle, out VehicleInteriorComponent? interior) &&
            args.NewMapId == interior.MapId)
        {
            RegisterTrackedOccupant(ent.Comp.Vehicle, ent.Owner, ent.Comp.IsXeno, interior);
            return;
        }

        RemCompDeferred<VehicleInteriorOccupantComponent>(ent.Owner);
    }

    private void OnOccupantMetaFlagRemoveAttempt(Entity<VehicleInteriorOccupantComponent> ent, ref MetaFlagRemoveAttemptEvent args)
    {
        if ((args.ToRemove & MetaDataFlags.ExtraTransformEvents) != 0 &&
            ent.Comp.LifeStage <= ComponentLifeStage.Running)
        {
            args.ToRemove &= ~MetaDataFlags.ExtraTransformEvents;
        }
    }

    private void TransferOccupant(EntityUid oldUser, EntityUid newUser)
    {
        if (!TryComp(oldUser, out VehicleInteriorOccupantComponent? occupant) ||
            !occupant.Vehicle.IsValid() ||
            !TryComp(occupant.Vehicle, out VehicleInteriorComponent? interior) ||
            _transform.GetMapId(newUser) != interior.MapId)
        {
            return;
        }

        TrackOccupant(newUser, occupant.Vehicle, HasComp<XenoComponent>(newUser));
    }

    private void TrackOccupant(EntityUid user, EntityUid vehicle, bool isXeno)
    {
        var occupant = EnsureComp<VehicleInteriorOccupantComponent>(user);
        if (occupant.Vehicle.IsValid() &&
            occupant.Vehicle != vehicle)
        {
            UnregisterTrackedOccupant(occupant.Vehicle, user, occupant.IsXeno);
        }

        occupant.Vehicle = vehicle;
        occupant.IsXeno = isXeno;
        Dirty(user, occupant);
        RegisterTrackedOccupant(vehicle, user, isXeno);
    }

    private void UntrackOccupant(EntityUid user, EntityUid vehicle)
    {
        if (!TryComp(user, out VehicleInteriorOccupantComponent? occupant) ||
            occupant.Vehicle != vehicle)
        {
            UnregisterTrackedOccupant(vehicle, user, HasComp<XenoComponent>(user));
            return;
        }

        RemComp<VehicleInteriorOccupantComponent>(user);
    }

    private void RegisterTrackedOccupant(
        EntityUid vehicle,
        EntityUid user,
        bool isXeno,
        VehicleInteriorComponent? interior = null)
    {
        if (!Resolve(vehicle, ref interior, logMissing: false))
            return;

        if (isXeno)
        {
            interior.Passengers.Remove(user);
            interior.Xenos.Add(user);
        }
        else
        {
            interior.Xenos.Remove(user);
            interior.Passengers.Add(user);
        }
    }

    private void UnregisterTrackedOccupant(EntityUid vehicle, EntityUid user, bool isXeno)
    {
        if (!TryComp(vehicle, out VehicleInteriorComponent? interior))
            return;

        if (isXeno)
            interior.Xenos.Remove(user);
        else
            interior.Passengers.Remove(user);
    }

    private void PruneTrackedOccupants(EntityUid vehicle, VehicleInteriorComponent interior)
    {
        foreach (var passenger in new List<EntityUid>(interior.Passengers))
        {
            if (TryComp(passenger, out VehicleInteriorOccupantComponent? occupant) &&
                occupant.Vehicle == vehicle &&
                !occupant.IsXeno &&
                _transform.GetMapId(passenger) == interior.MapId)
            {
                continue;
            }

            interior.Passengers.Remove(passenger);
        }

        foreach (var xeno in new List<EntityUid>(interior.Xenos))
        {
            if (TryComp(xeno, out VehicleInteriorOccupantComponent? occupant) &&
                occupant.Vehicle == vehicle &&
                occupant.IsXeno &&
                _transform.GetMapId(xeno) == interior.MapId)
            {
                continue;
            }

            interior.Xenos.Remove(xeno);
        }
    }

    private int CountLivingOccupants(HashSet<EntityUid> occupants)
    {
        var count = 0;
        foreach (var occupant in occupants)
        {
            if (!_mobState.IsDead(occupant))
                count++;
        }

        return count;
    }

    private bool CanEnterAsXeno(Entity<VehicleEnterComponent> ent, HashSet<EntityUid> xenos, EntityUid user)
    {
        return ent.Comp.MaxXenos <= 0 ||
               xenos.Contains(user) ||
               CountLivingOccupants(xenos) < ent.Comp.MaxXenos;
    }

    private bool CanEnterAsPassenger(Entity<VehicleEnterComponent> ent, HashSet<EntityUid> passengers, EntityUid user)
    {
        var passengerCount = CountLivingOccupants(passengers);
        if (passengerCount >= ent.Comp.MaxPassengers)
            return false;

        if (ent.Comp.ReservedPassengerPools.Count == 0)
            return true;

        TryGetJobId(user, out var userJob);

        var reservedForOtherJobs = 0;
        foreach (var pool in ent.Comp.ReservedPassengerPools)
        {
            if (userJob is { } job && pool.EligibleJobs.Contains(job))
                continue;

            reservedForOtherJobs += GetUnfilledReservedPoolSlots(pool, passengers);
        }

        return passengerCount < ent.Comp.MaxPassengers - reservedForOtherJobs;
    }

    private int GetUnfilledReservedPoolSlots(VehicleReservedPassengerPool pool, HashSet<EntityUid> passengers)
    {
        var occupied = 0;
        foreach (var passenger in passengers)
        {
            if (_mobState.IsDead(passenger) ||
                !TryGetJobId(passenger, out var jobId) ||
                !pool.EligibleJobs.Contains(jobId))
            {
                continue;
            }

            occupied++;
        }

        return Math.Max(0, pool.Slots - occupied);
    }

    private bool TryGetJobId(EntityUid entity, out ProtoId<JobPrototype> jobId)
    {
        jobId = default;

        if (!_mind.TryGetMind(entity, out var mindId, out _) ||
            !_job.MindTryGetJobId(mindId, out var job) ||
            job is not { } resolvedJob)
        {
            return false;
        }

        jobId = resolvedJob;
        return true;
    }

    private void SpawnVehicleInteriorKey(EntityUid vehicle, MapId mapId)
    {
        var keyId = _vehicleLock.EnsureVehicleKeyId(vehicle);
        var seatQuery = EntityQueryEnumerator<VehicleDriverSeatComponent, TransformComponent>();
        while (seatQuery.MoveNext(out var seatUid, out _, out var seatXform))
        {
            if (seatXform.MapID != mapId)
                continue;

            var key = SpawnAttachedTo(VehicleKey, seatXform.Coordinates);
            if (TryComp(key, out VehicleKeyComponent? keyComp))
                _vehicleLock.BindKey((key, keyComp), keyId, vehicle);

            return;
        }
    }

    private void OnDriverSeatStrapAttempt(Entity<VehicleDriverSeatComponent> ent, ref StrapAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (_skills.HasSkills(args.Buckle.Owner, ent.Comp.Skills))
            return;

        if (args.Popup)
            _popup.PopupEntity(Loc.GetString("rmc-skills-cant-operate", ("target", ent)), args.Buckle, args.User);

        args.Cancelled = true;
    }

    private void OnDriverSeatStrapped(Entity<VehicleDriverSeatComponent> ent, ref StrappedEvent args)
    {
        if (_net.IsClient)
            return;

        if (!TryGetVehicleFromInterior(ent.Owner, out var vehicle) ||
            !TryComp(vehicle, out VehicleComponent? vehicleComp))
        {
            return;
        }

        // TrySetOperator сам добавляет VehicleOperatorComponent; при отказе (чужой водитель, нет прав) ничего не меняем
        if (!_vehicles.TrySetOperator((vehicle.Value, vehicleComp), args.Buckle.Owner))
            return;

        _vehicleLock.SetFactionFromOccupant(vehicle.Value, args.Buckle.Owner);
        // _Duty: замок не выдаём — танк самодельный, ездит кто угодно (прототипа ActionVehicleLock у нас нет)
    }

    private void OnDriverSeatUnstrapped(Entity<VehicleDriverSeatComponent> ent, ref UnstrappedEvent args)
    {
        if (_net.IsClient)
            return;

        if (!TryGetVehicleFromInterior(ent.Owner, out var vehicle) ||
            !TryComp(vehicle, out VehicleComponent? vehicleComp))
        {
            return;
        }

        _vehicleLock.DisableLockAction(args.Buckle.Owner, vehicle.Value);

        if (vehicleComp.Operator != args.Buckle.Owner)
            return;

        _vehicles.TryRemoveOperator((vehicle.Value, vehicleComp));

        if (!IsOperatingOtherVehicle(args.Buckle.Owner))
        {
            RemCompDeferred<VehicleOperatorComponent>(args.Buckle.Owner);
        }
    }

    private void OnVehicleOperatorEntered(Entity<VehicleOperatorComponent> ent, ref OnVehicleEnteredEvent args)
    {
        if (_net.IsClient)
            return;

        if (!HasComp<VehicleEnterComponent>(args.Vehicle.Owner))
            return;

        _eye.SetTarget(ent.Owner, args.Vehicle.Owner);
        _viewToggle.EnableViewToggle(ent.Owner, args.Vehicle.Owner, args.Vehicle.Owner, insideTarget: null, isOutside: true);
    }

    private void OnVehicleOperatorExited(Entity<VehicleOperatorComponent> ent, ref OnVehicleExitedEvent args)
    {
        if (_net.IsClient)
            return;

        if (!TryComp(ent, out EyeComponent? eye))
            return;

        _viewToggle.DisableViewToggle(ent.Owner, args.Vehicle.Owner);

        if (eye.Target != args.Vehicle.Owner)
            return;

        _eye.SetTarget(ent.Owner, null, eye);
    }

    private bool IsOperatingOtherVehicle(EntityUid entity)
    {
        if (!TryComp<BuckleComponent>(entity, out var buckle))
            return false;

        if (buckle.BuckledTo == null)
            return false;

        return HasComp<VehicleDriverSeatComponent>(buckle.BuckledTo);
    }

    private void OnFrameVehicleCanRun(Entity<HardpointIntegrityComponent> ent, ref VehicleCanRunEvent args)
    {
        if (!args.CanRun || ent.Comp.Integrity > 0f)
            return;

        args.CanRun = false;
    }

    private bool IsEntryBlockedByLock(EntityUid vehicle, EntityUid user)
    {
        if (HasComp<GhostComponent>(user))
            return false;

        // _Duty: люк танка заперт или заварен изнутри — входа нет
        if (_dutyHatch.IsEntryBlocked(vehicle))
            return true;

        return !_vehicleLock.CanPassLock(vehicle, user);
    }

    private bool CanBypassLockWithDestroyedFrame(EntityUid vehicle, EntityUid user)
    {
        if (!HasComp<XenoComponent>(user))
            return false;

        return IsFrameDestroyed(vehicle);
    }

    private bool IsFrameDestroyed(EntityUid vehicle)
    {
        if (!TryComp(vehicle, out HardpointIntegrityComponent? frameIntegrity))
            return false;

        return frameIntegrity.BypassEntryOnZero && frameIntegrity.Integrity <= 0f;
    }

    public void DoInteriorCrashEffect(EntityUid vehicle, float speed, float maxSpeed)
    {
        if (_net.IsClient)
            return;

        if (maxSpeed <= 0f)
            return;

        var ratio = MathF.Abs(speed) / maxSpeed;
        if (ratio < CrashMinSpeedFraction)
            return;

        PlayCrashSound(vehicle);

        if (!TryComp(vehicle, out VehicleInteriorComponent? interior))
            return;

        var shakeStrength = Math.Clamp((int) MathF.Ceiling(ratio * 3f), 1, 3);
        var flingDistance = shakeStrength * 2;
        if (flingDistance <= 0)
            return;

        var offset = new Vector2(speed >= 0f ? flingDistance : -flingDistance, 0f);

        var occupants = new List<EntityUid>(interior.Passengers.Count + interior.Xenos.Count);
        occupants.AddRange(interior.Passengers);
        occupants.AddRange(interior.Xenos);

        foreach (var occupant in occupants)
        {
            if (TerminatingOrDeleted(occupant))
                continue;

            ShakeCamera(occupant, shakeStrength);

            var buckled = TryComp(occupant, out BuckleComponent? buckle) && buckle.BuckledTo != null;
            if (buckled)
                continue;

            _stun.TryUpdateParalyzeDuration(occupant, TimeSpan.FromSeconds(1));
            _stun.TryKnockdown(occupant, TimeSpan.FromSeconds(2), true);

            var target = Transform(occupant).Coordinates.Offset(offset);
            _throwing.TryThrow(occupant, target, CrashThrowSpeed, user: null, pushbackRatio: 0f, compensateFriction: false);
        }
    }

    private void PlayCrashSound(EntityUid vehicle)
    {
        if (!TryComp(vehicle, out VehicleSoundComponent? sound) || sound.CrashSound == null)
            return;

        var now = _timing.CurTime;
        if (sound.NextCrashSound > now)
            return;

        _audio.PlayPvs(sound.CrashSound, vehicle);
        sound.NextCrashSound = now + TimeSpan.FromSeconds(sound.CrashSoundCooldown);
        Dirty(vehicle, sound);
    }

    public bool TryGetVehicleFromInterior(EntityUid interiorEntity, out EntityUid? vehicle)
    {
        vehicle = null;
        var mapId = _transform.GetMapId(interiorEntity);
        if (mapId == MapId.Nullspace || !_map.MapExists(mapId))
            return false;

        var mapUid = _map.GetMapOrInvalid(mapId);
        if (!TryComp(mapUid, out VehicleInteriorLinkComponent? link) ||
            Deleted(link.Vehicle))
        {
            return false;
        }

        vehicle = link.Vehicle;
        return true;
    }

    public bool TryResolveControlledVehicle(EntityUid user, out EntityUid vehicle)
    {
        vehicle = EntityUid.Invalid;

        if (TryComp<VehicleOperatorComponent>(user, out var op) &&
            op.Vehicle is { } operatedVehicle &&
            EntityManager.EntityExists(operatedVehicle))
        {
            vehicle = operatedVehicle;
            return true;
        }

        if (!TryGetVehicleFromInterior(user, out var interiorVehicle) ||
            interiorVehicle is not { } interiorVehicleUid ||
            !EntityManager.EntityExists(interiorVehicleUid))
        {
            return false;
        }

        vehicle = interiorVehicleUid;
        return true;
    }

    public bool TryGetInteriorMapId(EntityUid vehicle, out MapId mapId)
    {
        mapId = MapId.Nullspace;
        if (!TryComp(vehicle, out VehicleInteriorComponent? interior))
            return false;

        mapId = interior.MapId;
        return mapId != MapId.Nullspace;
    }

    public bool TryFindEntryPoint(EntityUid vehicle, EntityUid user, out int entryIndex)
    {
        entryIndex = -1;

        if (!TryComp(vehicle, out VehicleEnterComponent? enter))
            return false;

        return TryFindEntry((vehicle, enter), user, out entryIndex);
    }

    public bool TryGetInteriorEntryCoordinates(EntityUid vehicle, int entryIndex, out EntityCoordinates targetCoords)
    {
        targetCoords = default;

        if (!TryComp(vehicle, out VehicleEnterComponent? enter))
            return false;

        return TryGetInteriorEntryCoordinates((vehicle, enter), entryIndex, out targetCoords);
    }

    public bool TryGetInteriorPeekTarget(EntityUid vehicle, int entryIndex, out EntityUid target)
    {
        target = EntityUid.Invalid;

        if (_net.IsClient ||
            !TryComp(vehicle, out VehicleEnterComponent? _) ||
            !TryComp(vehicle, out VehicleInteriorComponent? interior) ||
            interior.MapId == MapId.Nullspace ||
            !_map.MapExists(interior.MapId))
        {
            return false;
        }

        var exitQuery = EntityQueryEnumerator<VehicleExitComponent, TransformComponent>();
        while (exitQuery.MoveNext(out var exitUid, out var exit, out var exitXform))
        {
            if (exitXform.MapID != interior.MapId)
                continue;

            if (exit.EntryIndex != entryIndex)
                continue;

            target = exitUid;
            return true;
        }

        if (interior.EntryParent.IsValid())
        {
            var fallbackExitQuery = EntityQueryEnumerator<VehicleExitComponent, TransformComponent>();
            while (fallbackExitQuery.MoveNext(out var exitUid, out _, out var exitXform))
            {
                if (exitXform.MapID != interior.MapId)
                    continue;

                if (exitXform.ParentUid != interior.EntryParent)
                    continue;

                target = exitUid;
                return true;
            }
        }

        if (interior.Grid.IsValid())
        {
            target = interior.Grid;
            return true;
        }

        target = interior.Map;
        return target.IsValid();
    }
}
