// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._RMC14.Atmos;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell.Components;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._Duty.Tank.Damage;

// Всё, что игрок делает с танком снаружи: ремонт узлов, тушение, зарядка АКБ, баллоны ППО, осмотр.
// Только verbs и DoAfter: InteractUsing у рамы занят ремонтом хардпоинтов RMC.
public sealed partial class DutyTankDamageSystem
{
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;

    // Раствор огнетушителя: так он называется у ванильного FireExtinguisher.
    private const string ExtinguisherSolution = "spray";
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";

    private static readonly ProtoId<ToolQualityPrototype> Prying = "Prying";
    private static readonly ProtoId<ToolQualityPrototype> Anchoring = "Anchoring";
    private static readonly ProtoId<ToolQualityPrototype> Pulsing = "Pulsing";

    private static readonly VerbCategory RepairCategory = new("duty-tank-damage-verb-repair-category", null);

    private void InitializeVerbs()
    {
        SubscribeLocalEvent<DutyTankDamageComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankRepairDoAfterEvent>(OnRepairDoAfter);
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankReliktRepairDoAfterEvent>(OnReliktRepairDoAfter);
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankFireFightDoAfterEvent>(OnFireFightDoAfter);
        SubscribeLocalEvent<DutyTankDamageComponent, ExaminedEvent>(OnExamined);
    }

    private string ModuleName(DutyTankModule module)
    {
        // Ключи перечислены явно, чтобы проверка локали видела каждый
        return Loc.GetString(module switch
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
        });
    }

    private static ProtoId<ToolQualityPrototype> RepairQuality(DutyTankModule module)
    {
        return module switch
        {
            DutyTankModule.LeftTrack or DutyTankModule.RightTrack => Prying,
            DutyTankModule.Battery or DutyTankModule.TurretDrive or DutyTankModule.Autoloader => Pulsing,
            _ => Anchoring,
        };
    }

    private void OnGetVerbs(Entity<DutyTankDamageComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null
            || !TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        var user = args.User;
        if (args.Using is not { } held)
            return;

        // Ремонт: по строчке на узел, которому нужна именно эта рука.
        foreach (var module in AllModules)
        {
            var health = _modules.GetHealth(ent, module, modules);
            if (health >= DutyTankModulesComponent.MaxHealth)
                continue;

            var quality = RepairQuality(module);
            if (!_tool.HasQuality(held, quality.Id))
                continue;

            var target = module;
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-tank-damage-verb-repair", ("module", ModuleName(module)), ("percent", (int) health)),
                Category = RepairCategory,
                Disabled = modules.OnFire || modules.CookOffActive,
                Message = modules.OnFire || modules.CookOffActive ? Loc.GetString("duty-tank-damage-repair-burning") : null,
                Impact = LogImpact.Low,
                Act = () => _tool.UseTool(held, user, ent, ent.Comp.RepairTime, quality,
                    new DutyTankRepairDoAfterEvent(target)),
            });
        }

        // Восстановление израсходованных блоков ДЗ «Реликт» по секторам (ключом снаружи).
        if (HasActiveRelikt(ent.Owner) && _tool.HasQuality(held, Anchoring.Id) && HasDepletedReliktSector(ent.Comp))
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-tank-damage-verb-restore-relikt"),
                Category = RepairCategory,
                Disabled = modules.OnFire || modules.CookOffActive,
                Message = modules.OnFire || modules.CookOffActive ? Loc.GetString("duty-tank-damage-repair-burning") : null,
                Impact = LogImpact.Low,
                Act = () => _tool.UseTool(held, user, ent, ent.Comp.RepairTime, Anchoring,
                    new DutyTankReliktRepairDoAfterEvent()),
            });
        }

        if (HasComp<RMCExtinguisherPowerComponent>(held))
        {
            // Тушение вручную.
            if (modules.OnFire)
            {
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString("duty-tank-damage-verb-extinguish"),
                    Impact = LogImpact.Low,
                    Act = () =>
                    {
                        // Пустой огнетушитель не тушит: проверяем сразу, не после пяти секунд возни.
                        if (!HasExtinguisherWater(held, ent.Comp.ExtinguishWater))
                        {
                            _popup.PopupEntity(Loc.GetString("duty-tank-damage-extinguisher-empty"), ent, user, PopupType.MediumCaution);
                            return;
                        }

                        var doAfter = new DoAfterArgs(EntityManager, user, ent.Comp.ExtinguishTime,
                            new DutyTankFireFightDoAfterEvent(), ent, ent, held)
                        {
                            BreakOnMove = true,
                            BreakOnDamage = true,
                            NeedHand = true,
                        };
                        _doAfter.TryStartDoAfter(doAfter);
                    },
                });
            }

            // Баллон ППО из огнетушителя.
            if (modules.ExtinguisherCharges < modules.MaxExtinguisherCharges)
            {
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString("duty-tank-damage-verb-insert-cylinder"),
                    Impact = LogImpact.Low,
                    Act = () => InsertCylinder(ent, modules, user, held),
                });
            }
        }

        // Зарядка АКБ от ячейки в руке.
        if (HasComp<PowerCellComponent>(held) && HasComp<BatteryComponent>(held)
            && _engineQuery.TryComp(ent, out var engine) && engine.BatteryCharge < 1f)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-tank-damage-verb-charge"),
                Impact = LogImpact.Low,
                Act = () => ChargeBatteries(ent, user, held),
            });
        }
    }

    private void OnRepairDoAfter(Entity<DutyTankDamageComponent> ent, ref DutyTankRepairDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        args.Handled = true;

        if (modules.OnFire || modules.CookOffActive)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-repair-burning"), ent, args.User, PopupType.MediumCaution);
            return;
        }

        var module = args.Module;
        var isTrack = module is DutyTankModule.LeftTrack or DutyTankModule.RightTrack;
        var dropped = !_modules.IsWorking(ent, module, modules);
        var amount = isTrack && dropped ? ent.Comp.TrackRestoreAmount : ent.Comp.RepairAmount;

        _modules.Repair(ent, module, amount, modules);
        _audio.PlayPvs(ent.Comp.RepairSound, ent);

        var key = isTrack && dropped ? "duty-tank-damage-track-restored" : "duty-tank-damage-repaired";
        _popup.PopupEntity(Loc.GetString(key, ("module", ModuleName(module))), ent, args.User);
    }

    private void OnReliktRepairDoAfter(Entity<DutyTankDamageComponent> ent, ref DutyTankReliktRepairDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        args.Handled = true;

        if (modules.OnFire || modules.CookOffActive)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-repair-burning"), ent, args.User, PopupType.MediumCaution);
            return;
        }

        if (!HasActiveRelikt(ent.Owner))
            return;

        RestoreReliktSectors(ent.Comp, ent.Comp.ReliktRepairRestore);
        _audio.PlayPvs(ent.Comp.RepairSound, ent);
        _popup.PopupEntity(Loc.GetString("duty-tank-damage-relikt-restored"), ent, args.User);
    }

    private void OnFireFightDoAfter(Entity<DutyTankDamageComponent> ent, ref DutyTankFireFightDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        // За время работы огонь мог погаснуть сам (ППО): тогда ни воды, ни звука, ни «потушено».
        if (!TryComp(ent, out DutyTankModulesComponent? modules) || !modules.OnFire)
            return;

        if (args.Used is not { } used || !TryDrainExtinguisher(used, ent.Comp.ExtinguishWater))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-extinguisher-empty"), ent, args.User, PopupType.MediumCaution);
            return;
        }

        _audio.PlayPvs(ent.Comp.ExtinguisherSound, ent);
        _modules.SetFire(ent, false, modules);
        _popup.PopupEntity(Loc.GetString("duty-tank-damage-fire-out"), ent, args.User);
    }

    private void InsertCylinder(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules, EntityUid user, EntityUid held)
    {
        if (modules.ExtinguisherCharges >= modules.MaxExtinguisherCharges || TerminatingOrDeleted(held))
            return;

        // Пустой или полупустой огнетушитель в баллон не превратить.
        if (!_solutions.TryGetSolution(held, ExtinguisherSolution, out _, out var solution)
            || solution.MaxVolume <= 0
            || solution.GetTotalPrototypeQuantity(WaterReagent).Float() < solution.MaxVolume.Float() * ent.Comp.CylinderMinFill)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-cylinder-not-full"), ent, user, PopupType.MediumCaution);
            return;
        }

        modules.ExtinguisherCharges++;
        Dirty(ent, modules);
        QueueDel(held);

        _audio.PlayPvs(ent.Comp.RepairSound, ent);
        _popup.PopupEntity(Loc.GetString("duty-tank-damage-cylinder-inserted",
            ("count", modules.ExtinguisherCharges), ("max", modules.MaxExtinguisherCharges)), ent, user);
    }

    private bool HasExtinguisherWater(EntityUid extinguisher, float amount)
    {
        return _solutions.TryGetSolution(extinguisher, ExtinguisherSolution, out _, out var solution)
               && solution.GetTotalPrototypeQuantity(WaterReagent).Float() >= amount;
    }

    /// <summary>Списывает воду из огнетушителя; false, если её не хватает.</summary>
    private bool TryDrainExtinguisher(EntityUid extinguisher, float amount)
    {
        if (TerminatingOrDeleted(extinguisher)
            || !_solutions.TryGetSolution(extinguisher, ExtinguisherSolution, out var soln, out var solution)
            || solution.GetTotalPrototypeQuantity(WaterReagent).Float() < amount)
            return false;

        _solutions.RemoveReagent(soln.Value, WaterReagent.Id, FixedPoint2.New(amount));
        return true;
    }

    private void ChargeBatteries(Entity<DutyTankDamageComponent> ent, EntityUid user, EntityUid cell)
    {
        if (!_engineQuery.TryComp(ent, out var engine) || TerminatingOrDeleted(cell))
            return;

        var cellCharge = _battery.GetCharge(cell);
        if (cellCharge <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-cell-empty"), ent, user);
            return;
        }

        var scale = ent.Comp.CellChargePerFullBattery;
        var gain = MathF.Min(cellCharge / scale, 1f - engine.BatteryCharge);
        if (gain <= 0f)
            return;

        _battery.UseCharge(cell, gain * scale);
        engine.BatteryCharge = MathF.Min(1f, engine.BatteryCharge + gain);
        Dirty(ent, engine);

        _popup.PopupEntity(Loc.GetString("duty-tank-damage-charged", ("percent", (int) (engine.BatteryCharge * 100f))), ent, user);
    }

    private void OnExamined(Entity<DutyTankDamageComponent> ent, ref ExaminedEvent args)
    {
        // Повреждения видны только вблизи и снаружи.
        if (!args.IsInDetailsRange || !TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        using (args.PushGroup(nameof(DutyTankDamageComponent)))
        {
            if (modules.CookOffActive)
            {
                var left = Math.Max(0, (int) MathF.Ceiling((float) (modules.CookOffUntil - _timing.CurTime).TotalSeconds));
                args.PushMarkup(Loc.GetString("duty-tank-damage-examine-cookoff", ("seconds", left)));
            }

            if (modules.OnFire)
                args.PushMarkup(Loc.GetString("duty-tank-damage-examine-fire"));

            if (HasActiveRelikt(ent.Owner))
            {
                var front = (int) MathF.Round(GetReliktSectorCharge(ent.Comp, DutyTankArmorSector.Front));
                var left = (int) MathF.Round(GetReliktSectorCharge(ent.Comp, DutyTankArmorSector.Left));
                var right = (int) MathF.Round(GetReliktSectorCharge(ent.Comp, DutyTankArmorSector.Right));
                if (front < 100 || left < 100 || right < 100)
                {
                    args.PushMarkup(Loc.GetString("duty-tank-damage-examine-relikt",
                        ("front", front), ("left", left), ("right", right)));
                }
            }

            if (!_modules.IsWorking(ent, DutyTankModule.LeftTrack, modules))
                args.PushMarkup(Loc.GetString("duty-tank-damage-examine-track-left"));

            if (!_modules.IsWorking(ent, DutyTankModule.RightTrack, modules))
                args.PushMarkup(Loc.GetString("duty-tank-damage-examine-track-right"));

            foreach (var module in AllModules)
            {
                if (module is DutyTankModule.LeftTrack or DutyTankModule.RightTrack
                    || _modules.IsWorking(ent, module, modules))
                    continue;

                args.PushMarkup(Loc.GetString("duty-tank-damage-examine-broken", ("module", ModuleName(module))));
            }
        }
    }
}
