// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.SVO.Vehicle;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.Popups;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._Duty.SVO.Vehicle;

/// <summary>
/// Водительское место транспорта СВО: открывает панель приборов, выдаёт действия хотбара,
/// обрабатывает кнопки зажигания/ручника/фар/КПП/сигнала.
/// </summary>
public sealed class DutyVehicleDriverSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private DutyVehicleEngineSystem _engine = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private VehicleSystem _vehicle = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan UiInterval = TimeSpan.FromSeconds(0.2);
    private TimeSpan _nextUi;
    private readonly HashSet<EntityUid> _pendingUi = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyVehicleDriverSeatComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<DutyVehicleDriverSeatComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<DutyVehicleDriverComponent, DutyVehicleDriverActionEvent>(OnAction);
        SubscribeLocalEvent<DutyVehicleDriverComponent, ComponentShutdown>(OnDriverShutdown);

        Subs.BuiEvents<DutyVehicleDriverSeatComponent>(DutyVehicleDriverUiKey.Key,
            subs =>
            {
                subs.Event<DutyVehicleButtonMessage>(OnButton);
                subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            });
    }

    private void OnStrapped(Entity<DutyVehicleDriverSeatComponent> ent, ref StrappedEvent args)
    {
        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var veh) || !HasComp<DutyVehicleEngineComponent>(veh))
            return;

        var user = args.Buckle.Owner;
        var driver = EnsureComp<DutyVehicleDriverComponent>(user);
        driver.Seat = ent;
        driver.Vehicle = veh.Value;
        ClearActions(driver);
        foreach (var proto in ent.Comp.Actions)
        {
            if (_actions.AddAction(user, proto) is { } action)
                driver.Actions.Add(action);
        }

        _ui.OpenUi(ent.Owner, DutyVehicleDriverUiKey.Key, user);
    }

    private void OnUnstrapped(Entity<DutyVehicleDriverSeatComponent> ent, ref UnstrappedEvent args)
    {
        _ui.CloseUi(ent.Owner, DutyVehicleDriverUiKey.Key, args.Buckle.Owner);

        if (TryComp(args.Buckle.Owner, out DutyVehicleDriverComponent? driver) && driver.Seat == ent.Owner)
            RemComp<DutyVehicleDriverComponent>(args.Buckle.Owner);
    }

    private void OnDriverShutdown(Entity<DutyVehicleDriverComponent> ent, ref ComponentShutdown args)
    {
        ClearActions(ent.Comp);
    }

    private void ClearActions(DutyVehicleDriverComponent driver)
    {
        foreach (var action in driver.Actions)
        {
            _actions.RemoveAction(action);
            QueueDel(action);
        }

        driver.Actions.Clear();
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var periodic = now >= _nextUi;

        if (_pendingUi.Count > 0)
        {
            foreach (var seat in _pendingUi)
            {
                if (!Deleted(seat))
                    PushState(seat);
            }

            if (periodic)
                _nextUi = now + UiInterval;

            periodic = false;
            _pendingUi.Clear();
        }

        if (!periodic)
            return;

        _nextUi = now + UiInterval;
        var query = EntityQueryEnumerator<DutyVehicleDriverSeatComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_ui.IsUiOpen(uid, DutyVehicleDriverUiKey.Key))
                PushState(uid);
        }
    }

    private void OnUiOpened(Entity<DutyVehicleDriverSeatComponent> ent, ref BoundUIOpenedEvent args)
    {
        PushState(ent);
    }

    private void OnAction(Entity<DutyVehicleDriverComponent> ent, ref DutyVehicleDriverActionEvent args)
    {
        if (!_actionBlocker.CanInteract(ent.Owner, ent.Comp.Seat))
            return;

        HandleButton(ent.Comp.Seat, ent.Owner, args.Button);
        args.Handled = true;
    }

    private void OnButton(Entity<DutyVehicleDriverSeatComponent> ent, ref DutyVehicleButtonMessage args)
    {
        if (!_actionBlocker.CanInteract(args.Actor, ent.Owner))
            return;

        HandleButton(ent.Owner, args.Actor, args.Button);
    }

    private void HandleButton(EntityUid seat, EntityUid user, DutyVehicleButton button)
    {
        if (TryGetVehicle(seat) is not { } veh)
            return;

        var drive = CompOrNull<DutyVehicleDriveComponent>(veh);
        var mover = CompOrNull<GridVehicleMoverComponent>(veh);

        switch (button)
        {
            case DutyVehicleButton.ToggleEngine:
                _engine.ToggleEngine(veh, user);
                break;

            case DutyVehicleButton.ToggleParkingBrake:
                if (drive != null)
                {
                    drive.ParkingBrake = !drive.ParkingBrake;
                    Dirty(veh.Owner, drive);
                    _popup.PopupEntity(
                        Loc.GetString(drive.ParkingBrake
                            ? "duty-svo-vehicle-popup-brake-on"
                            : "duty-svo-vehicle-popup-brake-off"),
                        user,
                        user);
                }
                break;

            case DutyVehicleButton.ToggleHeadlights:
                _engine.SetHeadlights(veh, !veh.Comp.HeadlightsOn);
                break;

            case DutyVehicleButton.ToggleGearbox:
                if (drive != null)
                {
                    drive.ManualGearbox = !drive.ManualGearbox;
                    Dirty(veh.Owner, drive);
                }
                break;

            case DutyVehicleButton.GearUp:
                if (drive != null && mover != null && DutyVehicleDrivetrain.TryManualShift(drive, mover.CurrentSpeed, 1))
                    Dirty(veh.Owner, drive);
                break;

            case DutyVehicleButton.GearDown:
                if (drive != null && mover != null && DutyVehicleDrivetrain.TryManualShift(drive, mover.CurrentSpeed, -1))
                    Dirty(veh.Owner, drive);
                break;

            case DutyVehicleButton.Horn:
                if (TryComp(veh, out VehicleSoundComponent? sound) && sound.HornSound != null)
                    _audio.PlayPvs(sound.HornSound, veh.Owner);
                break;

            case DutyVehicleButton.OpenPanel:
                _ui.OpenUi(seat, DutyVehicleDriverUiKey.Key, user);
                break;
        }

        _pendingUi.Add(seat);
    }

    private void PushState(EntityUid seat)
    {
        if (TryGetVehicle(seat) is not { } veh)
            return;

        var engine = veh.Comp;
        var integrityRatio = 1f;
        if (TryComp(veh, out HardpointIntegrityComponent? integrity) && integrity.MaxIntegrity > 0f)
            integrityRatio = Math.Clamp(integrity.Integrity / integrity.MaxIntegrity, 0f, 1f);

        var state = new DutyVehicleDriverUiState
        {
            Engine = engine.State,
            IgnitionOn = engine.IgnitionOn,
            HeadlightsOn = engine.HeadlightsOn,
            BatteryCharge = engine.BatteryCharge,
            CoolantTemp = engine.CoolantTemp,
            Fuel = engine.Fuel,
            FuelMax = engine.FuelMax,
            PowerFactor = engine.PowerFactor,
            IntegrityRatio = integrityRatio,
            Fault = engine.Fault,
            OverchargeActive = TryComp(veh, out VehicleOverchargeComponent? overcharge) &&
                               _timing.CurTime < overcharge.ActiveUntil,
        };

        if (TryComp(veh, out DutyVehicleDriveComponent? drive))
        {
            state.Gear = drive.Gear;
            state.Rpm = drive.Rpm;
            state.MaxRpm = drive.MaxRpm;
            state.ParkingBrake = drive.ParkingBrake;
            state.ManualGearbox = drive.ManualGearbox;
        }

        if (TryComp(veh, out GridVehicleMoverComponent? mover))
            state.SpeedKmh = MathF.Abs(mover.CurrentSpeed) * DutyVehicleDriveComponent.KmhPerTile;

        _ui.SetUiState(seat, DutyVehicleDriverUiKey.Key, state);
    }

    private Entity<DutyVehicleEngineComponent>? TryGetVehicle(EntityUid seat)
    {
        if (!_vehicle.TryGetVehicleFromInterior(seat, out var veh) ||
            !TryComp(veh, out DutyVehicleEngineComponent? engine))
            return null;

        return (veh.Value, engine);
    }
}
