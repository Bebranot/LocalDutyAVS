// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared._Duty.Artillery;
using Content.Shared.DoAfter;
using Content.Shared.Hands;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Artillery;

/// <summary>
/// Серверная система дальномера / ЛЦУ корректировщика:
/// выполняет замер видимых координат по LOS с учётом мировых трансформаций сеток
/// и позволяет передавать цель связанному миномёту.
/// </summary>
public sealed class DutyRangefinderSystem : SharedDutyRangefinderSystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private DutyMortarSystem _mortar = default!;
    [Dependency] private UserInterfaceSystem _serverUi = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyRangefinderComponent, DutyRangefinderDoAfterEvent>(OnMeasureDoAfter);
        SubscribeLocalEvent<DutyRangefinderComponent, GotUnequippedHandEvent>(OnUnequipped);
        SubscribeLocalEvent<DutyRangefinderComponent, ComponentShutdown>(OnShutdown);

        Subs.BuiEvents<DutyRangefinderComponent>(DutyRangefinderUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<DutyRangefinderSetModeMessage>(OnSetModeMessage);
            subs.Event<DutyRangefinderRelayToMortarMessage>(OnRelayToMortarMessage);
            subs.Event<DutyRangefinderClearMessage>(OnClearMessage);
        });
    }

    private void OnShutdown(Entity<DutyRangefinderComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.LinkedMortar is { } mortarUid &&
            TryComp<DutyMortarComponent>(mortarUid, out var mortar) &&
            mortar.LinkedDesignator == ent.Owner)
        {
            mortar.LinkedDesignator = null;
            mortar.LaserTargetingMode = false;
            Dirty(mortarUid, mortar);
        }
    }

    private void OnUnequipped(Entity<DutyRangefinderComponent> ent, ref GotUnequippedHandEvent args)
    {
        _serverUi.CloseUi(ent.Owner, DutyRangefinderUiKey.Key, args.User);
    }

    protected override void TryRequestOpenUi(Entity<DutyRangefinderComponent> ent, EntityUid user)
    {
        if (!ActionBlocker.CanInteract(user, ent))
            return;

        _serverUi.OpenUi(ent.Owner, DutyRangefinderUiKey.Key, user);
        SendUiState(ent);
    }

    protected override void TryRequestMeasure(Entity<DutyRangefinderComponent> ent, EntityUid user, MapCoordinates targetCoords)
    {
        if (!ActionBlocker.CanInteract(user, ent))
            return;

        var origin = TransformSys.GetMapCoordinates(user);
        if (!HasLineOfSight(user, ent, origin, targetCoords, ent.Comp.MaxRange, out _))
        {
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-no-los"), user, user, PopupType.SmallCaution);
            return;
        }

        var args = new DoAfterArgs(EntityManager, user, ent.Comp.MeasureDoAfter, new DutyRangefinderDoAfterEvent(targetCoords), ent, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            DuplicateCondition = DuplicateConditions.SameTarget,
        };

        if (_doAfter.TryStartDoAfter(args))
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-measuring"), user, user);
    }

    protected override void TryRequestSetMode(Entity<DutyRangefinderComponent> ent, EntityUid user, DutyRangefinderMode mode)
    {
        if (!ent.Comp.CanDesignate || !ActionBlocker.CanInteract(user, ent))
            return;

        ent.Comp.Mode = mode;
        Dirty(ent);
        _audio.PlayPvs(ent.Comp.ToggleSound, user);
        SendUiState(ent);
    }

    protected override void TryRequestClear(Entity<DutyRangefinderComponent> ent, EntityUid user)
    {
        if (!ActionBlocker.CanInteract(user, ent))
            return;

        ent.Comp.HasMeasurement = false;
        ent.Comp.LastMapId = MapId.Nullspace;
        Dirty(ent);
        _audio.PlayPvs(ent.Comp.ToggleSound, user);
        SendUiState(ent);
    }

    private void OnMeasureDoAfter(Entity<DutyRangefinderComponent> ent, ref DutyRangefinderDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        var origin = TransformSys.GetMapCoordinates(args.User);
        var target = args.TargetCoords;

        if (!HasLineOfSight(args.User, ent, origin, target, ent.Comp.MaxRange, out var distance))
        {
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-no-los"), args.User, args.User, PopupType.SmallCaution);
            return;
        }

        var azimuth = SharedDutyMortarSystem.ComputeAzimuthDegrees(origin.Position, target.Position);

        ent.Comp.HasMeasurement = true;
        ent.Comp.LastTargetX = target.Position.X;
        ent.Comp.LastTargetY = target.Position.Y;
        ent.Comp.LastDistance = distance;
        ent.Comp.LastAzimuthDeg = azimuth;
        ent.Comp.LastMeasuredAt = _timing.CurTime;
        ent.Comp.LastMapId = target.MapId;
        Dirty(ent);

        _audio.PlayPvs(ent.Comp.MeasureSound, args.User);
        Popup.PopupEntity(Loc.GetString("duty-rangefinder-measured",
            ("x", target.Position.X.ToString("0.0")),
            ("y", target.Position.Y.ToString("0.0")),
            ("dist", distance.ToString("0.0")),
            ("azimuth", azimuth.ToString("0"))), args.User, args.User);

        SendUiState(ent);

        if (ent.Comp.LinkedMortar is { } mortarUid && TryComp<DutyMortarComponent>(mortarUid, out var mortar))
            _mortar.SendUiState((mortarUid, mortar));
    }

    private void OnUiOpened(Entity<DutyRangefinderComponent> ent, ref BoundUIOpenedEvent args)
    {
        SendUiState(ent);
    }

    private void OnSetModeMessage(Entity<DutyRangefinderComponent> ent, ref DutyRangefinderSetModeMessage args)
    {
        TryRequestSetMode(ent, args.Actor, args.Mode);
    }

    private void OnClearMessage(Entity<DutyRangefinderComponent> ent, ref DutyRangefinderClearMessage args)
    {
        TryRequestClear(ent, args.Actor);
    }

    private void OnRelayToMortarMessage(Entity<DutyRangefinderComponent> ent, ref DutyRangefinderRelayToMortarMessage args)
    {
        if (!ActionBlocker.CanInteract(args.Actor, ent))
            return;

        if (!ent.Comp.HasMeasurement)
        {
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-no-measurement"), args.Actor, args.Actor, PopupType.SmallCaution);
            return;
        }

        if (ent.Comp.LinkedMortar is not { } mortarUid ||
            !Exists(mortarUid) ||
            !TryComp<DutyMortarComponent>(mortarUid, out var mortar))
        {
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-no-linked-mortar"), args.Actor, args.Actor, PopupType.SmallCaution);
            return;
        }

        var relayed = _mortar.ApplyRelayedTarget(
            (mortarUid, mortar),
            new Vector2(ent.Comp.LastTargetX, ent.Comp.LastTargetY),
            ent.Comp.LastMapId,
            args.Actor);

        if (relayed)
        {
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-relayed"), args.Actor, args.Actor);
        }
        else
        {
            Popup.PopupEntity(Loc.GetString("duty-rangefinder-relay-failed"), args.Actor, args.Actor, PopupType.SmallCaution);
        }
    }

    public void SendUiState(Entity<DutyRangefinderComponent> ent)
    {
        if (!_serverUi.IsUiOpen(ent.Owner, DutyRangefinderUiKey.Key))
            return;

        var hasMortar = ent.Comp.LinkedMortar is { } mortarUid && Exists(mortarUid) && HasComp<DutyMortarComponent>(mortarUid);
        Vector2? mortarCoords = hasMortar ? TransformSys.GetWorldPosition(ent.Comp.LinkedMortar!.Value) : null;

        var state = new DutyRangefinderUiState
        {
            Mode = ent.Comp.Mode,
            CanDesignate = ent.Comp.CanDesignate,
            MaxRange = ent.Comp.MaxRange,
            HasMeasurement = ent.Comp.HasMeasurement,
            TargetX = ent.Comp.LastTargetX,
            TargetY = ent.Comp.LastTargetY,
            Distance = ent.Comp.LastDistance,
            AzimuthDeg = ent.Comp.LastAzimuthDeg,
            MeasuredAtSeconds = (float) ent.Comp.LastMeasuredAt.TotalSeconds,
            HasLinkedMortar = hasMortar,
            LinkedMortarCoords = mortarCoords,
        };

        _serverUi.SetUiState(ent.Owner, DutyRangefinderUiKey.Key, state);
    }
}
