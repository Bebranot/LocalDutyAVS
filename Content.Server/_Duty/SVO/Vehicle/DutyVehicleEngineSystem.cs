// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Server.Atmos.EntitySystems;
using Content.Shared._Duty.SVO.Vehicle;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Duty.SVO.Vehicle;

/// <summary>
/// Упрощённый автомобильный двигатель транспорта СВО: зажигание, стартёр, остановка,
/// фары, топливо, прогрев/перегрев и глушение при сильном ударе.
/// </summary>
public sealed class DutyVehicleEngineSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPointLightSystem _light = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;
    [Dependency] private IGameTiming _timing = default!;

    public static readonly ProtoId<ReagentPrototype> FuelReagent = "WeldingFuel";

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.2);
    private const float MinBattery = 0.05f;
    private const float StallCrashSpeed = 4.2f;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyVehicleEngineComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DutyVehicleEngineComponent, DutyVehicleStalledEvent>(OnStalled);
        SubscribeLocalEvent<DutyVehicleEngineComponent, DutyVehicleCrashedEvent>(OnCrashed);
    }

    private void OnMapInit(Entity<DutyVehicleEngineComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.CoolantTemp = GetAmbient(ent);

        // Гарантируем полный бак на спавне, чтобы организатор мог сразу ехать.
        if (TryComp(ent, out SolutionComponent? _) && _solution.TryGetSolution(ent.Owner, ent.Comp.FuelSolution, out var solEnt, out var sol))
        {
            if (sol.Volume == FixedPoint2.Zero && ent.Comp.FuelMax > 0f)
                _solution.TryAddReagent(solEnt.Value, FuelReagent, FixedPoint2.New(ent.Comp.FuelMax), out _);

            ent.Comp.Fuel = sol.Volume.Float();
            ent.Comp.FuelMax = MathF.Max(1f, sol.MaxVolume.Float());
        }

        Dirty(ent);
    }

    private void OnStalled(Entity<DutyVehicleEngineComponent> ent, ref DutyVehicleStalledEvent args)
    {
        if (!ent.Comp.EngineRunning)
            return;

        ent.Comp.Fault = "duty-svo-vehicle-fault-stalled";
        StopEngine(ent, playSound: true);
    }

    private void OnCrashed(Entity<DutyVehicleEngineComponent> ent, ref DutyVehicleCrashedEvent args)
    {
        if (MathF.Abs(args.Speed) < StallCrashSpeed || !ent.Comp.EngineRunning)
            return;

        ent.Comp.Fault = "duty-svo-vehicle-fault-crash";
        StopEngine(ent, playSound: true);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DutyVehicleEngineComponent>();
        while (query.MoveNext(out var uid, out var engine))
        {
            if (now < engine.NextUpdate)
                continue;

            engine.NextUpdate = now + UpdateInterval;
            UpdateEngine((uid, engine), (float) UpdateInterval.TotalSeconds, now);
        }
    }

    private void UpdateEngine(Entity<DutyVehicleEngineComponent> ent, float dt, TimeSpan now)
    {
        var engine = ent.Comp;
        var drive = CompOrNull<DutyVehicleDriveComponent>(ent);
        var hasFuel = ReadFuel(ent);
        var rpm = drive?.Rpm ?? 0f;
        var throttle = drive?.Throttle ?? 0f;
        var load = throttle * Math.Clamp(rpm / MathF.Max(1f, drive?.RatedRpm ?? 2800f), 0f, 1.2f);
        var overcharged = TryComp(ent, out VehicleOverchargeComponent? overcharge) && now < overcharge.ActiveUntil;

        // Зарядка/разрядка АКБ
        if (engine.EngineRunning)
        {
            engine.BatteryCharge = MathF.Min(1f, engine.BatteryCharge + 0.015f * dt);
        }
        else if (engine.HeadlightsOn || engine.IgnitionOn)
        {
            var drain = engine.HeadlightsOn ? 0.002f : 0.0005f;
            engine.BatteryCharge = MathF.Max(0f, engine.BatteryCharge - drain * dt);
            if (engine.BatteryCharge <= 0f && engine.HeadlightsOn)
                SetHeadlights(ent, false);
        }

        // Температура охлаждающей жидкости
        var ambient = GetAmbient(ent);
        if (engine.EngineRunning)
        {
            var targetTemp = engine.NormalTemp + load * 12f + (overcharged ? 18f : 0f);
            var rate = targetTemp > engine.CoolantTemp ? 0.06f : 0.04f;
            engine.CoolantTemp += (targetTemp - engine.CoolantTemp) * MathF.Min(1f, rate * dt);
            engine.CoolantTemp = MathF.Min(engine.MaxTemp, engine.CoolantTemp);
        }
        else
        {
            engine.CoolantTemp += (ambient - engine.CoolantTemp) * MathF.Min(1f, 0.03f * dt);
        }

        // Завершение прокрутки стартёра
        if (engine.State == DutyVehicleEngineState.Cranking && now >= engine.CrankEnd)
            FinishCrank(ent, hasFuel);

        // Расход топлива на заведённом двигателе
        if (engine.EngineRunning)
        {
            if (!hasFuel)
            {
                engine.Fault = "duty-svo-vehicle-fault-no-fuel";
                StopEngine(ent, playSound: true);
            }
            else
            {
                var burn = (engine.IdleFuelRate + load * (engine.FullFuelRate - engine.IdleFuelRate)) * dt;
                BurnFuel(ent, burn);
            }
        }

        // Тяга с учётом состояния корпуса и температуры
        var integrityFactor = 1f;
        if (TryComp(ent, out HardpointIntegrityComponent? integrity) && integrity.MaxIntegrity > 0f)
        {
            var frac = integrity.Integrity / integrity.MaxIntegrity;
            integrityFactor = frac <= 0.1f ? 0.25f : Math.Clamp(0.55f + frac * 0.45f, 0.55f, 1f);
        }

        var tempFactor = engine.CoolantTemp >= engine.OverheatTemp
            ? Math.Clamp(1f - (engine.CoolantTemp - engine.OverheatTemp) / MathF.Max(1f, engine.MaxTemp - engine.OverheatTemp) * 0.45f, 0.55f, 1f)
            : 1f;
        engine.PowerFactor = integrityFactor * tempFactor;

        var sent = MakeSent(engine);
        if (!sent.Equals(engine.Sent) || ++engine.StaleUpdates >= 5)
        {
            engine.Sent = sent;
            engine.StaleUpdates = 0;
            Dirty(ent);
        }
    }

    public bool ToggleEngine(Entity<DutyVehicleEngineComponent> ent, EntityUid user)
    {
        if (ent.Comp.State == DutyVehicleEngineState.Running || ent.Comp.State == DutyVehicleEngineState.Cranking)
        {
            ent.Comp.Fault = null;
            StopEngine(ent, playSound: ent.Comp.State == DutyVehicleEngineState.Running);
            return true;
        }

        return StartEngine(ent, user);
    }

    public bool StartEngine(Entity<DutyVehicleEngineComponent> ent, EntityUid user)
    {
        var engine = ent.Comp;
        if (engine.State != DutyVehicleEngineState.Off)
            return false;

        if (TryComp(ent, out HardpointIntegrityComponent? integrity) && integrity.Integrity <= 0f)
        {
            engine.Fault = "duty-svo-vehicle-fault-wrecked";
            _popup.PopupEntity(Loc.GetString(engine.Fault), user, user, PopupType.MediumCaution);
            Dirty(ent);
            return false;
        }

        if (!ReadFuel(ent))
        {
            engine.Fault = "duty-svo-vehicle-fault-no-fuel";
            _popup.PopupEntity(Loc.GetString(engine.Fault), user, user, PopupType.MediumCaution);
            Dirty(ent);
            return false;
        }

        if (engine.BatteryCharge < MinBattery)
        {
            engine.Fault = "duty-svo-vehicle-fault-battery";
            _popup.PopupEntity(Loc.GetString(engine.Fault), user, user, PopupType.MediumCaution);
            Dirty(ent);
            return false;
        }

        engine.IgnitionOn = true;
        engine.State = DutyVehicleEngineState.Cranking;
        engine.CrankEnd = _timing.CurTime + TimeSpan.FromSeconds(engine.CrankTime);
        engine.BatteryCharge = MathF.Max(0f, engine.BatteryCharge - 0.03f);
        engine.Fault = null;

        if (TryComp(ent, out DutyVehicleAudioComponent? audio))
            _audio.PlayPvs(audio.StartSound, ent.Owner);

        Dirty(ent);
        return true;
    }

    private void FinishCrank(Entity<DutyVehicleEngineComponent> ent, bool hasFuel)
    {
        if (!hasFuel)
        {
            ent.Comp.State = DutyVehicleEngineState.Off;
            ent.Comp.Fault = "duty-svo-vehicle-fault-no-fuel";
            Dirty(ent);
            return;
        }

        ent.Comp.State = DutyVehicleEngineState.Running;
        ent.Comp.Fault = null;
        if (TryComp(ent, out DutyVehicleDriveComponent? drive) && drive.Rpm < drive.IdleRpm)
        {
            drive.Rpm = drive.IdleRpm;
            Dirty(ent.Owner, drive);
        }

        Dirty(ent);
    }

    public void StopEngine(Entity<DutyVehicleEngineComponent> ent, bool playSound)
    {
        ent.Comp.State = DutyVehicleEngineState.Off;
        ent.Comp.IgnitionOn = false;
        ent.Comp.CrankEnd = TimeSpan.Zero;

        if (playSound && TryComp(ent, out DutyVehicleAudioComponent? audio))
            _audio.PlayPvs(audio.StopSound, ent.Owner);

        Dirty(ent);
    }

    public void SetHeadlights(Entity<DutyVehicleEngineComponent> ent, bool on)
    {
        if (on && ent.Comp.BatteryCharge <= 0.01f && !ent.Comp.EngineRunning)
            on = false;

        ent.Comp.HeadlightsOn = on;
        if (TryComp(ent, out PointLightComponent? light))
            _light.SetEnabled(ent.Owner, on, light);

        Dirty(ent);
    }

    private bool ReadFuel(Entity<DutyVehicleEngineComponent> ent)
    {
        if (_solution.TryGetSolution(ent.Owner, ent.Comp.FuelSolution, out _, out var sol))
        {
            ent.Comp.Fuel = sol.Volume.Float();
            ent.Comp.FuelMax = MathF.Max(1f, sol.MaxVolume.Float());
            return ent.Comp.Fuel > 0.01f;
        }

        // Если Solution-контейнера нет, работаем от встроенного запаса компонента.
        return ent.Comp.Fuel > 0.01f;
    }

    private void BurnFuel(Entity<DutyVehicleEngineComponent> ent, float amount)
    {
        if (amount <= 0f)
            return;

        if (_solution.TryGetSolution(ent.Owner, ent.Comp.FuelSolution, out var solEnt, out _))
        {
            _solution.RemoveReagent(solEnt.Value, FuelReagent, FixedPoint2.New(amount));
            return;
        }

        ent.Comp.Fuel = MathF.Max(0f, ent.Comp.Fuel - amount);
    }

    private float GetAmbient(EntityUid uid)
    {
        var mix = _atmosphere.GetContainingMixture(uid, false, true);
        if (mix == null)
            return 20f;

        return Math.Clamp(mix.Temperature - 273.15f, -40f, 60f);
    }

    private static (int Flags, int Temp, int Fuel, int Batt, int Power, string? Fault) MakeSent(DutyVehicleEngineComponent e)
    {
        var flags = (e.IgnitionOn ? 1 : 0) | (e.HeadlightsOn ? 2 : 0) | ((int) e.State << 2);
        return (
            flags,
            (int) MathF.Round(e.CoolantTemp),
            (int) MathF.Round(e.Fuel),
            (int) MathF.Round(e.BatteryCharge * 100f),
            (int) MathF.Round(e.PowerFactor * 100f),
            e.Fault);
    }
}
