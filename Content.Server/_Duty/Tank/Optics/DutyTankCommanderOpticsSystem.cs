// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Duty.Tank.Optics;

/// <summary>
/// Серверная система командирской оптики: выдаёт действие при посадке на место командира,
/// проверяет границы зума/PVS и состояние узла оптики, гарантирует полный сброс камеры при любом выходе.
/// </summary>
public sealed class DutyTankCommanderOpticsSystem : SharedDutyTankCommanderOpticsSystem
{
    private static readonly EntProtoId DefaultActionId = "DutyActionTankCommanderOptics";

    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DutyTankGunnerOpticsSystem _gunnerOptics = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private VehicleSystem _vehicle = default!;

    private readonly List<EntityUid> _cleanupBuffer = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankCommanderOpticsSeatComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<DutyTankCommanderOpticsSeatComponent, UnstrappedEvent>(OnUnstrapped);

        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, DutyTankCommanderOpticsActionEvent>(OnToggleAction);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, PlayerDetachedEvent>(OnPlayerDetached);

        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<VehicleEnterComponent, EntityTerminatingEvent>(OnVehicleTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnStrapped(Entity<DutyTankCommanderOpticsSeatComponent> ent, ref StrappedEvent args)
    {
        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) || tank is not { } tankUid)
            return;

        var user = args.Buckle.Owner;
        var comp = EnsureComp<DutyTankCommanderOpticsUserComponent>(user);

        // На случай пересадки без сработавшего Shutdown.
        RestoreZoom(user, comp);

        comp.Tank = tankUid;
        comp.Active = false;
        comp.ZoomMultiplier = Math.Clamp(ent.Comp.ZoomMultiplier, MinZoomMultiplier, MaxZoomMultiplier);
        comp.ExtraPvsScale = Math.Clamp(ent.Comp.ExtraPvsScale, 0f, MaxExtraPvsScale);
        comp.ExtraCursorOffset = Math.Clamp(ent.Comp.ExtraCursorOffset, 0f, MaxExtraCursorOffset);
        comp.CursorOffsetSpeed = Math.Max(DutyTankOpticsShared.MinCursorOffsetSpeed, ent.Comp.CursorOffsetSpeed);
        comp.Action = DutyTankOpticsServerHelper.ReplaceAction(user, comp.Action, ent.Comp.Action, EntityManager, _actions);

        Dirty(user, comp);
        RefreshPvsScale(user);
    }

    private void OnUnstrapped(Entity<DutyTankCommanderOpticsSeatComponent> ent, ref UnstrappedEvent args)
    {
        var user = args.Buckle.Owner;
        if (TryComp<DutyTankCommanderOpticsUserComponent>(user, out var comp))
            DeactivateAndCleanup(user, comp, ent.Comp.Action);
        else
            DutyTankOpticsServerHelper.RemoveActionAndDuplicates(user, null, ent.Comp.Action, EntityManager, _actions);

        RemCompDeferred<DutyTankCommanderOpticsUserComponent>(user);
    }

    protected override void OnShutdown(Entity<DutyTankCommanderOpticsUserComponent> ent, ref ComponentShutdown args)
    {
        DeactivateAndCleanup(ent.Owner, ent.Comp, DefaultActionId);
        base.OnShutdown(ent, ref args);
    }

    private void OnMobStateChanged(Entity<DutyTankCommanderOpticsUserComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == Content.Shared.Mobs.MobState.Alive)
            return;

        if (!ent.Comp.Active)
            return;

        SetActive(ent.Owner, ent.Comp, false, playSound: false);
    }

    private void OnPlayerDetached(Entity<DutyTankCommanderOpticsUserComponent> ent, ref PlayerDetachedEvent args)
    {
        if (!ent.Comp.Active && !ent.Comp.HasSavedZoom)
            return;

        SetActive(ent.Owner, ent.Comp, false, playSound: false);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        if (ev.Module != DutyTankModule.Optics || ev.New > 0f)
            return;

        DeactivateForTank(ev.Tank, notifyKey: "duty-tank-optics-damaged");
    }

    private void OnVehicleTerminating(Entity<VehicleEnterComponent> ent, ref EntityTerminatingEvent args)
    {
        DeactivateForTank(ent.Owner, notifyKey: null, removeComp: true);
        // Единственная подписка на (VehicleEnterComponent, EntityTerminatingEvent) — чистим и прицел наводчика.
        _gunnerOptics.HandleTankTerminating(ent.Owner);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _cleanupBuffer.Clear();
        var query = EntityQueryEnumerator<DutyTankCommanderOpticsUserComponent>();
        while (query.MoveNext(out var uid, out _))
            _cleanupBuffer.Add(uid);

        foreach (var uid in _cleanupBuffer)
        {
            if (TryComp<DutyTankCommanderOpticsUserComponent>(uid, out var comp))
                DeactivateAndCleanup(uid, comp);

            RemCompDeferred<DutyTankCommanderOpticsUserComponent>(uid);
        }

        _cleanupBuffer.Clear();
    }

    private void OnToggleAction(Entity<DutyTankCommanderOpticsUserComponent> ent, ref DutyTankCommanderOpticsActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var user = ent.Owner;
        var comp = ent.Comp;

        if (!CanUseOptics(user, out var tank) || comp.Tank != tank)
        {
            SetActive(user, comp, false, playSound: false);
            return;
        }

        if (!comp.Active && !Modules.IsWorking(tank, DutyTankModule.Optics))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-optics-damaged"), user, user, PopupType.SmallCaution);
            return;
        }

        var nextActive = !comp.Active;
        SetActive(user, comp, nextActive, playSound: true);

        if (nextActive && !IsOutsideView(user))
            _popup.PopupEntity(Loc.GetString("duty-tank-optics-standby"), user, user);
    }

    protected override void OnViewToggled(Entity<DutyTankCommanderOpticsUserComponent> ent, ref VehicleViewToggledEvent args)
    {
        if (ent.Comp.Active)
        {
            if (args.IsOutside && ent.Comp.Tank is { } tank && Modules.IsWorking(tank, DutyTankModule.Optics))
                ApplyZoomBoost(ent.Owner, ent.Comp);
            else
                RestoreZoom(ent.Owner, ent.Comp);
        }

        base.OnViewToggled(ent, ref args);
    }

    private void SetActive(EntityUid user, DutyTankCommanderOpticsUserComponent comp, bool active, bool playSound)
    {
        if (comp.Active == active)
            return;

        comp.Active = active;

        if (active && IsOutsideView(user))
            ApplyZoomBoost(user, comp);
        else
            RestoreZoom(user, comp);

        if (comp.Action is { } action && Exists(action))
            _actions.SetToggled(action, active);

        Dirty(user, comp);
        RefreshPvsScale(user);

        if (playSound &&
            TryComp<BuckleComponent>(user, out var buckle) &&
            buckle.BuckledTo is { } seat &&
            TryComp<DutyTankCommanderOpticsSeatComponent>(seat, out var seatComp))
        {
            _audio.PlayEntity(active ? seatComp.ToggleOnSound : seatComp.ToggleOffSound, user, user);
        }
    }

    private void ApplyZoomBoost(EntityUid user, DutyTankCommanderOpticsUserComponent comp)
    {
        DutyTankOpticsServerHelper.ApplyZoomBoost(
            user,
            comp.ZoomMultiplier,
            ref comp.SavedTargetZoom,
            ref comp.SavedMaxZoom,
            ref comp.HasSavedZoom,
            EntityManager,
            ContentEye);
    }

    private void RestoreZoom(EntityUid user, DutyTankCommanderOpticsUserComponent comp)
    {
        DutyTankOpticsServerHelper.RestoreZoom(
            user,
            ref comp.SavedTargetZoom,
            ref comp.SavedMaxZoom,
            ref comp.HasSavedZoom,
            EntityManager,
            ContentEye);
    }

    private void DeactivateAndCleanup(EntityUid user, DutyTankCommanderOpticsUserComponent comp, EntProtoId? actionId = null)
    {
        comp.Active = false;
        RestoreZoom(user, comp);
        DutyTankOpticsServerHelper.RemoveActionAndDuplicates(user, comp.Action, actionId ?? DefaultActionId, EntityManager, _actions);
        comp.Action = null;
        comp.Tank = null;
        RefreshPvsScale(user);
    }

    private void DeactivateForTank(EntityUid tank, string? notifyKey, bool removeComp = false)
    {
        _cleanupBuffer.Clear();
        var query = EntityQueryEnumerator<DutyTankCommanderOpticsUserComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Tank == tank)
                _cleanupBuffer.Add(uid);
        }

        foreach (var uid in _cleanupBuffer)
        {
            if (!TryComp<DutyTankCommanderOpticsUserComponent>(uid, out var comp))
                continue;

            if (removeComp)
            {
                DeactivateAndCleanup(uid, comp);
                RemCompDeferred<DutyTankCommanderOpticsUserComponent>(uid);
                continue;
            }

            if (!comp.Active)
                continue;

            SetActive(uid, comp, false, playSound: false);
            if (notifyKey != null)
                _popup.PopupEntity(Loc.GetString(notifyKey), uid, uid, PopupType.SmallCaution);
        }

        _cleanupBuffer.Clear();
    }
}
