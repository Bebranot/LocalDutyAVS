// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Duty.Artillery;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Content.Shared.Chemistry.Components;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Smoking;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Utility;

namespace Content.Server._Duty.Artillery;

/// <summary>
/// Серверная авторитетная логика полевого миномёта:
/// развёртывание, сворачивание, заряжание/разряжание, наведение (отдельно от выстрела),
/// проверка защищённых зон до выстрела и перед детонацией, полёт и эффекты поражения.
/// </summary>
public sealed class DutyMortarSystem : SharedDutyMortarSystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCameraRecoilSystem _cameraRecoil = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private FixtureSystem _fixture = default!;
    [Dependency] private GunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedPointLightSystem _pointLight = default!;
    [Dependency] private IPrototypeManager _protoMan = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SmokeSystem _smoke = default!;
    [Dependency] private UserInterfaceSystem _serverUi = default!;

    private ISawmill _sawmill = default!;
    private TimeSpan _nextUiRefresh;
    private static readonly TimeSpan UiRefreshInterval = TimeSpan.FromSeconds(0.5);

    public override void Initialize()
    {
        base.Initialize();

        _sawmill = _logManager.GetSawmill("duty.artillery");

        SubscribeLocalEvent<DutyMortarComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DutyMortarComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarDeployDoAfterEvent>(OnDeployDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarPackDoAfterEvent>(OnPackDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarLoadDoAfterEvent>(OnLoadDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarUnloadDoAfterEvent>(OnUnloadDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarTargetDoAfterEvent>(OnTargetDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarDialDoAfterEvent>(OnDialDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, DutyMortarLinkDesignatorDoAfterEvent>(OnLinkDesignatorDoAfter);
        SubscribeLocalEvent<DutyMortarComponent, EntRemovedFromContainerMessage>(OnShellRemoved);
        SubscribeLocalEvent<DutyMortarComponent, EntInsertedIntoContainerMessage>(OnShellInserted);

        Subs.BuiEvents<DutyMortarComponent>(DutyMortarUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<DutyMortarSetTargetMessage>(OnSetTargetMessage);
            subs.Event<DutyMortarSetDialMessage>(OnSetDialMessage);
            subs.Event<DutyMortarFireMessage>(OnFireMessage);
            subs.Event<DutyMortarToggleLaserModeMessage>(OnToggleLaserModeMessage);
            subs.Event<DutyMortarPullDesignatorTargetMessage>(OnPullDesignatorTargetMessage);
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = Timing.CurTime;

        UpdateActiveShells(curTime);

        if (curTime >= _nextUiRefresh)
        {
            _nextUiRefresh = curTime + UiRefreshInterval;
            RefreshOpenMortarUis();
        }
    }

    private void OnMapInit(Entity<DutyMortarComponent> mortar, ref MapInitEvent args)
    {
        Container.EnsureContainer<ContainerSlot>(mortar, mortar.Comp.ContainerId);

        if (mortar.Comp.Deployed)
        {
            ApplyDeployedPhysics(mortar, true);
        }

        UpdateVisuals(mortar);
    }

    private void OnShutdown(Entity<DutyMortarComponent> mortar, ref ComponentShutdown args)
    {
        if (mortar.Comp.LinkedDesignator is { } designator &&
            TryComp<DutyRangefinderComponent>(designator, out var rf) &&
            rf.LinkedMortar == mortar.Owner)
        {
            rf.LinkedMortar = null;
            Dirty(designator, rf);
        }
    }

    private void OnShellInserted(Entity<DutyMortarComponent> mortar, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != mortar.Comp.ContainerId)
            return;

        mortar.Comp.LoadedShell = args.Entity;
        Dirty(mortar);
        UpdateVisuals(mortar);
        SendUiState(mortar);
    }

    private void OnShellRemoved(Entity<DutyMortarComponent> mortar, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != mortar.Comp.ContainerId)
            return;

        if (mortar.Comp.LoadedShell == args.Entity)
        {
            mortar.Comp.LoadedShell = null;
            Dirty(mortar);
        }

        UpdateVisuals(mortar);
        SendUiState(mortar);
    }

    // ── Запросы от Shared (глаголы / взаимодействия) ──────────────────────────

    protected override void TryRequestDeploy(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!CanDeployCheck(mortar, user))
            return;

        var args = new DoAfterArgs(EntityManager, user, mortar.Comp.DeployDoAfter, new DutyMortarDeployDoAfterEvent(), mortar, mortar)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(args))
            Popup.PopupEntity(Loc.GetString("duty-mortar-deploying"), mortar, user);
    }

    protected override void TryRequestPack(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!CanPackCheck(mortar, user))
            return;

        var args = new DoAfterArgs(EntityManager, user, mortar.Comp.PackDoAfter, new DutyMortarPackDoAfterEvent(), mortar, mortar)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(args))
            Popup.PopupEntity(Loc.GetString("duty-mortar-packing"), mortar, user);
    }

    protected override void TryRequestLoadShell(Entity<DutyMortarComponent> mortar, EntityUid shell, EntityUid user)
    {
        if (!CanLoadCheck(mortar, shell, user, out var loadDelay))
            return;

        var args = new DoAfterArgs(EntityManager, user, loadDelay, new DutyMortarLoadDoAfterEvent(), mortar, mortar, shell)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(args))
            Popup.PopupEntity(Loc.GetString("duty-mortar-loading"), mortar, user);
    }

    protected override void TryRequestUnloadShell(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!CanUnloadCheck(mortar, user))
            return;

        var args = new DoAfterArgs(EntityManager, user, mortar.Comp.UnloadDoAfter, new DutyMortarUnloadDoAfterEvent(), mortar, mortar)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(args))
            Popup.PopupEntity(Loc.GetString("duty-mortar-unloading"), mortar, user);
    }

    protected override void TryRequestLinkDesignator(Entity<DutyMortarComponent> mortar, EntityUid designator, EntityUid user)
    {
        if (!mortar.Comp.Deployed)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-not-deployed"), mortar, user, PopupType.SmallCaution);
            return;
        }

        if (!TryComp<DutyRangefinderComponent>(designator, out _))
            return;

        if (!CanOperateCheck(mortar, user))
            return;

        var args = new DoAfterArgs(EntityManager, user, mortar.Comp.LinkDesignatorDoAfter, new DutyMortarLinkDesignatorDoAfterEvent(), mortar, mortar, designator)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(args))
            Popup.PopupEntity(Loc.GetString("duty-mortar-linking"), mortar, user);
    }

    protected override void TryRequestOpenUi(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!mortar.Comp.Deployed)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-not-deployed"), mortar, user, PopupType.SmallCaution);
            return;
        }

        if (!CanOperateCheck(mortar, user))
            return;

        _serverUi.OpenUi(mortar.Owner, DutyMortarUiKey.Key, user);
        SendUiState(mortar);
    }

    protected override void TryRequestFire(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        TryFireMortar(mortar, user);
    }

    // ── Проверки условий ──────────────────────────────────────────────────────

    private bool CanOperateCheck(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!Exists(user) || !ActionBlocker.CanInteract(user, mortar))
            return false;

        if (!_interaction.InRangeUnobstructed(user, mortar.Owner, mortar.Comp.MaxOperateRange))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-too-far-to-operate"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        return true;
    }

    private bool CanDeployCheck(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (mortar.Comp.Deployed)
            return false;

        if (!ActionBlocker.CanInteract(user, mortar))
            return false;

        var placeCoords = Transform(user).Coordinates.SnapToGrid(EntityManager);
        var mapCoords = TransformSys.ToMapCoordinates(placeCoords);

        if (mapCoords.MapId == MapId.Nullspace)
            return false;

        if (!Zones.IsValidGroundTile(mapCoords))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-deploy-bad-tile"), user, user, PopupType.SmallCaution);
            return false;
        }

        if (Zones.IsPositionRooved(mapCoords))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-deploy-rooved"), user, user, PopupType.SmallCaution);
            return false;
        }

        // Проверяем, нет ли на клетке твёрдого препятствия (стены/другого миномёта).
        var rayOrigin = TransformSys.GetMapCoordinates(user);
        var delta = mapCoords.Position - rayOrigin.Position;
        if (delta.Length() > 0.1f)
        {
            var ray = new CollisionRay(rayOrigin.Position, delta.Normalized(), (int) CollisionGroup.Impassable);
            foreach (var hit in _physics.IntersectRay(mapCoords.MapId, ray, delta.Length(), user, returnOnFirstHit: true))
            {
                if (hit.HitEntity != mortar.Owner)
                {
                    Popup.PopupEntity(Loc.GetString("duty-mortar-deploy-blocked"), user, user, PopupType.SmallCaution);
                    return false;
                }
            }
        }

        return true;
    }

    private bool CanPackCheck(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!mortar.Comp.Deployed)
            return false;

        if (!CanOperateCheck(mortar, user))
            return false;

        if (mortar.Comp.IsFiring)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-busy-firing"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        if (GetLoadedShell(mortar) != null)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-pack-loaded"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        return true;
    }

    private bool CanLoadCheck(Entity<DutyMortarComponent> mortar, EntityUid shell, EntityUid user, out TimeSpan loadDelay)
    {
        loadDelay = mortar.Comp.LoadDoAfter;

        if (!mortar.Comp.Deployed)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-not-deployed"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        if (!CanOperateCheck(mortar, user))
            return false;

        if (mortar.Comp.IsFiring)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-busy-firing"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        if (GetLoadedShell(mortar) != null)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-already-loaded"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        if (!TryComp<DutyMortarShellComponent>(shell, out var shellComp) || !IsShellCompatible(mortar.Comp, shell))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-incompatible-shell"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        loadDelay = shellComp.LoadDelay > TimeSpan.Zero ? shellComp.LoadDelay : mortar.Comp.LoadDoAfter;
        return true;
    }

    private bool CanUnloadCheck(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!mortar.Comp.Deployed)
            return false;

        if (!CanOperateCheck(mortar, user))
            return false;

        if (mortar.Comp.IsFiring)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-busy-firing"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        if (GetLoadedShell(mortar) == null)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-not-loaded"), mortar, user, PopupType.SmallCaution);
            return false;
        }

        return true;
    }

    // ── Обработчики DoAfter ───────────────────────────────────────────────────

    private void OnDeployDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarDeployDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (!CanDeployCheck(mortar, args.User))
            return;

        var user = args.User;
        var placeCoords = Transform(user).Coordinates.SnapToGrid(EntityManager);
        var currentProto = MetaData(mortar).EntityPrototype?.ID;

        EntityUid deployedUid;
        if (mortar.Comp.MortarPrototype is { } mortarProto &&
            !string.IsNullOrEmpty(mortarProto.Id) &&
            mortarProto.Id != currentProto &&
            _protoMan.HasIndex(mortarProto))
        {
            deployedUid = Spawn(mortarProto, placeCoords);
            if (TryComp<DutyMortarComponent>(deployedUid, out var newComp))
            {
                newComp.Deployed = true;
                newComp.TargetX = mortar.Comp.TargetX;
                newComp.TargetY = mortar.Comp.TargetY;
                newComp.DialX = mortar.Comp.DialX;
                newComp.DialY = mortar.Comp.DialY;
                Dirty(deployedUid, newComp);
                Container.EnsureContainer<ContainerSlot>(deployedUid, newComp.ContainerId);
                ApplyDeployedPhysics((deployedUid, newComp), true);
                UpdateVisuals((deployedUid, newComp));
            }

            QueueDel(mortar);
        }
        else
        {
            deployedUid = mortar.Owner;
            if (Container.TryGetOuterContainer(mortar.Owner, Transform(mortar.Owner), out var outer))
                Container.Remove(mortar.Owner, outer);

            TransformSys.SetCoordinates(mortar, placeCoords);
            mortar.Comp.Deployed = true;
            Dirty(mortar);
            ApplyDeployedPhysics(mortar, true);
            UpdateVisuals(mortar);
        }

        if (TryComp<DutyMortarComponent>(deployedUid, out var deployedComp))
        {
            _audio.PlayPvs(deployedComp.DeploySound, deployedUid);
            EnsureMapDefaultsAt(deployedUid);
        }

        Popup.PopupEntity(Loc.GetString("duty-mortar-deployed"), deployedUid, user);
    }

    private void OnPackDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarPackDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (!CanPackCheck(mortar, args.User))
            return;

        var user = args.User;
        _serverUi.CloseUi(mortar.Owner, DutyMortarUiKey.Key);

        var dropCoords = Transform(mortar).Coordinates;
        var currentProto = MetaData(mortar).EntityPrototype?.ID;
        var packSound = mortar.Comp.PackSound;

        if (mortar.Comp.KitPrototype is { } kitProto &&
            !string.IsNullOrEmpty(kitProto.Id) &&
            kitProto.Id != currentProto &&
            _protoMan.HasIndex(kitProto))
        {
            var kit = Spawn(kitProto, dropCoords);
            _audio.PlayPvs(packSound, kit);
            _hands.PickupOrDrop(user, kit);
            QueueDel(mortar);
        }
        else
        {
            mortar.Comp.Deployed = false;
            mortar.Comp.LaserTargetingMode = false;
            Dirty(mortar);
            ApplyDeployedPhysics(mortar, false);
            UpdateVisuals(mortar);
            _audio.PlayPvs(packSound, mortar);
            _hands.PickupOrDrop(user, mortar);
        }

        Popup.PopupEntity(Loc.GetString("duty-mortar-packed"), user, user);
    }

    private void OnLoadDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarLoadDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } shell || !Exists(shell))
            return;

        args.Handled = true;
        if (!CanLoadCheck(mortar, shell, args.User, out _))
            return;

        var container = Container.EnsureContainer<ContainerSlot>(mortar, mortar.Comp.ContainerId);
        if (!Container.Insert(shell, container))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-already-loaded"), mortar, args.User, PopupType.SmallCaution);
            return;
        }

        mortar.Comp.LoadedShell = shell;
        Dirty(mortar);
        _audio.PlayPvs(mortar.Comp.LoadSound, mortar);
        Popup.PopupEntity(Loc.GetString("duty-mortar-loaded", ("shell", shell)), mortar, args.User);
        UpdateVisuals(mortar);
        SendUiState(mortar);
    }

    private void OnUnloadDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarUnloadDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (!CanUnloadCheck(mortar, args.User))
            return;

        var loaded = GetLoadedShell(mortar);
        if (loaded == null)
            return;

        if (!Container.TryGetContainer(mortar, mortar.Comp.ContainerId, out var container) ||
            !Container.Remove(loaded.Value, container))
            return;

        mortar.Comp.LoadedShell = null;
        Dirty(mortar);
        _hands.PickupOrDrop(args.User, loaded.Value);
        _audio.PlayPvs(mortar.Comp.UnloadSound, mortar);
        Popup.PopupEntity(Loc.GetString("duty-mortar-unloaded", ("shell", loaded.Value)), mortar, args.User);
        UpdateVisuals(mortar);
        SendUiState(mortar);
    }

    private void OnTargetDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarTargetDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.User))
            return;

        var maxT = Math.Max(1, mortar.Comp.MaxTarget);
        mortar.Comp.TargetX = Math.Clamp(args.X, -maxT, maxT);
        mortar.Comp.TargetY = Math.Clamp(args.Y, -maxT, maxT);
        mortar.Comp.LaserTargetingMode = false;
        Dirty(mortar);

        _audio.PlayPvs(mortar.Comp.TargetSound, mortar);
        Popup.PopupEntity(Loc.GetString("duty-mortar-target-set", ("x", mortar.Comp.TargetX), ("y", mortar.Comp.TargetY)), mortar, args.User);
        SendUiState(mortar);
    }

    private void OnDialDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarDialDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.User))
            return;

        var maxD = Math.Max(0, mortar.Comp.MaxDial);
        mortar.Comp.DialX = Math.Clamp(args.X, -maxD, maxD);
        mortar.Comp.DialY = Math.Clamp(args.Y, -maxD, maxD);
        Dirty(mortar);

        _audio.PlayPvs(mortar.Comp.DialSound, mortar);
        Popup.PopupEntity(Loc.GetString("duty-mortar-dial-set", ("x", mortar.Comp.DialX), ("y", mortar.Comp.DialY)), mortar, args.User);
        SendUiState(mortar);
    }

    private void OnLinkDesignatorDoAfter(Entity<DutyMortarComponent> mortar, ref DutyMortarLinkDesignatorDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } designator || !Exists(designator))
            return;

        args.Handled = true;
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.User))
            return;

        if (!TryComp<DutyRangefinderComponent>(designator, out var rf))
            return;

        if (mortar.Comp.LinkedDesignator is { } prev &&
            prev != designator &&
            TryComp<DutyRangefinderComponent>(prev, out var prevRf) &&
            prevRf.LinkedMortar == mortar.Owner)
        {
            prevRf.LinkedMortar = null;
            Dirty(prev, prevRf);
        }

        mortar.Comp.LinkedDesignator = designator;
        rf.LinkedMortar = mortar.Owner;
        Dirty(mortar);
        Dirty(designator, rf);

        _audio.PlayPvs(mortar.Comp.TargetSound, mortar);
        Popup.PopupEntity(Loc.GetString("duty-mortar-linked"), mortar, args.User);
        SendUiState(mortar);
    }

    // ── BUI-сообщения ─────────────────────────────────────────────────────────

    private void OnUiOpened(Entity<DutyMortarComponent> mortar, ref BoundUIOpenedEvent args)
    {
        if (!mortar.Comp.Deployed)
        {
            _serverUi.CloseUi(mortar.Owner, DutyMortarUiKey.Key, args.Actor);
            return;
        }

        EnsureMapDefaultsAt(mortar);
        SendUiState(mortar);
    }

    private void OnSetTargetMessage(Entity<DutyMortarComponent> mortar, ref DutyMortarSetTargetMessage args)
    {
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.Actor))
            return;

        if (mortar.Comp.IsFiring)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-busy-firing"), mortar, args.Actor, PopupType.SmallCaution);
            return;
        }

        var maxT = Math.Max(1, mortar.Comp.MaxTarget);
        var x = Math.Clamp(args.X, -maxT, maxT);
        var y = Math.Clamp(args.Y, -maxT, maxT);

        var doAfterArgs = new DoAfterArgs(EntityManager, args.Actor, mortar.Comp.TargetDoAfter, new DutyMortarTargetDoAfterEvent(x, y), mortar, mortar)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(doAfterArgs))
            Popup.PopupEntity(Loc.GetString("duty-mortar-setting-target"), mortar, args.Actor);
    }

    private void OnSetDialMessage(Entity<DutyMortarComponent> mortar, ref DutyMortarSetDialMessage args)
    {
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.Actor))
            return;

        if (mortar.Comp.IsFiring)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-busy-firing"), mortar, args.Actor, PopupType.SmallCaution);
            return;
        }

        var maxD = Math.Max(0, mortar.Comp.MaxDial);
        var x = Math.Clamp(args.X, -maxD, maxD);
        var y = Math.Clamp(args.Y, -maxD, maxD);

        var doAfterArgs = new DoAfterArgs(EntityManager, args.Actor, mortar.Comp.DialDoAfter, new DutyMortarDialDoAfterEvent(x, y), mortar, mortar)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(doAfterArgs))
            Popup.PopupEntity(Loc.GetString("duty-mortar-setting-dial"), mortar, args.Actor);
    }

    private void OnToggleLaserModeMessage(Entity<DutyMortarComponent> mortar, ref DutyMortarToggleLaserModeMessage args)
    {
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.Actor))
            return;

        if (args.Enabled && (mortar.Comp.LinkedDesignator is not { } des || !Exists(des)))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-no-designator"), mortar, args.Actor, PopupType.SmallCaution);
            return;
        }

        mortar.Comp.LaserTargetingMode = args.Enabled;
        Dirty(mortar);
        _audio.PlayPvs(mortar.Comp.DialSound, mortar);
        SendUiState(mortar);
    }

    private void OnPullDesignatorTargetMessage(Entity<DutyMortarComponent> mortar, ref DutyMortarPullDesignatorTargetMessage args)
    {
        if (!mortar.Comp.Deployed || !CanOperateCheck(mortar, args.Actor))
            return;

        if (mortar.Comp.LinkedDesignator is not { } des ||
            !Exists(des) ||
            !TryComp<DutyRangefinderComponent>(des, out var rf) ||
            !rf.HasMeasurement)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-no-designator-measurement"), mortar, args.Actor, PopupType.SmallCaution);
            return;
        }

        ApplyRelayedTarget(mortar, new Vector2(rf.LastTargetX, rf.LastTargetY), rf.LastMapId, args.Actor);
    }

    private void OnFireMessage(Entity<DutyMortarComponent> mortar, ref DutyMortarFireMessage args)
    {
        TryFireMortar(mortar, args.Actor);
    }

    /// <summary>
    /// Передача координат от связанного дальномера/ЛЦУ к миномёту.
    /// </summary>
    public bool ApplyRelayedTarget(Entity<DutyMortarComponent> mortar, Vector2 targetWorldPos, MapId targetMapId, EntityUid? actor = null)
    {
        if (!mortar.Comp.Deployed || mortar.Comp.IsFiring)
            return false;

        var mortarMapId = TransformSys.GetMapCoordinates(mortar).MapId;
        if (targetMapId == MapId.Nullspace || targetMapId != mortarMapId)
            return false;

        if (!float.IsFinite(targetWorldPos.X) || !float.IsFinite(targetWorldPos.Y))
            return false;

        var maxT = Math.Max(1, mortar.Comp.MaxTarget);
        mortar.Comp.TargetX = Math.Clamp((int) MathF.Round(targetWorldPos.X), -maxT, maxT);
        mortar.Comp.TargetY = Math.Clamp((int) MathF.Round(targetWorldPos.Y), -maxT, maxT);
        mortar.Comp.DialX = 0;
        mortar.Comp.DialY = 0;
        Dirty(mortar);

        _audio.PlayPvs(mortar.Comp.TargetSound, mortar);
        if (actor != null)
            Popup.PopupEntity(Loc.GetString("duty-mortar-target-relayed", ("x", mortar.Comp.TargetX), ("y", mortar.Comp.TargetY)), mortar, actor.Value);

        SendUiState(mortar);
        return true;
    }

    // ── Авторитетный выстрел ──────────────────────────────────────────────────

    private void TryFireMortar(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
        if (!mortar.Comp.Deployed)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-not-deployed"), mortar, user, PopupType.SmallCaution);
            return;
        }

        if (!CanOperateCheck(mortar, user))
            return;

        if (mortar.Comp.IsFiring)
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-busy-firing"), mortar, user, PopupType.SmallCaution);
            return;
        }

        var curTime = Timing.CurTime;
        if (curTime < mortar.Comp.LastFiredAt + mortar.Comp.FireDelay)
        {
            var left = (mortar.Comp.LastFiredAt + mortar.Comp.FireDelay - curTime).TotalSeconds;
            Popup.PopupEntity(Loc.GetString("duty-mortar-fire-cooldown", ("seconds", left.ToString("0.0"))), mortar, user, PopupType.SmallCaution);
            return;
        }

        var shellUid = GetLoadedShell(mortar);
        if (shellUid == null || !Exists(shellUid.Value) || !TryComp<DutyMortarShellComponent>(shellUid.Value, out var shellComp))
        {
            Popup.PopupEntity(Loc.GetString("duty-mortar-not-loaded"), mortar, user, PopupType.SmallCaution);
            return;
        }

        EnsureMapDefaultsAt(mortar);

        var mortarCoords = TransformSys.GetMapCoordinates(mortar);
        var mapUid = Transform(mortar).MapUid;
        TryGetEffectiveTarget(mortar, out _, out var baseTargetCoords);

        var maxDispersion = GetMaxDispersion(mortar.Comp);
        var validation = Zones.ValidateShot(
            mapUid,
            mortarCoords,
            baseTargetCoords,
            mortar.Comp.MinimumRange,
            mortar.Comp.MaximumRange,
            shellComp.SafetyRadius,
            maxDispersion);

        if (!validation.Allowed)
        {
            var errMsg = string.IsNullOrEmpty(validation.ZoneName)
                ? Loc.GetString(validation.ErrorKey)
                : Loc.GetString(validation.ErrorKey, ("zone", validation.ZoneName));
            Popup.PopupEntity(errMsg, mortar, user, PopupType.MediumCaution);
            SendUiState(mortar);
            return;
        }

        // Применяем разброс только если не используется режим ЛЦУ.
        var finalTargetCoords = baseTargetCoords;
        if (!mortar.Comp.LaserTargetingMode && mortar.Comp.FireRandomOffset is { Length: > 0 } offsets)
        {
            var dx = _random.Pick(offsets);
            var dy = _random.Pick(offsets);
            finalTargetCoords = new MapCoordinates(baseTargetCoords.Position + new Vector2(dx, dy), baseTargetCoords.MapId);
        }

        // Повторная защита: фактическая точка с разбросом тоже не может попасть в защищённую зону.
        if (mapUid is { } checkMapUid &&
            Zones.IsPointInProtectedZone(checkMapUid, finalTargetCoords.Position, shellComp.SafetyRadius, out var hitZone))
        {
            Popup.PopupEntity(Loc.GetString("duty-artillery-err-protected-zone", ("zone", hitZone)), mortar, user, PopupType.MediumCaution);
            SendUiState(mortar);
            return;
        }

        // Помечаем занятость и изымаем снаряд только ПОСЛЕ всех проверок.
        mortar.Comp.IsFiring = true;
        mortar.Comp.LastFiredAt = curTime;

        if (!Container.TryGetContainer(mortar, mortar.Comp.ContainerId, out var container) ||
            !Container.Remove(shellUid.Value, container))
        {
            mortar.Comp.IsFiring = false;
            Dirty(mortar);
            return;
        }

        mortar.Comp.LoadedShell = null;
        Dirty(mortar);

        var travelDelay = shellComp.TravelDelay > TimeSpan.Zero ? shellComp.TravelDelay : mortar.Comp.TravelDelay;
        var warningOffset = shellComp.IncomingWarningOffset < travelDelay
            ? shellComp.IncomingWarningOffset
            : travelDelay * 0.5;
        var impactTime = curTime + travelDelay;
        var incomingTime = impactTime - warningOffset;

        _map.TryFindGridAt(finalTargetCoords, out var targetGridUid, out _);

        // Создаём невидимую сущность-трекер полёта со снимком характеристик снаряда.
        var tracker = Spawn(null, finalTargetCoords);
        var active = AddComp<DutyActiveMortarShellComponent>(tracker);
        active.Shooter = user;
        active.Mortar = mortar.Owner;
        active.TargetMapCoords = finalTargetCoords;
        active.MapUid = mapUid;
        active.GridUid = targetGridUid == EntityUid.Invalid ? null : targetGridUid;
        active.FiredFromCoords = mortarCoords;
        active.ImpactTime = impactTime;
        active.IncomingSoundTime = incomingTime;
        active.IncomingSoundPlayed = false;
        active.IsCancelled = false;

        active.ShellType = shellComp.ShellType;
        active.SafetyRadius = shellComp.SafetyRadius;
        active.ImpactCameraShakeIntensity = shellComp.ImpactCameraShakeIntensity;
        active.ImpactCameraShakeRange = shellComp.ImpactCameraShakeRange;
        active.ExplosionPrototype = shellComp.ExplosionPrototype;
        active.TotalIntensity = shellComp.TotalIntensity;
        active.Slope = shellComp.Slope;
        active.MaxIntensity = shellComp.MaxIntensity;
        active.TileBreakScale = shellComp.TileBreakScale;
        active.MaxTileBreak = shellComp.MaxTileBreak;
        active.CanCreateVacuum = shellComp.CanCreateVacuum;
        active.ProjectilePrototype = shellComp.ProjectilePrototype;
        active.ProjectileCount = shellComp.ProjectileCount;
        active.ProjectileSpeed = shellComp.ProjectileSpeed;
        active.Spread = shellComp.Spread;
        active.FragExplosionIntensity = shellComp.FragExplosionIntensity;
        active.FragExplosionSlope = shellComp.FragExplosionSlope;
        active.FragExplosionMaxIntensity = shellComp.FragExplosionMaxIntensity;
        active.SmokePrototype = shellComp.SmokePrototype;
        active.SmokeReagent = shellComp.SmokeReagent;
        active.SmokeSolutionVolume = shellComp.SmokeSolutionVolume;
        active.SmokeDuration = shellComp.SmokeDuration;
        active.SmokeSpread = shellComp.SmokeSpread;
        active.SmokeColor = shellComp.SmokeColor;
        active.FlarePrototype = shellComp.FlarePrototype;
        active.FlareDuration = shellComp.FlareDuration;
        active.FlareLightColor = shellComp.FlareLightColor;
        active.FlareLightEnergy = shellComp.FlareLightEnergy;
        active.FlareLightRadius = shellComp.FlareLightRadius;
        active.TravelSound = shellComp.TravelSound ?? mortar.Comp.IncomingSound;
        active.ImpactSoundClose = shellComp.ImpactSoundClose;
        active.ImpactSoundDistant = shellComp.ImpactSoundDistant;
        Dirty(tracker, active);

        // Оригинальный снаряд сразу удаляется — исключаем дублирование боеприпаса.
        QueueDel(shellUid.Value);

        _audio.PlayPvs(mortar.Comp.FireSound, mortar, AudioParams.Default.WithMaxDistance(48f));
        ShakeNearbyCameras(mortarCoords, mortar.Comp.FireCameraShakeRange, mortar.Comp.FireCameraShakeIntensity);

        var firedEv = new DutyMortarFiredEvent(mortar.Owner, user, active.ShellType, mortarCoords, finalTargetCoords);
        RaiseLocalEvent(mortar.Owner, ref firedEv);

        _sawmill.Info($"Выстрел миномёта {ToPrettyString(mortar)} [{active.ShellType}] от {ToPrettyString(user)}: " +
                      $"({mortarCoords.Position.X:0.0}, {mortarCoords.Position.Y:0.0}) -> ({finalTargetCoords.Position.X:0.0}, {finalTargetCoords.Position.Y:0.0})");

        mortar.Comp.IsFiring = false;
        Dirty(mortar);

        UpdateVisuals(mortar);
        SendUiState(mortar);
    }

    // ── Полёт и детонация снарядов ────────────────────────────────────────────

    private void UpdateActiveShells(TimeSpan curTime)
    {
        var query = EntityQueryEnumerator<DutyActiveMortarShellComponent>();
        var toDelete = new List<EntityUid>();

        while (query.MoveNext(out var uid, out var active))
        {
            if (active.IsCancelled)
            {
                toDelete.Add(uid);
                continue;
            }

            if (!active.IncomingSoundPlayed && curTime >= active.IncomingSoundTime)
            {
                active.IncomingSoundPlayed = true;
                Dirty(uid, active);

                if (active.TravelSound != null && _map.MapExists(active.TargetMapCoords.MapId))
                {
                    var coords = TransformSys.ToCoordinates(active.TargetMapCoords);
                    _audio.PlayPvs(active.TravelSound, coords, AudioParams.Default.WithMaxDistance(active.IncomingSoundRange));
                }
            }

            if (curTime < active.ImpactTime)
                continue;

            ResolveShellImpact(uid, active);
            toDelete.Add(uid);
        }

        foreach (var uid in toDelete)
        {
            QueueDel(uid);
        }
    }

    private void ResolveShellImpact(EntityUid uid, DutyActiveMortarShellComponent active)
    {
        var target = active.TargetMapCoords;

        // Повторная серверная проверка перед самой детонацией.
        if (!_map.MapExists(target.MapId))
        {
            active.IsCancelled = true;
            return;
        }

        if (!_cfg.GetCVar(DutyCCVars.SvopmcArtilleryEnabled))
        {
            active.IsCancelled = true;
            _sawmill.Info($"Отмена разрыва снаряда [{active.ShellType}] в ({target.Position.X:0.0}, {target.Position.Y:0.0}): артиллерия отключена.");
            RaiseImpactEvent(active, true);
            return;
        }

        if (active.MapUid is { } mapUid &&
            Exists(mapUid) &&
            Zones.IsPointInProtectedZone(mapUid, target.Position, active.SafetyRadius, out var zoneName))
        {
            active.IsCancelled = true;
            _sawmill.Warning($"Отмена разрыва снаряда [{active.ShellType}] в ({target.Position.X:0.0}, {target.Position.Y:0.0}): " +
                             $"точка попала в защищённую зону «{zoneName}».");
            RaiseImpactEvent(active, true);
            return;
        }

        var impactEntityCoords = TransformSys.ToCoordinates(target);

        switch (active.ShellType)
        {
            case DutyMortarShellType.HE:
                DetonateHe(active, target, impactEntityCoords);
                break;

            case DutyMortarShellType.Frag:
                DetonateFrag(active, target, impactEntityCoords);
                break;

            case DutyMortarShellType.Smoke:
                DetonateSmoke(active, target, impactEntityCoords);
                break;

            case DutyMortarShellType.Flare:
                DetonateFlare(active, target, impactEntityCoords);
                break;
        }

        RaiseImpactEvent(active, false);
    }

    private void DetonateHe(DutyActiveMortarShellComponent active, MapCoordinates target, EntityCoordinates coords)
    {
        _explosion.QueueExplosion(
            target,
            active.ExplosionPrototype,
            active.TotalIntensity,
            active.Slope,
            active.MaxIntensity,
            active.Shooter,
            tileBreakScale: active.TileBreakScale,
            maxTileBreak: active.MaxTileBreak,
            canCreateVacuum: active.CanCreateVacuum);

        PlayImpactSounds(active, coords);
        ShakeNearbyCameras(target, active.ImpactCameraShakeRange, active.ImpactCameraShakeIntensity);
    }

    private void DetonateFrag(DutyActiveMortarShellComponent active, MapCoordinates target, EntityCoordinates coords)
    {
        if (active.FragExplosionIntensity > 0f)
        {
            _explosion.QueueExplosion(
                target,
                active.ExplosionPrototype,
                active.FragExplosionIntensity,
                active.FragExplosionSlope,
                active.FragExplosionMaxIntensity,
                active.Shooter,
                tileBreakScale: 0f,
                maxTileBreak: 0,
                canCreateVacuum: false);
        }

        if (active.ProjectileCount > 0 && _protoMan.HasIndex(active.ProjectilePrototype))
        {
            var spreadRad = MathHelper.DegreesToRadians(Math.Clamp(active.Spread, 1f, 360f));
            var baseAngle = _random.NextFloat(0f, MathF.PI * 2f);
            var step = spreadRad / active.ProjectileCount;
            var shooter = active.Mortar ?? active.Shooter;

            for (var i = 0; i < active.ProjectileCount; i++)
            {
                var jitter = _random.NextFloat(-step * 0.35f, step * 0.35f);
                var angle = baseAngle + i * step + jitter;
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

                var shrapnel = Spawn(active.ProjectilePrototype, target);
                _gun.ShootProjectile(shrapnel, dir, Vector2.Zero, active.Mortar, shooter, active.ProjectileSpeed);
            }
        }

        PlayImpactSounds(active, coords);
        ShakeNearbyCameras(target, active.ImpactCameraShakeRange * 0.85f, active.ImpactCameraShakeIntensity * 0.75f);
    }

    private void DetonateSmoke(DutyActiveMortarShellComponent active, MapCoordinates target, EntityCoordinates coords)
    {
        if (_protoMan.HasIndex(active.SmokePrototype))
        {
            var smokeUid = Spawn(active.SmokePrototype, target);
            if (TryComp<SmokeComponent>(smokeUid, out var smokeComp))
            {
                var solution = new Solution();
                if (!string.IsNullOrEmpty(active.SmokeReagent) && _protoMan.HasIndex<Content.Shared.Chemistry.Reagent.ReagentPrototype>(active.SmokeReagent))
                {
                    solution.AddReagent(active.SmokeReagent, FixedPoint2.New(MathF.Max(1f, active.SmokeSolutionVolume)));
                }

                _smoke.StartSmoke(smokeUid, solution, MathF.Max(1f, active.SmokeDuration), Math.Max(1, active.SmokeSpread), smokeComp);
                _appearance.SetData(smokeUid, SmokeVisuals.Color, active.SmokeColor);
            }
            else
            {
                var despawn = EnsureComp<TimedDespawnComponent>(smokeUid);
                despawn.Lifetime = MathF.Max(1f, active.SmokeDuration);
            }
        }

        _audio.PlayPvs(active.ImpactSoundClose, coords, AudioParams.Default.WithMaxDistance(active.ImpactSoundCloseRange).WithVolume(-2f));
    }

    private void DetonateFlare(DutyActiveMortarShellComponent active, MapCoordinates target, EntityCoordinates coords)
    {
        var proto = _protoMan.HasIndex(active.FlarePrototype) ? active.FlarePrototype.Id : null;
        var flareUid = Spawn(proto, target);

        var light = EnsureComp<PointLightComponent>(flareUid);
        _pointLight.SetColor(flareUid, active.FlareLightColor, light);
        _pointLight.SetEnergy(flareUid, active.FlareLightEnergy, light);
        _pointLight.SetRadius(flareUid, active.FlareLightRadius, light);
        _pointLight.SetCastShadows(flareUid, true, light);
        _pointLight.SetEnabled(flareUid, true, light);

        var despawn = EnsureComp<TimedDespawnComponent>(flareUid);
        despawn.Lifetime = MathF.Max(5f, active.FlareDuration);

        _audio.PlayPvs(active.ImpactSoundClose, coords, AudioParams.Default.WithMaxDistance(active.ImpactSoundCloseRange).WithVolume(-4f));
    }

    private void PlayImpactSounds(DutyActiveMortarShellComponent active, EntityCoordinates coords)
    {
        if (active.ImpactSoundClose != null)
        {
            _audio.PlayPvs(active.ImpactSoundClose, coords, AudioParams.Default.WithMaxDistance(active.ImpactSoundCloseRange).WithVolume(3f));
        }

        if (active.ImpactSoundDistant != null)
        {
            _audio.PlayPvs(active.ImpactSoundDistant, coords, AudioParams.Default.WithMaxDistance(active.ImpactSoundDistantRange).WithVolume(1f));
        }
    }

    private void ShakeNearbyCameras(MapCoordinates epicenter, float range, float maxIntensity)
    {
        if (range <= 0f || maxIntensity <= 0f || !_map.MapExists(epicenter.MapId))
            return;

        var filter = Filter.Empty().AddInRange(epicenter, range, _playerManager, EntityManager);
        foreach (var session in filter.Recipients)
        {
            if (session.AttachedEntity is not { } ent)
                continue;

            var pos = TransformSys.GetWorldPosition(ent);
            var dist = (epicenter.Position - pos).Length();
            if (dist > range)
                continue;

            var factor = 1f - dist / range;
            var intensity = maxIntensity * factor * factor;
            var angle = _random.NextFloat(0f, MathF.PI * 2f);
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

            _cameraRecoil.KickCamera(ent, dir * intensity);
        }
    }

    private void RaiseImpactEvent(DutyActiveMortarShellComponent active, bool cancelled)
    {
        var ev = new DutyMortarImpactEvent(active.Mortar, active.Shooter, active.ShellType, active.TargetMapCoords, cancelled);
        RaiseLocalEvent(ref ev);
    }

    // ── Физика, визуалы и синхронизация UI ────────────────────────────────────

    private void ApplyDeployedPhysics(Entity<DutyMortarComponent> mortar, bool deployed)
    {
        var xform = Transform(mortar);
        if (deployed)
            TransformSys.AnchorEntity(mortar.Owner, xform);
        else
            TransformSys.Unanchor(mortar.Owner, xform);

        if (_fixture.GetFixtureOrNull(mortar, mortar.Comp.FixtureId) is { } fixture)
            _physics.SetHard(mortar, fixture, deployed);
    }

    private void UpdateVisuals(Entity<DutyMortarComponent> mortar)
    {
        DutyMortarVisuals state;
        if (!mortar.Comp.Deployed)
            state = DutyMortarVisuals.Item;
        else if (mortar.Comp.IsFiring)
            state = DutyMortarVisuals.Firing;
        else if (GetLoadedShell(mortar) != null)
            state = DutyMortarVisuals.Loaded;
        else
            state = DutyMortarVisuals.Deployed;

        _appearance.SetData(mortar, DutyMortarVisualLayers.State, state);
    }

    private void EnsureMapDefaultsAt(EntityUid entity)
    {
        if (Transform(entity).MapUid is { } mapUid)
            Zones.EnsureDefaultZones(mapUid);
    }

    private void RefreshOpenMortarUis()
    {
        var query = EntityQueryEnumerator<DutyMortarComponent, UserInterfaceComponent>();
        while (query.MoveNext(out var uid, out var mortar, out var uiComp))
        {
            if (!_serverUi.IsUiOpen((uid, uiComp), DutyMortarUiKey.Key))
                continue;

            var toClose = new List<EntityUid>();
            foreach (var actor in _serverUi.GetActors((uid, uiComp), DutyMortarUiKey.Key))
            {
                if (!mortar.Deployed ||
                    !ActionBlocker.CanInteract(actor, uid) ||
                    !_interaction.InRangeUnobstructed(actor, uid, mortar.MaxOperateRange + 1.5f))
                {
                    toClose.Add(actor);
                }
            }

            foreach (var actor in toClose)
            {
                _serverUi.CloseUi((uid, uiComp), DutyMortarUiKey.Key, actor);
            }

            if (_serverUi.IsUiOpen((uid, uiComp), DutyMortarUiKey.Key))
                SendUiState((uid, mortar));
        }
    }

    public void SendUiState(Entity<DutyMortarComponent> mortar)
    {
        if (!_serverUi.IsUiOpen(mortar.Owner, DutyMortarUiKey.Key))
            return;

        var mortarCoords = TransformSys.GetMapCoordinates(mortar);
        var mapUid = Transform(mortar).MapUid;
        TryGetEffectiveTarget(mortar, out var effective, out var targetCoords);

        var loadedShell = GetLoadedShell(mortar);
        DutyMortarShellComponent? shellComp = null;
        if (loadedShell != null)
            TryComp(loadedShell.Value, out shellComp);

        var safetyRadius = shellComp?.SafetyRadius ?? 0f;
        var maxDispersion = GetMaxDispersion(mortar.Comp);

        var validation = Zones.ValidateShot(
            mapUid,
            mortarCoords,
            targetCoords,
            mortar.Comp.MinimumRange,
            mortar.Comp.MaximumRange,
            safetyRadius,
            maxDispersion);

        var cooldownLeft = (float) Math.Max(0.0, (mortar.Comp.LastFiredAt + mortar.Comp.FireDelay - Timing.CurTime).TotalSeconds);

        var hasDes = mortar.Comp.LinkedDesignator is { } des && Exists(des) && HasComp<DutyRangefinderComponent>(des);
        var desHasMeasurement = false;
        var desX = 0f;
        var desY = 0f;
        if (hasDes && TryComp<DutyRangefinderComponent>(mortar.Comp.LinkedDesignator!.Value, out var rf))
        {
            desHasMeasurement = rf.HasMeasurement;
            desX = rf.LastTargetX;
            desY = rf.LastTargetY;
        }

        List<DutyArtilleryZoneRule> zoneList = new();
        DutyArtilleryBounds? bounds = null;
        if (mapUid is { } validMapUid)
        {
            zoneList = Zones.GetAllZones(validMapUid);
            if (TryComp<DutyArtilleryZoneComponent>(validMapUid, out var zoneComp))
                bounds = zoneComp.PlayableBounds;
        }

        var state = new DutyMortarUiState
        {
            Deployed = mortar.Comp.Deployed,
            IsFiring = mortar.Comp.IsFiring,
            ArtilleryEnabled = _cfg.GetCVar(DutyCCVars.SvopmcArtilleryEnabled),
            MortarX = mortarCoords.Position.X,
            MortarY = mortarCoords.Position.Y,
            TargetX = mortar.Comp.TargetX,
            TargetY = mortar.Comp.TargetY,
            DialX = mortar.Comp.DialX,
            DialY = mortar.Comp.DialY,
            EffectiveTargetX = effective.X,
            EffectiveTargetY = effective.Y,
            MinRange = mortar.Comp.MinimumRange,
            MaxRange = mortar.Comp.MaximumRange,
            MaxDial = mortar.Comp.MaxDial,
            MaxTarget = mortar.Comp.MaxTarget,
            Distance = validation.Distance,
            AzimuthDeg = ComputeAzimuthDegrees(mortarCoords.Position, targetCoords.Position),
            HasLoadedShell = loadedShell != null,
            LoadedShellName = loadedShell != null ? MetaData(loadedShell.Value).EntityName : string.Empty,
            LoadedShellType = shellComp?.ShellType,
            ShellSafetyRadius = safetyRadius,
            MaxDispersion = maxDispersion,
            CooldownRemaining = cooldownLeft,
            HasLinkedDesignator = hasDes,
            LaserTargetingMode = mortar.Comp.LaserTargetingMode,
            DesignatorHasMeasurement = desHasMeasurement,
            DesignatorTargetX = desX,
            DesignatorTargetY = desY,
            Validation = validation,
            ProtectedZones = zoneList,
            PlayableBounds = bounds,
        };

        _serverUi.SetUiState(mortar.Owner, DutyMortarUiKey.Key, state);
    }
}
