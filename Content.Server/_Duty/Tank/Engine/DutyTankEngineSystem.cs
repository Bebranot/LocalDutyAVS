// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Duty.Tank.Notice;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Engine;

/// <summary>
/// Двигатель, топливо, бортовая сеть. Пуск честный: батареи → кран → БЦН → МЗН до давления масла → стартёр;
/// автопуск делает то же сам, но медленнее опытного мехвода.
/// </summary>
public sealed partial class DutyTankEngineSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private DutyTankCrewNoticeSystem _notice = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;
    [Dependency] private IGameTiming _timing = default!;

    public static readonly ProtoId<ReagentPrototype> FuelReagent = "WeldingFuel";

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan AutoStepDelay = TimeSpan.FromSeconds(0.7);
    private static readonly TimeSpan AutoOilTimeout = TimeSpan.FromSeconds(8);

    private const float MaxAir = 150f;
    private const float StartOilPressure = 2f;
    private const float StartFuelPressure = 0.25f;
    private const float MinBattery = 0.02f;
    private const float HotStopTemp = 100f;
    // ТДА парит соляркой на выпускном коллекторе — дым идёт только с горячего мотора под нагрузкой.
    private const float TdaMinTemp = 70f;
    private const float TdaMinThrottle = 0.2f;
    private const float StallCrashSpeed = 5f;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankEngineComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DutyTankEngineComponent, DutyTankStalledEvent>(OnStalled);
        SubscribeLocalEvent<DutyTankEngineComponent, DutyTankCrashedEvent>(OnCrashed);
    }

    private void OnMapInit(Entity<DutyTankEngineComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.CoolantTemp = GetAmbient(ent);
        ReadFuel(ent, out _);
        Dirty(ent);
    }

    private void OnStalled(Entity<DutyTankEngineComponent> ent, ref DutyTankStalledEvent args)
    {
        if (!ent.Comp.EngineRunning)
            return;

        ent.Comp.Fault = "duty-tank-fault-stalled";
        ent.Comp.TdaOn = false;
        SetState(ent, DutyTankEngineState.Off, DutyTankEngineChangeReason.Stalled);
    }

    private void OnCrashed(Entity<DutyTankEngineComponent> ent, ref DutyTankCrashedEvent args)
    {
        // Удар на ходу через трансмиссию душит дизель.
        if (MathF.Abs(args.Speed) < StallCrashSpeed || !ent.Comp.EngineRunning)
            return;

        ent.Comp.Fault = "duty-tank-fault-crash";
        ent.Comp.TdaOn = false;
        SetState(ent, DutyTankEngineState.Off, DutyTankEngineChangeReason.Stalled);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DutyTankEngineComponent>();
        while (query.MoveNext(out var uid, out var engine))
        {
            if (now < engine.NextUpdate)
                continue;

            engine.NextUpdate = now + UpdateInterval;
            UpdateEngine((uid, engine), (float) UpdateInterval.TotalSeconds, now);
        }
    }

    private void UpdateEngine(Entity<DutyTankEngineComponent> ent, float dt, TimeSpan now)
    {
        var engine = ent.Comp;
        var drive = CompOrNull<DutyTankDriveComponent>(ent);
        var modules = CompOrNull<DutyTankModulesComponent>(ent);
        var health = _modules.GetFraction(ent, DutyTankModule.Engine, modules);
        var hasFuel = ReadFuel(ent, out var quality);
        var rpm = drive?.Rpm ?? 0f;
        var throttle = drive?.Throttle ?? 0f;
        var load = throttle * Math.Clamp(rpm / 2000f, 0f, 1.1f);
        var overcharged = TryComp(ent, out VehicleOverchargeComponent? overcharge) && now < overcharge.ActiveUntil;

        UpdatePower(ent, modules, hasFuel, dt);
        UpdatePressures(engine, rpm, hasFuel, dt);
        UpdateTemperature(ent, modules, health, load, hasFuel, overcharged, dt);

        if (engine.State == DutyTankEngineState.Cranking && now >= engine.CrankEnd)
            FinishCrank(ent, modules, health, hasFuel);

        if (engine.EngineRunning)
            UpdateRunning(ent, drive, health, rpm, throttle, hasFuel, dt);

        if (engine.AutoStarting)
            UpdateAutoStart(ent, now);

        BurnFuel(ent, modules, load, hasFuel, dt);

        engine.TdaActive = engine.TdaOn && engine.EngineRunning && hasFuel &&
                           engine.CoolantTemp >= TdaMinTemp && throttle >= TdaMinThrottle;
        engine.PowerFactor = GetPowerFactor(engine, health, quality, modules?.OnFire == true);

        // Плавные значения гоним клиенту только при заметном сдвиге относительно ушедшего: иначе Dirty 5 раз в секунду впустую.
        // Если значение застряло внутри порога (бак 599.6 при отправленных 600), раз в секунду досылаем точное.
        var changed = IsChanged(engine);
        if (!changed && !engine.Sent.Equals(MakeSent(engine)) && ++engine.StaleUpdates >= 5)
            changed = true;

        if (changed)
        {
            engine.Sent = MakeSent(engine);
            engine.StaleUpdates = 0;
            Dirty(ent);
        }
    }

    private static int GetFlags(DutyTankEngineComponent e)
    {
        var f = 0;
        if (e.BatteryOn) f |= 1;
        if (e.FuelValveOpen) f |= 2;
        if (e.FuelPumpOn) f |= 4;
        if (e.OilPumpOn) f |= 8;
        if (e.HeaterOn) f |= 16;
        if (e.ApuOn) f |= 32;
        if (e.TdaOn) f |= 64;
        if (e.AutoStarting) f |= 128;
        if (e.Powered) f |= 256;
        if (e.TdaActive) f |= 512;
        f |= (int) e.State << 10;
        f |= (int) e.Starter << 12;
        return f;
    }

    private static DutyTankEngineSent MakeSent(DutyTankEngineComponent e)
    {
        return new DutyTankEngineSent
        {
            Battery = e.BatteryCharge,
            Air = e.AirPressure,
            FuelPressure = e.FuelPressure,
            OilPressure = e.OilPressure,
            Temp = e.CoolantTemp,
            Fuel = e.Fuel,
            Power = e.PowerFactor,
            Flags = GetFlags(e),
            Fault = e.Fault,
        };
    }

    private static bool IsChanged(DutyTankEngineComponent e)
    {
        var s = e.Sent;
        return s.Flags != GetFlags(e) ||
               s.Fault != e.Fault ||
               MathF.Abs(s.Battery - e.BatteryCharge) >= 0.01f ||
               MathF.Abs(s.Air - e.AirPressure) >= 0.5f ||
               MathF.Abs(s.FuelPressure - e.FuelPressure) >= 0.05f ||
               MathF.Abs(s.OilPressure - e.OilPressure) >= 0.1f ||
               MathF.Abs(s.Temp - e.CoolantTemp) >= 0.5f ||
               MathF.Abs(s.Fuel - e.Fuel) >= 0.5f ||
               MathF.Abs(s.Power - e.PowerFactor) >= 0.01f;
    }

    private void UpdatePower(Entity<DutyTankEngineComponent> ent, DutyTankModulesComponent? modules, bool hasFuel, float dt)
    {
        var engine = ent.Comp;
        if (engine.ApuOn && !hasFuel)
            engine.ApuOn = false;

        var drain = 0f;
        if (engine.BatteryOn)
            drain += 0.0005f;
        if (engine.FuelPumpOn)
            drain += 0.0005f;
        if (engine.OilPumpOn)
            drain += 0.001f;
        if (engine.HeaterOn)
            drain += 0.001f;

        var charge = 0f;
        if (engine.EngineRunning)
            charge += 0.01f;
        if (engine.ApuOn)
            charge += 0.006f;

        // Отключённая батарея не разряжается и не заряжается.
        // Ёмкость — по физическому состоянию АКБ, а не по GetFraction: тот под ЭМИ отдаёт 0 и стёр бы заряд насовсем.
        var battery = _modules.GetHealth(ent, DutyTankModule.Battery, modules) / DutyTankModulesComponent.MaxHealth;
        var batteryEmp = _modules.IsEmpDisabled(ent, DutyTankModule.Battery, modules);
        if (engine.BatteryOn && !batteryEmp)
            engine.BatteryCharge += (charge - drain) * dt;

        engine.BatteryCharge = Math.Clamp(engine.BatteryCharge, 0f, battery);
        // Под ЭМИ заряд цел, но АКБ не отдаёт ток: без двигателя или ВСУ танк обесточен до конца импульса.
        engine.Powered = engine.EngineRunning ||
                         engine.ApuOn ||
                         engine.BatteryOn && !batteryEmp && engine.BatteryCharge > MinBattery;

        if (engine.EngineRunning)
            engine.AirPressure = MathF.Min(MaxAir, engine.AirPressure + 0.6f * dt);
    }

    private static void UpdatePressures(DutyTankEngineComponent engine, float rpm, bool hasFuel, float dt)
    {
        var fuelTarget = 0f;
        if (engine.FuelValveOpen && hasFuel)
        {
            if (engine.FuelPumpOn && engine.Powered)
                fuelTarget = 0.65f;
            else if (engine.EngineRunning || engine.State == DutyTankEngineState.Cranking)
                fuelTarget = 0.5f; // ТНВД на валу дизеля тянет и без БЦН — и при прокрутке стартёром, поэтому воздухом заводится и на севших АКБ
        }

        engine.FuelPressure = Approach(engine.FuelPressure, fuelTarget, 0.35f * dt);

        float oilTarget;
        float oilRate;
        if (engine.EngineRunning)
        {
            var hot = Math.Clamp((engine.CoolantTemp - 90f) / 40f, 0f, 1f);
            oilTarget = 4f + 5f * Math.Clamp(rpm / 2000f, 0f, 1f) - 2f * hot;
            oilRate = 4f;
        }
        else if (engine.OilPumpOn && engine.Powered)
        {
            oilTarget = 3.5f;
            oilRate = engine.CoolantTemp < 10f ? 0.5f : 0.9f; // загустевшее масло качается дольше
        }
        else
        {
            oilTarget = 0f;
            oilRate = 0.6f;
        }

        engine.OilPressure = Approach(engine.OilPressure, oilTarget, oilRate * dt);
    }

    private void UpdateTemperature(
        Entity<DutyTankEngineComponent> ent,
        DutyTankModulesComponent? modules,
        float health,
        float load,
        bool hasFuel,
        bool overcharged,
        float dt)
    {
        var engine = ent.Comp;
        float target;
        float rate;

        if (engine.EngineRunning)
        {
            target = 75f + 27f * load + (1f - health) * 30f;
            if (overcharged)
                target += 25f;

            rate = 0.02f;
        }
        else if (engine.HeaterOn && engine.Powered && hasFuel)
        {
            target = 65f;
            rate = 0.02f;
        }
        else
        {
            target = GetAmbient(ent);
            rate = 0.002f;
        }

        if (modules?.OnFire == true)
        {
            target = MathF.Max(target, 100f) + 25f;
            rate = 0.03f;
        }

        engine.CoolantTemp = Math.Clamp(engine.CoolantTemp + (target - engine.CoolantTemp) * rate * dt, -60f, engine.MaxTemp);
    }

    private void UpdateRunning(
        Entity<DutyTankEngineComponent> ent,
        DutyTankDriveComponent? drive,
        float health,
        float rpm,
        float throttle,
        bool hasFuel,
        float dt)
    {
        var engine = ent.Comp;

        if (health <= 0f)
        {
            engine.Fault = "duty-tank-fault-engine-dead";
            SetState(ent, DutyTankEngineState.Off, DutyTankEngineChangeReason.Broken);
            return;
        }

        if (!hasFuel || engine.FuelPressure < 0.05f)
        {
            engine.Fault = hasFuel ? "duty-tank-fault-fuel-valve" : "duty-tank-fault-no-fuel";
            SetState(ent, DutyTankEngineState.Off, DutyTankEngineChangeReason.NoFuel);
            return;
        }

        // Пуск на сухую уже отыгран уроном, давление поднялось — не держать лампу «масло» до остановки
        if (engine.Fault == "duty-tank-fault-oil" && engine.OilPressure >= StartOilPressure)
            engine.Fault = null;

        var wear = 0f;
        if (engine.CoolantTemp > engine.OverheatTemp)
        {
            wear += (engine.CoolantTemp - engine.OverheatTemp) * 0.05f;
            engine.Fault = "duty-tank-fault-overheat";
            engine.OverheatWarned = true;
        }
        else if (engine.OverheatWarned && engine.CoolantTemp < engine.OverheatTemp - 5f)
        {
            engine.OverheatWarned = false;
            if (engine.Fault == "duty-tank-fault-overheat")
                engine.Fault = null;
        }

        // Крутить холодный дизель под нагрузкой — убивать его.
        if (engine.CoolantTemp < 40f && rpm > 1600f && throttle > 0.6f)
            wear += 0.4f;

        if (drive != null && rpm > drive.MaxRpm + 50f)
            wear += 1f;

        // Износ копим и применяем пачкой от 1 HP: иначе модуль и его событие дёргаются каждые 0.2 с.
        engine.PendingWear += wear * dt;
        if (engine.PendingWear >= 1f)
            FlushWear(ent);
    }

    private void FlushWear(Entity<DutyTankEngineComponent> ent)
    {
        var wear = ent.Comp.PendingWear;
        if (wear <= 0f)
            return;

        ent.Comp.PendingWear = 0f;
        _modules.Damage(ent, DutyTankModule.Engine, wear);
    }

    private void BurnFuel(Entity<DutyTankEngineComponent> ent, DutyTankModulesComponent? modules, float load, bool hasFuel, float dt)
    {
        if (!hasFuel)
            return;

        var engine = ent.Comp;
        var rate = 0f;
        if (engine.EngineRunning)
            rate += engine.IdleFuelRate + (engine.FullFuelRate - engine.IdleFuelRate) * Math.Clamp(load, 0f, 1f);
        if (engine.ApuOn)
            rate += 0.02f;
        if (engine.HeaterOn && engine.Powered && !engine.EngineRunning)
            rate += 0.02f;
        if (engine.TdaActive)
            rate += 0.15f;

        // Пробитый бак подтекает.
        var tank = _modules.GetFraction(ent, DutyTankModule.Fuel, modules);
        if (tank < 0.5f)
            rate += (0.5f - tank) * 2f;

        engine.FuelDebt += rate * dt;
        if (engine.FuelDebt < 0.1f || GetFuelSolution(ent) is not { } soln)
            return;

        _solution.SplitSolution(soln, FixedPoint2.New(engine.FuelDebt));
        engine.FuelDebt = 0f;
    }

    private static float GetPowerFactor(DutyTankEngineComponent engine, float health, float quality, bool fire)
    {
        var power = quality;
        if (engine.CoolantTemp < engine.ColdTemp)
            power *= 0.55f + 0.45f * Math.Clamp(engine.CoolantTemp / engine.ColdTemp, 0f, 1f);
        else if (engine.CoolantTemp > engine.OverheatTemp)
            power *= 1f - 0.5f * Math.Clamp((engine.CoolantTemp - engine.OverheatTemp) / (engine.MaxTemp - engine.OverheatTemp), 0f, 1f);

        if (health < 0.5f)
            power *= 0.4f + 1.2f * health;

        if (fire)
            power *= 0.8f;

        return Math.Clamp(power, 0.1f, 1f);
    }

    #region Пуск и останов

    /// <summary>Нажать стартёр. False — не хватает энергии или двигатель уже занят.</summary>
    public bool TryCrank(Entity<DutyTankEngineComponent> ent, DutyTankStarter starter, EntityUid? user = null)
    {
        var engine = ent.Comp;
        if (engine.State != DutyTankEngineState.Off)
            return false;

        if (!_modules.IsWorking(ent, DutyTankModule.Engine))
            return Fail(ent, "duty-tank-fault-engine-dead", user);

        if (TryComp(ent, out DutyTankModulesComponent? modules) && modules.OnFire)
            return Fail(ent, "duty-tank-fault-fire", user);

        var battery = starter switch
        {
            DutyTankStarter.Electric => 0.18f,
            DutyTankStarter.Combined => 0.1f,
            _ => 0f,
        };

        var air = starter switch
        {
            DutyTankStarter.Air => 35f,
            DutyTankStarter.Combined => 25f,
            _ => 0f,
        };

        // Под ЭМИ АКБ ток не отдаёт — электростартер не крутит; воздушный пуск по-прежнему возможен.
        if (battery > 0f && (!engine.BatteryOn || _modules.IsEmpDisabled(ent, DutyTankModule.Battery)))
            return Fail(ent, "duty-tank-fault-no-power", user);

        // Запас на питание насосов во время прокрутки: впритык батарея сядет посреди пуска.
        if (battery > 0f && engine.BatteryCharge < battery + 0.05f)
            return Fail(ent, "duty-tank-fault-battery-low", user);

        if (engine.AirPressure < air)
            return Fail(ent, "duty-tank-fault-air-low", user);

        engine.BatteryCharge -= battery;
        engine.AirPressure -= air;
        engine.Starter = starter;
        engine.Fault = null;
        engine.CrankEnd = _timing.CurTime +
                          TimeSpan.FromSeconds(engine.CrankTime * (starter == DutyTankStarter.Combined ? 0.7f : 1f));
        SetState(ent, DutyTankEngineState.Cranking, DutyTankEngineChangeReason.Normal);
        return true;
    }

    private void FinishCrank(Entity<DutyTankEngineComponent> ent, DutyTankModulesComponent? modules, float health, bool hasFuel)
    {
        var engine = ent.Comp;
        string? fault = null;

        if (health <= 0f)
            fault = "duty-tank-fault-engine-dead";
        else if (modules?.OnFire == true)
            fault = "duty-tank-fault-fire";
        else if (!hasFuel)
            fault = "duty-tank-fault-no-fuel";
        else if (!engine.FuelValveOpen)
            fault = "duty-tank-fault-fuel-valve";
        else if (engine.FuelPressure < StartFuelPressure)
            fault = "duty-tank-fault-fuel-pump";
        else if (engine.CoolantTemp < (engine.Starter == DutyTankStarter.Combined ? -15f : 5f))
            fault = "duty-tank-fault-cold";

        if (fault != null)
        {
            engine.Fault = fault;
            engine.AutoStarting = false;
            SetState(ent, DutyTankEngineState.Off, DutyTankEngineChangeReason.StartFailed);
            return;
        }

        // Пуск на сухую заводится, но задирает вкладыши.
        if (engine.OilPressure < StartOilPressure)
        {
            engine.Fault = "duty-tank-fault-oil";
            _modules.Damage(ent, DutyTankModule.Engine, 15f, modules);
            // Неисправность «масло» снимается через секунду, опрос подсказок её проглатывает — говорим сразу.
            _notice.NotifyCrew(ent, "duty-tank-notice-fault-oil", TimeSpan.FromSeconds(5));
        }

        SetState(ent, DutyTankEngineState.Running, DutyTankEngineChangeReason.Normal);
    }

    public void StartAuto(Entity<DutyTankEngineComponent> ent)
    {
        if (ent.Comp.State != DutyTankEngineState.Off || ent.Comp.AutoStarting)
            return;

        ent.Comp.AutoStarting = true;
        ent.Comp.AutoStep = 0;
        ent.Comp.AutoNext = _timing.CurTime;
        ent.Comp.Fault = null;
    }

    private void UpdateAutoStart(Entity<DutyTankEngineComponent> ent, TimeSpan now)
    {
        var engine = ent.Comp;
        if (engine.EngineRunning)
        {
            engine.AutoStarting = false;
            engine.OilPumpOn = false;
            return;
        }

        if (now < engine.AutoNext || engine.State == DutyTankEngineState.Cranking)
            return;

        engine.AutoNext = now + AutoStepDelay;
        switch (engine.AutoStep++)
        {
            case 0:
                engine.BatteryOn = true;
                break;
            case 1:
                engine.FuelValveOpen = true;
                break;
            case 2:
                engine.FuelPumpOn = true;
                break;
            case 3:
                engine.OilPumpOn = true;
                engine.AutoOilDeadline = now + AutoOilTimeout;
                break;
            case 4:
                // Ждём масло; без питания МЗН его не даст — по таймауту пробуем воздух.
                if (engine.OilPressure < StartOilPressure + 0.5f && now < engine.AutoOilDeadline)
                    engine.AutoStep = 4;

                break;
            default:
                var starter = engine.BatteryCharge >= 0.25f
                    ? engine.CoolantTemp < 5f ? DutyTankStarter.Combined : DutyTankStarter.Electric
                    : DutyTankStarter.Air;
                if (!TryCrank(ent, starter))
                    engine.AutoStarting = false;

                break;
        }
    }

    /// <summary>Заглушить. Прерывает и прокрутку, и автопуск.</summary>
    public void Stop(Entity<DutyTankEngineComponent> ent, EntityUid? user = null)
    {
        ent.Comp.AutoStarting = false;
        if (ent.Comp.State == DutyTankEngineState.Off)
            return;

        // Горячий дизель глушат после холостого хода, иначе закипает рубашка.
        if (ent.Comp.EngineRunning && ent.Comp.CoolantTemp > HotStopTemp)
        {
            _modules.Damage(ent, DutyTankModule.Engine, 4f);
            if (user != null)
                _popup.PopupCursor(Loc.GetString("duty-tank-popup-hot-stop"), user.Value, PopupType.MediumCaution);
        }

        ent.Comp.Fault = null;
        ent.Comp.TdaOn = false;
        SetState(ent, DutyTankEngineState.Off, DutyTankEngineChangeReason.Normal);
    }

    /// <summary>Мгновенный пуск прогретого двигателя: админ-команды, тесты.</summary>
    public void ForceRunning(Entity<DutyTankEngineComponent> ent)
    {
        ent.Comp.BatteryOn = true;
        ent.Comp.FuelValveOpen = true;
        ent.Comp.FuelPumpOn = true;
        ent.Comp.FuelPressure = 0.65f;
        ent.Comp.OilPressure = 6f;
        ent.Comp.CoolantTemp = ent.Comp.NormalTemp;
        ent.Comp.AutoStarting = false;
        ent.Comp.Powered = true;
        ent.Comp.PowerFactor = 1f;
        // Если уже Running, SetState выходит рано без Dirty — поля синхронизируем сами.
        Dirty(ent);
        SetState(ent, DutyTankEngineState.Running, DutyTankEngineChangeReason.Normal);
    }

    private bool Fail(Entity<DutyTankEngineComponent> ent, string fault, EntityUid? user)
    {
        ent.Comp.Fault = fault;
        Dirty(ent);
        if (user != null)
            _popup.PopupCursor(Loc.GetString(fault), user.Value, PopupType.SmallCaution);

        return false;
    }

    private void SetState(Entity<DutyTankEngineComponent> ent, DutyTankEngineState state, DutyTankEngineChangeReason reason)
    {
        var old = ent.Comp.State;
        if (old == state)
            return;

        // Смена состояния — досыпаем накопленный износ, чтобы он не пропал.
        FlushWear(ent);
        ent.Comp.State = state;
        Dirty(ent);

        var ev = new DutyTankEngineStateChangedEvent(ent, old, state, reason);
        RaiseLocalEvent(ent, ref ev, true);

        if (reason is DutyTankEngineChangeReason.Normal || ent.Comp.Fault == null)
            return;

        if (TryComp(ent, out VehicleComponent? vehicle) && vehicle.Operator is { } driver)
            _popup.PopupCursor(Loc.GetString(ent.Comp.Fault), driver, PopupType.MediumCaution);
    }

    #endregion

    #region Топливо

    public Entity<SolutionComponent>? GetFuelSolution(Entity<DutyTankEngineComponent> ent)
    {
        return _solution.TryGetSolution(ent.Owner, ent.Comp.FuelSolution, out var soln) ? soln : null;
    }

    /// <param name="quality">Доля горючего в баке: воду и прочее дизель тоже засосёт.</param>
    private bool ReadFuel(Entity<DutyTankEngineComponent> ent, out float quality)
    {
        quality = 1f;
        if (GetFuelSolution(ent) is not { } soln)
            return true; // бака нет в прототипе — двигатель считаем вечным

        var solution = soln.Comp.Solution;
        ent.Comp.FuelMax = solution.MaxVolume.Float();
        ent.Comp.Fuel = solution.GetTotalPrototypeQuantity(FuelReagent).Float();
        var total = solution.Volume.Float();
        if (total > 0f)
            quality = Math.Clamp(ent.Comp.Fuel / total, 0f, 1f);

        return ent.Comp.Fuel > 0.05f && quality > 0.4f;
    }

    #endregion

    private float GetAmbient(EntityUid uid)
    {
        var mixture = _atmosphere.GetContainingMixture(uid, false, false);
        // Без воздуха нет конвекции, МТО остывает медленно: держим как холодный ангар — электростартёром
        // уже не завести, комбинированным можно. Иначе танк на открытом космосе не завёлся бы вовсе.
        return mixture == null || mixture.TotalMoles < 1f ? -10f : Math.Clamp(mixture.Temperature - 273.15f, -50f, 60f);
    }

    private static float Approach(float value, float target, float step)
    {
        return value < target ? MathF.Min(target, value + step) : MathF.Max(target, value - step);
    }
}
