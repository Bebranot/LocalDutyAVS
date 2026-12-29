// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Chat.Managers;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Chat;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Vehicle.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Duty.Tank.Notice;

/// <summary>
/// Серые подсказки в чат только экипажу танка: что сейчас происходит, что сломалось и что с этим делать.
/// Механика танка новая и многошаговая (пуск, прогрев, тормоз, узлы), без подсказок игроки не понимают, почему танк стоит.
/// Говорим только по переходам состояния и с паузой на ключ, чтобы не забивать чат.
/// </summary>
public sealed partial class DutyTankCrewNoticeSystem : EntitySystem
{
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan DefaultCooldown = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan InputHintCooldown = TimeSpan.FromSeconds(20);
    private static readonly Color NoticeColor = Color.FromHex("#9a9a9a");

    private const float FuelLowFraction = 0.15f;
    private const float BatteryLowCharge = 0.2f;

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<InputMoverComponent> _inputQuery;
    private readonly List<INetChannel> _clients = new();
    private TimeSpan _nextPoll;

    public override void Initialize()
    {
        _actorQuery = GetEntityQuery<ActorComponent>();
        _inputQuery = GetEntityQuery<InputMoverComponent>();

        SubscribeLocalEvent<DutyTankEngineStateChangedEvent>(OnEngineState);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);
    }

    #region Отправка

    /// <summary>Подсказка всем, кто внутри танка.</summary>
    public void NotifyCrew(EntityUid tank, string key, TimeSpan? cooldown = null, params (string, object)[] args)
    {
        if (!TryComp(tank, out VehicleInteriorComponent? interior) || interior.Passengers.Count == 0)
            return;

        if (!TryPassCooldown(tank, key, cooldown ?? DefaultCooldown))
            return;

        _clients.Clear();
        foreach (var passenger in interior.Passengers)
        {
            if (_actorQuery.TryComp(passenger, out var actor))
                _clients.Add(actor.PlayerSession.Channel);
        }

        if (_clients.Count == 0)
            return;

        var message = Loc.GetString(key, args);
        _chat.ChatMessageToMany(ChatChannel.Notifications, message, Wrap(message), EntityUid.Invalid, false, false, _clients, NoticeColor);
    }

    /// <summary>Подсказка одному члену экипажа (например, что делать на его месте).</summary>
    public void NotifyOne(EntityUid user, string key, params (string, object)[] args)
    {
        if (!_actorQuery.TryComp(user, out var actor))
            return;

        var message = Loc.GetString(key, args);
        _chat.ChatMessageToOne(ChatChannel.Notifications, message, Wrap(message), EntityUid.Invalid, false, actor.PlayerSession.Channel, NoticeColor);
    }

    private string Wrap(string message)
    {
        return Loc.GetString("duty-tank-notice-wrap", ("message", FormattedMessage.EscapeText(message)));
    }

    private bool TryPassCooldown(EntityUid tank, string key, TimeSpan cooldown)
    {
        var notice = EnsureComp<DutyTankCrewNoticeComponent>(tank);
        var now = _timing.CurTime;
        if (notice.Cooldowns.TryGetValue(key, out var next) && now < next)
            return false;

        notice.Cooldowns[key] = now + cooldown;
        return true;
    }

    #endregion

    #region События

    private void OnEngineState(ref DutyTankEngineStateChangedEvent args)
    {
        if (!TryComp(args.Tank, out DutyTankEngineComponent? engine))
            return;

        var notice = EnsureComp<DutyTankCrewNoticeComponent>(args.Tank);
        notice.LastState = args.New;

        switch (args.New)
        {
            case DutyTankEngineState.Cranking:
                NotifyCrew(args.Tank, "duty-tank-notice-cranking");
                break;
            case DutyTankEngineState.Running:
                notice.Warm = engine.CoolantTemp >= engine.ColdTemp;
                NotifyCrew(args.Tank, notice.Warm ? "duty-tank-notice-started" : "duty-tank-notice-started-cold");
                break;
            case DutyTankEngineState.Off when args.Old == DutyTankEngineState.Running &&
                                              args.Reason == DutyTankEngineChangeReason.Normal:
                NotifyCrew(args.Tank, "duty-tank-notice-stopped");
                break;
        }
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent args)
    {
        var name = Loc.GetString(ModuleNameKey(args.Module));

        if (args.Old > 0f && args.New <= 0f)
        {
            NotifyCrew(args.Tank, ModuleBrokenKey(args.Module), null, ("module", name));
            return;
        }

        if (args.Old <= 0f && args.New > 0f)
        {
            NotifyCrew(args.Tank, "duty-tank-notice-module-restored", null, ("module", name));
            return;
        }

        if (args.Old >= 50f && args.New < 50f)
            NotifyCrew(args.Tank, "duty-tank-notice-module-damaged", null, ("module", name));
    }

    private void OnFireChanged(ref DutyTankFireChangedEvent args)
    {
        NotifyCrew(args.Tank, args.OnFire ? "duty-tank-notice-fire" : "duty-tank-notice-fire-out");
    }

    private void OnCannonFired(ref DutyTankCannonFiredEvent args)
    {
        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(args.Cannon, ref ammo);
        if (ammo.Count > 0)
            return;

        NotifyCrew(args.Tank, "duty-tank-notice-shells-out", TimeSpan.FromSeconds(10), ("type", Name(args.Cannon)));
    }

    #endregion

    #region Опрос состояния

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextPoll)
            return;

        _nextPoll = now + PollInterval;

        var query = EntityQueryEnumerator<DutyTankEngineComponent, DutyTankDriveComponent, VehicleInteriorComponent>();
        while (query.MoveNext(out var uid, out var engine, out var drive, out var interior))
        {
            // Пустой танк: следить не за кем. Переходы, случившиеся без экипажа, никому не нужны.
            if (interior.Passengers.Count == 0)
                continue;

            var notice = EnsureComp<DutyTankCrewNoticeComponent>(uid);
            PollFault(uid, engine, notice);
            PollEngine(uid, engine, notice);
            PollDriverInput(uid, engine, drive, notice);
        }
    }

    private void PollFault(EntityUid tank, DutyTankEngineComponent engine, DutyTankCrewNoticeComponent notice)
    {
        if (engine.Fault == notice.LastFault)
            return;

        notice.LastFault = engine.Fault;
        if (engine.Fault != null && FaultHintKey(engine.Fault) is { } key)
            NotifyCrew(tank, key);
    }

    private void PollEngine(EntityUid tank, DutyTankEngineComponent engine, DutyTankCrewNoticeComponent notice)
    {
        if (engine.AutoStarting != notice.AutoStarting)
        {
            notice.AutoStarting = engine.AutoStarting;
            if (engine.AutoStarting)
                NotifyCrew(tank, "duty-tank-notice-autostart");
        }

        if (engine.EngineRunning && !notice.Warm && engine.CoolantTemp >= engine.ColdTemp)
        {
            notice.Warm = true;
            NotifyCrew(tank, "duty-tank-notice-warm");
        }
        else if (notice.Warm && engine.CoolantTemp < engine.ColdTemp - 10f)
        {
            notice.Warm = false;
        }

        if (!notice.Overheat && engine.CoolantTemp >= engine.OverheatTemp)
        {
            notice.Overheat = true;
            NotifyCrew(tank, "duty-tank-notice-overheat");
        }
        else if (notice.Overheat && engine.CoolantTemp < engine.OverheatTemp - 8f)
        {
            notice.Overheat = false;
            NotifyCrew(tank, "duty-tank-notice-cooled");
        }

        if (engine.FuelMax > 0f)
        {
            var fuel = engine.Fuel / engine.FuelMax;
            if (!notice.FuelLow && fuel > 0f && fuel < FuelLowFraction)
            {
                notice.FuelLow = true;
                NotifyCrew(tank, "duty-tank-notice-fuel-low", null, ("percent", (int) MathF.Round(fuel * 100f)));
            }
            else if (notice.FuelLow && fuel > FuelLowFraction + 0.1f)
            {
                notice.FuelLow = false;
            }
        }

        if (!notice.BatteryLow && engine.BatteryCharge < BatteryLowCharge)
        {
            notice.BatteryLow = true;
            NotifyCrew(tank, "duty-tank-notice-battery-low");
        }
        else if (notice.BatteryLow && engine.BatteryCharge > BatteryLowCharge + 0.15f)
        {
            notice.BatteryLow = false;
        }

        // Порог как у DutyTankEngineSystem.TdaMinTemp; про газ не говорим — на холостых ТДА не дымит и это очевидно.
        var tdaCold = engine.TdaOn && engine.EngineRunning && engine.CoolantTemp < 70f;
        if (tdaCold && !notice.TdaCold)
            NotifyCrew(tank, "duty-tank-notice-tda-cold");

        notice.TdaCold = tdaCold;
    }

    /// <summary>Мехвод жмёт газ, а танк не едет: объяснить почему.</summary>
    private void PollDriverInput(EntityUid tank, DutyTankEngineComponent engine, DutyTankDriveComponent drive, DutyTankCrewNoticeComponent notice)
    {
        if (!TryComp(tank, out VehicleComponent? vehicle) ||
            vehicle.Operator is not { } op ||
            !_inputQuery.TryComp(op, out var input))
        {
            return;
        }

        var buttons = input.HeldMoveButtons;
        if ((buttons & (MoveButtons.Up | MoveButtons.Down | MoveButtons.Left | MoveButtons.Right)) == 0)
            return;

        if (engine.State == DutyTankEngineState.Off && !engine.AutoStarting)
        {
            NotifyCrew(tank, "duty-tank-notice-need-start", InputHintCooldown);
            return;
        }

        if (!engine.EngineRunning)
            return;

        if (drive.ParkingBrake)
        {
            NotifyCrew(tank, "duty-tank-notice-parking-brake", InputHintCooldown);
            return;
        }

        var pedal = (buttons & (MoveButtons.Up | MoveButtons.Down)) != 0;
        if (drive.ManualGearbox && drive.Gear == 0 && pedal)
            NotifyCrew(tank, "duty-tank-notice-neutral", InputHintCooldown);
    }

    #endregion

    #region Ключи

    private static string ModuleNameKey(DutyTankModule module)
    {
        return module switch
        {
            DutyTankModule.Engine => "duty-tank-damage-module-engine",
            DutyTankModule.Transmission => "duty-tank-damage-module-transmission",
            DutyTankModule.Fuel => "duty-tank-damage-module-fuel",
            DutyTankModule.Battery => "duty-tank-damage-module-battery",
            DutyTankModule.TurretDrive => "duty-tank-damage-module-turretdrive",
            DutyTankModule.Autoloader => "duty-tank-damage-module-autoloader",
            DutyTankModule.Optics => "duty-tank-damage-module-optics",
            DutyTankModule.LeftTrack => "duty-tank-damage-module-lefttrack",
            DutyTankModule.RightTrack => "duty-tank-damage-module-righttrack",
            DutyTankModule.GunBreech => "duty-tank-damage-module-gunbreech",
            DutyTankModule.AmmoRack => "duty-tank-damage-module-ammorack",
            _ => "duty-tank-damage-module-righttrack",
        };
    }

    /// <summary>У каждого узла своё последствие и свой способ починки.</summary>
    private static string ModuleBrokenKey(DutyTankModule module)
    {
        return module switch
        {
            DutyTankModule.Engine => "duty-tank-notice-broken-engine",
            DutyTankModule.Transmission => "duty-tank-notice-broken-transmission",
            DutyTankModule.Fuel => "duty-tank-notice-broken-fuel",
            DutyTankModule.Battery => "duty-tank-notice-broken-battery",
            DutyTankModule.TurretDrive => "duty-tank-notice-broken-turretdrive",
            DutyTankModule.Autoloader => "duty-tank-notice-broken-autoloader",
            DutyTankModule.Optics => "duty-tank-notice-broken-optics",
            DutyTankModule.GunBreech => "duty-tank-notice-broken-gunbreech",
            DutyTankModule.AmmoRack => "duty-tank-notice-broken-ammorack",
            _ => "duty-tank-notice-broken-track",
        };
    }

    /// <summary>Неисправность на щитке → что сделать. Без подсказки — null (например, перегрев сообщается отдельно).</summary>
    private static string? FaultHintKey(string fault)
    {
        return fault switch
        {
            "duty-tank-fault-no-power" => "duty-tank-notice-fault-no-power",
            "duty-tank-fault-battery-low" => "duty-tank-notice-fault-battery-low",
            "duty-tank-fault-air-low" => "duty-tank-notice-fault-air-low",
            "duty-tank-fault-fuel-valve" => "duty-tank-notice-fault-fuel-valve",
            "duty-tank-fault-fuel-pump" => "duty-tank-notice-fault-fuel-pump",
            "duty-tank-fault-no-fuel" => "duty-tank-notice-fault-no-fuel",
            "duty-tank-fault-oil" => "duty-tank-notice-fault-oil",
            "duty-tank-fault-cold" => "duty-tank-notice-fault-cold",
            "duty-tank-fault-engine-dead" => "duty-tank-notice-fault-engine-dead",
            "duty-tank-fault-stalled" => "duty-tank-notice-fault-stalled",
            "duty-tank-fault-crash" => "duty-tank-notice-fault-crash",
            "duty-tank-fault-fire" => "duty-tank-notice-fault-fire",
            _ => null,
        };
    }

    #endregion
}
