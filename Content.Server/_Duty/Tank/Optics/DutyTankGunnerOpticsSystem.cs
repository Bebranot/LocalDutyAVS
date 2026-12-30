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
/// Серверная система прицела наводчика (Сосна-У): выдаёт действие при посадке на место наводчика,
/// контролирует серверные пределы зума/PVS и исправность узла оптики, предотвращает дубли действий
/// и гарантированно сбрасывает камеру при выходе, смене места, потере сознания, разрушении танка или отключении.
/// </summary>
public sealed class DutyTankGunnerOpticsSystem : SharedDutyTankGunnerOpticsSystem
{
    private static readonly EntProtoId DefaultActionId = "DutyActionTankGunnerOptics";

    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private VehicleSystem _vehicle = default!;

    private readonly List<EntityUid> _cleanupBuffer = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankGunnerOpticsSeatComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<DutyTankGunnerOpticsSeatComponent, UnstrappedEvent>(OnUnstrapped);

        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, DutyTankGunnerOpticsActionEvent>(OnToggleAction);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, PlayerDetachedEvent>(OnPlayerDetached);

        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnStrapped(Entity<DutyTankGunnerOpticsSeatComponent> ent, ref StrappedEvent args)
    {
        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) || tank is not { } tankUid)
            return;

        var user = args.Buckle.Owner;
        var comp = EnsureComp<DutyTankGunnerOpticsUserComponent>(user);

        // На случай пересадки без сработавшего Shutdown — сначала возвращаем прошлый зум и вычищаем дубли.
        RestoreZoom(user, comp);

        comp.Tank = tankUid;
        comp.Active = false;
        comp.ZoomMultiplier = Math.Clamp(ent.Comp.ZoomMultiplier, DutyTankOpticsShared.MinZoomMultiplier, DutyTankOpticsShared.MaxZoomMultiplier);
        comp.ExtraPvsScale = Math.Clamp(ent.Comp.ExtraPvsScale, 0f, DutyTankOpticsShared.MaxGunnerExtraPvsScale);
        comp.ExtraCursorOffset = Math.Clamp(ent.Comp.ExtraCursorOffset, 0f, DutyTankOpticsShared.MaxGunnerCursorOffset);
        comp.BarrelLeadCannon = Math.Clamp(ent.Comp.BarrelLeadCannon, 0f, DutyTankOpticsShared.MaxGunnerBarrelLead);
        comp.BarrelLeadSecondary = Math.Clamp(ent.Comp.BarrelLeadSecondary, 0f, DutyTankOpticsShared.MaxGunnerBarrelLead);
        comp.MaxTotalOffset = Math.Clamp(ent.Comp.MaxTotalOffset, 0f, DutyTankOpticsShared.MaxGunnerTotalOffset);
        comp.CursorOffsetSpeed = Math.Max(DutyTankOpticsShared.MinCursorOffsetSpeed, ent.Comp.CursorOffsetSpeed);
        comp.Action = DutyTankOpticsServerHelper.ReplaceAction(user, comp.Action, ent.Comp.Action, EntityManager, _actions);

        Dirty(user, comp);
        RefreshPvsScale(user);
    }

    private void OnUnstrapped(Entity<DutyTankGunnerOpticsSeatComponent> ent, ref UnstrappedEvent args)
    {
        var user = args.Buckle.Owner;
        if (TryComp<DutyTankGunnerOpticsUserComponent>(user, out var comp))
            DeactivateAndCleanup(user, comp, ent.Comp.Action);
        else
            DutyTankOpticsServerHelper.RemoveActionAndDuplicates(user, null, ent.Comp.Action, EntityManager, _actions);

        RemCompDeferred<DutyTankGunnerOpticsUserComponent>(user);
    }

    protected override void OnShutdown(Entity<DutyTankGunnerOpticsUserComponent> ent, ref ComponentShutdown args)
    {
        DeactivateAndCleanup(ent.Owner, ent.Comp, GetActionProtoId(ent.Owner));
        base.OnShutdown(ent, ref args);
    }

    private void OnMobStateChanged(Entity<DutyTankGunnerOpticsUserComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == Content.Shared.Mobs.MobState.Alive || !ent.Comp.Active)
            return;

        SetActive(ent.Owner, ent.Comp, false, playSound: false);
    }

    private void OnPlayerDetached(Entity<DutyTankGunnerOpticsUserComponent> ent, ref PlayerDetachedEvent args)
    {
        if (!ent.Comp.Active && !ent.Comp.HasSavedZoom)
            return;

        SetActive(ent.Owner, ent.Comp, false, playSound: false);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        if (ev.Module != DutyTankModule.Optics || ev.New > 0f)
            return;

        DeactivateForTank(ev.Tank, notifyKey: "duty-tank-gunner-optics-damaged");
    }

    /// <summary>Вызывается из <see cref="DutyTankCommanderOpticsSystem"/>, чтобы избежать дублирующей подписки на (VehicleEnterComponent, EntityTerminatingEvent).</summary>
    internal void HandleTankTerminating(EntityUid tank)
    {
        DeactivateForTank(tank, notifyKey: null, removeComp: true);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _cleanupBuffer.Clear();
        var query = EntityQueryEnumerator<DutyTankGunnerOpticsUserComponent>();
        while (query.MoveNext(out var uid, out _))
            _cleanupBuffer.Add(uid);

        foreach (var uid in _cleanupBuffer)
        {
            if (TryComp<DutyTankGunnerOpticsUserComponent>(uid, out var comp))
                DeactivateAndCleanup(uid, comp, GetActionProtoId(uid));

            RemCompDeferred<DutyTankGunnerOpticsUserComponent>(uid);
        }

        _cleanupBuffer.Clear();
    }

    private void OnToggleAction(Entity<DutyTankGunnerOpticsUserComponent> ent, ref DutyTankGunnerOpticsActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var user = ent.Owner;
        var comp = ent.Comp;

        if (!CanUseOptics(user, out var tank) || comp.Tank != tank)
        {
            var notify = comp.Tank is { } tracked && !DutyTankOpticsShared.IsTankOperational(tracked, EntityManager)
                ? "duty-tank-gunner-optics-hull-destroyed"
                : null;
            SetActive(user, comp, false, playSound: false);
            if (notify != null)
                _popup.PopupEntity(Loc.GetString(notify), user, user, PopupType.SmallCaution);
            return;
        }

        if (!comp.Active && !Modules.IsWorking(tank, DutyTankModule.Optics))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-gunner-optics-damaged"), user, user, PopupType.SmallCaution);
            return;
        }

        var nextActive = !comp.Active;
        SetActive(user, comp, nextActive, playSound: true);

        if (nextActive && !IsOutsideView(user))
            _popup.PopupEntity(Loc.GetString("duty-tank-gunner-optics-standby"), user, user);
    }

    protected override void OnViewToggled(Entity<DutyTankGunnerOpticsUserComponent> ent, ref VehicleViewToggledEvent args)
    {
        if (ent.Comp.Active)
        {
            if (args.IsOutside && ent.Comp.Tank is { } tank && DutyTankOpticsShared.IsOpticsUsable(tank, EntityManager, Modules))
                ApplyZoomBoost(ent.Owner, ent.Comp);
            else
                RestoreZoom(ent.Owner, ent.Comp);
        }

        base.OnViewToggled(ent, ref args);
    }

    private void SetActive(EntityUid user, DutyTankGunnerOpticsUserComponent comp, bool active, bool playSound)
    {
        if (comp.Active == active)
        {
            if (!active)
                RestoreZoom(user, comp);
            return;
        }

        comp.Active = active;

        if (active && IsOutsideView(user) && comp.Tank is { } tank && DutyTankOpticsShared.IsOpticsUsable(tank, EntityManager, Modules))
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
            TryComp<DutyTankGunnerOpticsSeatComponent>(seat, out var seatComp))
        {
            _audio.PlayEntity(active ? seatComp.ToggleOnSound : seatComp.ToggleOffSound, user, user);
        }
    }

    private void ApplyZoomBoost(EntityUid user, DutyTankGunnerOpticsUserComponent comp)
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

    private void RestoreZoom(EntityUid user, DutyTankGunnerOpticsUserComponent comp)
    {
        DutyTankOpticsServerHelper.RestoreZoom(
            user,
            ref comp.SavedTargetZoom,
            ref comp.SavedMaxZoom,
            ref comp.HasSavedZoom,
            EntityManager,
            ContentEye);
    }

    private EntProtoId GetActionProtoId(EntityUid user)
    {
        if (TryComp<BuckleComponent>(user, out var buckle) &&
            buckle.BuckledTo is { } seat &&
            TryComp<DutyTankGunnerOpticsSeatComponent>(seat, out var seatComp))
        {
            return seatComp.Action;
        }

        return DefaultActionId;
    }

    private void DeactivateAndCleanup(EntityUid user, DutyTankGunnerOpticsUserComponent comp, EntProtoId actionId)
    {
        comp.Active = false;
        RestoreZoom(user, comp);
        DutyTankOpticsServerHelper.RemoveActionAndDuplicates(user, comp.Action, actionId, EntityManager, _actions);
        comp.Action = null;
        comp.Tank = null;
        Dirty(user, comp);
        RefreshPvsScale(user);
    }

    private void DeactivateForTank(EntityUid tank, string? notifyKey, bool removeComp = false)
    {
        _cleanupBuffer.Clear();
        var query = EntityQueryEnumerator<DutyTankGunnerOpticsUserComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Tank == tank)
                _cleanupBuffer.Add(uid);
        }

        foreach (var uid in _cleanupBuffer)
        {
            if (!TryComp<DutyTankGunnerOpticsUserComponent>(uid, out var comp))
                continue;

            if (removeComp)
            {
                DeactivateAndCleanup(uid, comp, GetActionProtoId(uid));
                RemCompDeferred<DutyTankGunnerOpticsUserComponent>(uid);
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
