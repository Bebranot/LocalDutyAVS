// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Duty.Tank.Notice;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Engine;

/// <summary>Место мехвода: щиток приборов, тумблеры, действия хотбара.</summary>
public sealed partial class DutyTankDriverSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private DutyTankEngineSystem _engine = default!;
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private DutyTankCrewNoticeSystem _notice = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private VehicleSystem _vehicle = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan UiInterval = TimeSpan.FromSeconds(0.2);
    private TimeSpan _nextUi;

    /// <summary>Кресла, которым после сообщения клиента надо обновить щиток: шлём не чаще раза за тик, а не на каждое сообщение.</summary>
    private readonly HashSet<EntityUid> _pendingUi = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankDriverSeatComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<DutyTankDriverSeatComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<DutyTankDriverComponent, DutyTankDriverActionEvent>(OnAction);
        SubscribeLocalEvent<DutyTankDriverComponent, ComponentShutdown>(OnDriverShutdown);

        Subs.BuiEvents<DutyTankDriverSeatComponent>(DutyTankDriverUiKey.Key,
            subs =>
            {
                subs.Event<DutyTankSwitchMessage>(OnSwitch);
                subs.Event<DutyTankButtonMessage>(OnButton);
                subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            });
    }

    private void OnStrapped(Entity<DutyTankDriverSeatComponent> ent, ref StrappedEvent args)
    {
        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) || !HasComp<DutyTankEngineComponent>(tank))
            return;

        var user = args.Buckle.Owner;
        var driver = EnsureComp<DutyTankDriverComponent>(user);
        driver.Seat = ent;
        driver.Tank = tank.Value;
        ClearActions(driver);
        foreach (var proto in ent.Comp.Actions)
        {
            if (_actions.AddAction(user, proto) is { } action)
                driver.Actions.Add(action);
        }

        _ui.OpenUi(ent.Owner, DutyTankDriverUiKey.Key, user);
        _notice.NotifyOne(user, "duty-tank-notice-role-driver");
    }

    private void OnUnstrapped(Entity<DutyTankDriverSeatComponent> ent, ref UnstrappedEvent args)
    {
        _ui.CloseUi(ent.Owner, DutyTankDriverUiKey.Key, args.Buckle.Owner);

        // Снимаем сразу, а не отложенно: при пересадке в тот же тик EnsureComp в OnStrapped вернул бы обречённый
        // компонент, и действия пропали бы. Чужое кресло не трогаем — компонент уже мог перейти к нему.
        if (TryComp(args.Buckle.Owner, out DutyTankDriverComponent? driver) && driver.Seat == ent.Owner)
            RemComp<DutyTankDriverComponent>(args.Buckle.Owner);
    }

    private void OnDriverShutdown(Entity<DutyTankDriverComponent> ent, ref ComponentShutdown args)
    {
        ClearActions(ent.Comp);
    }

    private void ClearActions(DutyTankDriverComponent driver)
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

            // Раз обновили сейчас — периодический проход их же не дублирует.
            if (periodic)
                _nextUi = now + UiInterval;

            periodic = false;
            _pendingUi.Clear();
        }

        if (!periodic)
            return;

        _nextUi = now + UiInterval;
        var query = EntityQueryEnumerator<DutyTankDriverSeatComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_ui.IsUiOpen(uid, DutyTankDriverUiKey.Key))
                PushState(uid);
        }
    }

    private void OnUiOpened(Entity<DutyTankDriverSeatComponent> ent, ref BoundUIOpenedEvent args)
    {
        PushState(ent);
    }

    private void PushState(EntityUid seat)
    {
        if (TryGetTank(seat) is not { } tank)
            return;

        var engine = tank.Comp;
        var state = new DutyTankDriverUiState
        {
            Engine = engine.State,
            AutoStarting = engine.AutoStarting,
            Powered = engine.Powered,
            BatteryOn = engine.BatteryOn,
            FuelValveOpen = engine.FuelValveOpen,
            FuelPumpOn = engine.FuelPumpOn,
            OilPumpOn = engine.OilPumpOn,
            HeaterOn = engine.HeaterOn,
            ApuOn = engine.ApuOn,
            TdaOn = engine.TdaOn,
            TdaActive = engine.TdaActive,
            BatteryCharge = engine.BatteryCharge,
            AirPressure = engine.AirPressure,
            FuelPressure = engine.FuelPressure,
            OilPressure = engine.OilPressure,
            CoolantTemp = engine.CoolantTemp,
            Fuel = engine.Fuel,
            FuelMax = engine.FuelMax,
            PowerFactor = engine.PowerFactor,
            Fault = engine.Fault,
            OverchargeActive = TryComp(tank, out VehicleOverchargeComponent? overcharge) &&
                               _timing.CurTime < overcharge.ActiveUntil,
        };

        if (TryComp(tank, out DutyTankDriveComponent? drive))
        {
            state.Gear = drive.Gear;
            state.Rpm = drive.Rpm;
            state.MaxRpm = drive.MaxRpm;
            state.ParkingBrake = drive.ParkingBrake;
            state.ManualGearbox = drive.ManualGearbox;
        }

        if (TryComp(tank, out GridVehicleMoverComponent? mover))
            state.SpeedKmh = MathF.Abs(mover.CurrentSpeed) * DutyTankDriveComponent.KmhPerTile;

        if (TryComp(tank, out DutyTankModulesComponent? modules))
        {
            state.Modules = new Dictionary<DutyTankModule, float>(modules.Health);

            // Заглушённая ЭМИ электроника на панели мехвода — как неработающая.
            foreach (var module in DutyTankModulesSystem.EmpModules)
            {
                if (_modules.IsEmpDisabled(tank, module, modules))
                    state.Modules[module] = 0f;
            }

            state.OnFire = modules.OnFire;
            state.ExtinguisherCharges = modules.ExtinguisherCharges;
        }

        _ui.SetUiState(seat, DutyTankDriverUiKey.Key, state);
    }

    private Entity<DutyTankEngineComponent>? TryGetTank(EntityUid seat)
    {
        if (!_vehicle.TryGetVehicleFromInterior(seat, out var tank) || !TryComp(tank, out DutyTankEngineComponent? engine))
            return null;

        return (tank.Value, engine);
    }

    /// <summary>Щитком управляет только тот, кто сидит в кресле: UI-сообщения приходят и от стоящих рядом.</summary>
    private bool IsDriver(EntityUid user, EntityUid seat)
    {
        return TryComp(user, out DutyTankDriverComponent? driver) && driver.Seat == seat;
    }

    /// <summary>Водитель в кресле и способен действовать (не мёртв, не в крите, не связан): CanInteract это покрывает.</summary>
    private bool CanOperate(EntityUid user, EntityUid seat)
    {
        return IsDriver(user, seat) && _actionBlocker.CanInteract(user, seat);
    }

    private bool? GetSwitch(Entity<DutyTankEngineComponent> tank, DutyTankSwitch which)
    {
        var engine = tank.Comp;
        return which switch
        {
            DutyTankSwitch.Battery => engine.BatteryOn,
            DutyTankSwitch.FuelValve => engine.FuelValveOpen,
            DutyTankSwitch.FuelPump => engine.FuelPumpOn,
            DutyTankSwitch.OilPump => engine.OilPumpOn,
            DutyTankSwitch.Heater => engine.HeaterOn,
            DutyTankSwitch.Apu => engine.ApuOn,
            DutyTankSwitch.Tda => engine.TdaOn,
            DutyTankSwitch.ParkingBrake => CompOrNull<DutyTankDriveComponent>(tank)?.ParkingBrake,
            DutyTankSwitch.ManualGearbox => CompOrNull<DutyTankDriveComponent>(tank)?.ManualGearbox,
            _ => null,
        };
    }

    private void OnSwitch(Entity<DutyTankDriverSeatComponent> ent, ref DutyTankSwitchMessage args)
    {
        if (!CanOperate(args.Actor, ent) || TryGetTank(ent) is not { } tank)
            return;

        // Повтор того же значения — пустой спам от клиента (или лаг двойного клика): ни Dirty, ни попапа.
        if (GetSwitch(tank, args.Switch) == args.On)
            return;

        SetSwitch(tank, args.Switch, args.On, args.Actor);
        _pendingUi.Add(ent);
    }

    private void OnButton(Entity<DutyTankDriverSeatComponent> ent, ref DutyTankButtonMessage args)
    {
        if (!CanOperate(args.Actor, ent) || TryGetTank(ent) is not { } tank)
            return;

        Press(tank, args.Button, args.Actor, ent);
        _pendingUi.Add(ent);
    }

    private void OnAction(Entity<DutyTankDriverComponent> ent, ref DutyTankDriverActionEvent args)
    {
        if (args.Handled || !TryComp(ent.Comp.Tank, out DutyTankEngineComponent? engine))
            return;

        args.Handled = true;
        Press((ent.Comp.Tank, engine), args.Button, ent, ent.Comp.Seat);
    }

    public void SetSwitch(Entity<DutyTankEngineComponent> tank, DutyTankSwitch which, bool on, EntityUid user)
    {
        var engine = tank.Comp;
        switch (which)
        {
            case DutyTankSwitch.Battery:
                engine.BatteryOn = on;
                break;
            case DutyTankSwitch.FuelValve:
                engine.FuelValveOpen = on;
                break;
            case DutyTankSwitch.FuelPump:
                engine.FuelPumpOn = on;
                break;
            case DutyTankSwitch.OilPump:
                engine.OilPumpOn = on;
                break;
            case DutyTankSwitch.Heater:
                engine.HeaterOn = on;
                break;
            case DutyTankSwitch.Apu:
                // ДГУ сама заводится от батарей, а без топлива заглохнет на следующем такте.
                if (on && !engine.Powered)
                {
                    engine.Fault = "duty-tank-fault-no-power";
                    break;
                }

                engine.ApuOn = on;
                break;
            case DutyTankSwitch.Tda:
                engine.TdaOn = on;
                var tda = on
                    ? engine.EngineRunning && engine.CoolantTemp >= 60f ? "duty-tank-popup-tda-on" : "duty-tank-popup-tda-cold"
                    : "duty-tank-popup-tda-off";
                _popup.PopupCursor(Loc.GetString(tda), user);
                break;
            case DutyTankSwitch.ParkingBrake when TryComp(tank, out DutyTankDriveComponent? drive):
                drive.ParkingBrake = on;
                Dirty(tank, drive);
                _popup.PopupCursor(Loc.GetString(on ? "duty-tank-popup-parking-on" : "duty-tank-popup-parking-off"), user);
                break;
            case DutyTankSwitch.ManualGearbox when TryComp(tank, out DutyTankDriveComponent? drive):
                drive.ManualGearbox = on;
                Dirty(tank, drive);
                _popup.PopupCursor(Loc.GetString(on ? "duty-tank-popup-gearbox-manual" : "duty-tank-popup-gearbox-auto"), user);
                break;
        }

        Dirty(tank);
    }

    public void Press(Entity<DutyTankEngineComponent> tank, DutyTankButton button, EntityUid user, EntityUid seat)
    {
        var engine = tank.Comp;
        switch (button)
        {
            case DutyTankButton.StartElectric:
                _engine.TryCrank(tank, DutyTankStarter.Electric, user);
                break;
            case DutyTankButton.StartAir:
                _engine.TryCrank(tank, DutyTankStarter.Air, user);
                break;
            case DutyTankButton.StartCombined:
                _engine.TryCrank(tank, DutyTankStarter.Combined, user);
                break;
            case DutyTankButton.AutoStart:
                _popup.PopupCursor(Loc.GetString("duty-tank-popup-autostart"), user);
                _engine.StartAuto(tank);
                break;
            case DutyTankButton.Stop:
                _engine.Stop(tank, user);
                break;
            case DutyTankButton.ToggleEngine:
                if (engine.State == DutyTankEngineState.Off && !engine.AutoStarting)
                    goto case DutyTankButton.AutoStart;

                _engine.Stop(tank, user);
                break;
            case DutyTankButton.GearUp:
            case DutyTankButton.GearDown:
                ShiftManual(tank, button == DutyTankButton.GearUp ? 1 : -1, user);
                break;
            case DutyTankButton.Extinguisher:
                var ev = new DutyTankExtinguishRequestEvent(user);
                RaiseLocalEvent(tank, ref ev);
                break;
            case DutyTankButton.ToggleParkingBrake when TryComp(tank, out DutyTankDriveComponent? drive):
                SetSwitch(tank, DutyTankSwitch.ParkingBrake, !drive.ParkingBrake, user);
                break;
            case DutyTankButton.ToggleGearbox when TryComp(tank, out DutyTankDriveComponent? drive):
                SetSwitch(tank, DutyTankSwitch.ManualGearbox, !drive.ManualGearbox, user);
                break;
            case DutyTankButton.ToggleTda:
                SetSwitch(tank, DutyTankSwitch.Tda, !engine.TdaOn, user);
                break;
            case DutyTankButton.OpenPanel:
                if (_ui.IsUiOpen(seat, DutyTankDriverUiKey.Key, user))
                    _ui.CloseUi(seat, DutyTankDriverUiKey.Key, user);
                else
                    _ui.OpenUi(seat, DutyTankDriverUiKey.Key, user);

                break;
        }
    }

    private void ShiftManual(EntityUid tank, int delta, EntityUid user)
    {
        if (!TryComp(tank, out DutyTankDriveComponent? drive) || !TryComp(tank, out GridVehicleMoverComponent? mover))
            return;

        if (!drive.ManualGearbox)
        {
            _popup.PopupCursor(Loc.GetString("duty-tank-popup-gear-auto"), user);
            return;
        }

        if (!DutyTankDrivetrain.TryManualShift(drive, mover.CurrentSpeed, delta))
        {
            _popup.PopupCursor(Loc.GetString("duty-tank-popup-gear-blocked"), user);
            return;
        }

        Dirty(tank, drive);
    }
}
