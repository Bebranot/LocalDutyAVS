// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Repair;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Standing;
using Robust.Shared.Audio.Systems;

namespace Content.Server._Duty.Tank.Repair;

/// <summary>
/// Полевой ремонт танка ремкомплектом. Один клик запускает цепочку этапов: осмотр → гусеницы → вышедшие узлы →
/// повреждённые узлы → корпус. Каждый этап — отдельный DoAfter со своей длительностью, следующий подбирается заново,
/// так что второй ремонтник рядом честно ускоряет дело, а свежее попадание сразу меняет порядок работ.
/// Обрывается, если встать, отползти, получить урон, танк загорелся или поехал, кончился запас.
/// </summary>
public sealed class DutyTankRepairKitSystem : EntitySystem
{
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private HardpointSystem _hardpoints = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    // Сначала то, без чего танк не едет и не стреляет; оптика и АКБ подождут.
    private static readonly DutyTankModule[] ReplaceOrder =
    {
        DutyTankModule.Engine,
        DutyTankModule.Transmission,
        DutyTankModule.Fuel,
        DutyTankModule.TurretDrive,
        DutyTankModule.GunBreech,
        DutyTankModule.AmmoRack,
        DutyTankModule.Autoloader,
        DutyTankModule.Battery,
        DutyTankModule.Optics,
    };

    private static readonly DutyTankModule[] Tracks = { DutyTankModule.LeftTrack, DutyTankModule.RightTrack };

    private static readonly DutyTankModule[] AllModules = Enum.GetValues<DutyTankModule>();

    private EntityQuery<GridVehicleMoverComponent> _moverQuery;

    public override void Initialize()
    {
        _moverQuery = GetEntityQuery<GridVehicleMoverComponent>();

        SubscribeLocalEvent<DutyTankRepairKitComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<DutyTankRepairKitComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<DutyTankRepairKitComponent, DutyTankFieldRepairDoAfterEvent>(OnRepairDoAfter);
        SubscribeLocalEvent<DutyTankRepairKitComponent, ExaminedEvent>(OnExamined);
    }

    #region Запуск

    private void OnAfterInteract(Entity<DutyTankRepairKitComponent> kit, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        // Клик мог прийти в деталь танка (башню, колесо): чиним машину, к которой она прикручена.
        var tank = ResolveTank(target);
        if (tank == null)
            return;

        args.Handled = true;

        var user = args.User;
        if (!CanWork(kit, tank.Value, user, out _))
            return;

        StartStage(kit, tank.Value, user, DutyTankRepairStage.Inspect, default);
    }

    private EntityUid? ResolveTank(EntityUid target)
    {
        if (HasComp<DutyTankDamageComponent>(target) && HasComp<DutyTankModulesComponent>(target))
            return target;

        if (_hardpoints.DutyGetVehicleFromPart(target) is { } vehicle
            && HasComp<DutyTankDamageComponent>(vehicle) && HasComp<DutyTankModulesComponent>(vehicle))
            return vehicle;

        return null;
    }

    /// <summary>Общие условия и для старта, и для каждого следующего этапа.</summary>
    private bool CanWork(Entity<DutyTankRepairKitComponent> kit, EntityUid tank, EntityUid user, out DutyTankModulesComponent modules)
    {
        modules = default!;
        if (!TryComp(tank, out DutyTankModulesComponent? comp))
            return false;

        modules = comp;

        // Как в Squad: чинят лёжа под бортом. Заодно это цена — лежачий не стреляет и не бегает.
        if (!_standing.IsDown(user))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-need-prone"), user, user, PopupType.SmallCaution);
            return false;
        }

        if (comp.OnFire || comp.CookOffActive)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-repair-burning"), user, user, PopupType.MediumCaution);
            return false;
        }

        if (_moverQuery.TryComp(tank, out var mover) && MathF.Abs(mover.CurrentSpeed) > kit.Comp.MaxTankSpeed)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-moving"), user, user, PopupType.MediumCaution);
            return false;
        }

        return true;
    }

    private void StartStage(Entity<DutyTankRepairKitComponent> kit, EntityUid tank, EntityUid user, DutyTankRepairStage stage, DutyTankModule module)
    {
        var time = stage switch
        {
            DutyTankRepairStage.Inspect => kit.Comp.InspectTime,
            DutyTankRepairStage.TrackTension => kit.Comp.TrackTensionTime,
            DutyTankRepairStage.Replace => kit.Comp.ReplaceTime,
            DutyTankRepairStage.Hull => kit.Comp.HullTime,
            _ => kit.Comp.RepairTime,
        };

        var doAfter = new DoAfterArgs(EntityManager, user, time,
            new DutyTankFieldRepairDoAfterEvent(stage, module), kit, tank, kit)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BreakOnDropItem = true,
            BreakOnHandChange = true,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
            return;

        if (stage == DutyTankRepairStage.Inspect)
            return;

        _popup.PopupEntity(StageStartText(stage, module), tank, user);
    }

    #endregion

    #region Этапы

    private void OnRepairDoAfter(Entity<DutyTankRepairKitComponent> kit, ref DutyTankFieldRepairDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } tank || TerminatingOrDeleted(tank))
            return;

        args.Handled = true;

        var user = args.User;
        if (!CanWork(kit, tank, user, out var modules))
            return;

        if (args.Stage == DutyTankRepairStage.Inspect)
        {
            ReportInspection(kit, tank, user, modules);
        }
        else if (!ApplyStage(kit, tank, user, modules, args.Stage, args.Module))
        {
            return;
        }

        if (!TryPickJob(kit, tank, modules, out var next, out var module))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-done"), tank, user);
            return;
        }

        if (kit.Comp.Supplies < StageCost(kit.Comp, next))
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-no-supplies"), user, user, PopupType.MediumCaution);
            return;
        }

        StartStage(kit, tank, user, next, module);
    }

    /// <summary>Применяет законченный этап. false — делать было уже нечего или нечем, цепочка встаёт.</summary>
    private bool ApplyStage(Entity<DutyTankRepairKitComponent> kit, EntityUid tank, EntityUid user,
        DutyTankModulesComponent modules, DutyTankRepairStage stage, DutyTankModule module)
    {
        var comp = kit.Comp;
        var cost = StageCost(comp, stage);
        if (comp.Supplies < cost)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-no-supplies"), user, user, PopupType.MediumCaution);
            return false;
        }

        // Пока шёл этап, узел мог починить напарник: тогда запас не тратим, просто идём дальше.
        var worked = false;
        switch (stage)
        {
            case DutyTankRepairStage.TrackTension:
            case DutyTankRepairStage.Replace:
            case DutyTankRepairStage.Repair:
            {
                var health = _modules.GetHealth(tank, module, modules);
                if (health >= comp.ModuleCap)
                    break;

                var amount = stage switch
                {
                    DutyTankRepairStage.TrackTension => comp.TrackTensionAmount,
                    DutyTankRepairStage.Replace => comp.ReplaceAmount,
                    _ => comp.RepairAmount,
                };

                _modules.Repair(tank, module, MathF.Min(amount, comp.ModuleCap - health), modules);
                worked = true;

                var sound = stage == DutyTankRepairStage.TrackTension ? comp.TrackSound : comp.StageSound;
                _audio.PlayPvs(sound, tank);

                var key = stage == DutyTankRepairStage.TrackTension
                    ? "duty-tank-repair-kit-track-done"
                    : "duty-tank-repair-kit-module-done";
                _popup.PopupEntity(Loc.GetString(key,
                    ("module", ModuleName(module)),
                    ("percent", (int) _modules.GetHealth(tank, module, modules))), tank, user);
                break;
            }
            case DutyTankRepairStage.Hull:
            {
                if (!_hardpoints.DutyTryGetFrameFraction(tank, out _)
                    || !TryComp(tank, out HardpointIntegrityComponent? integrity))
                    break;

                var added = _hardpoints.DutyRepairFrame(tank, integrity.MaxIntegrity * comp.HullFraction, comp.HullCap);
                if (added <= 0f)
                    break;

                worked = true;
                _audio.PlayPvs(comp.StageSound, tank);

                // Латание корпуса попутно восстанавливает часть повреждённых секторов ДЗ «Реликт».
                if (TryComp(tank, out DutyTankDamageComponent? damageComp))
                {
                    foreach (var sector in new[] { DutyTankArmorSector.Front, DutyTankArmorSector.Left, DutyTankArmorSector.Right })
                    {
                        if (damageComp.ReliktSectorCharge.TryGetValue(sector, out var charge) && charge < DutyTankDamageComponent.MaxReliktSectorCharge)
                            damageComp.ReliktSectorCharge[sector] = MathF.Min(DutyTankDamageComponent.MaxReliktSectorCharge, charge + 25f);
                    }
                }

                _hardpoints.DutyTryGetFrameFraction(tank, out var fraction);
                _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-hull-done", ("percent", (int) (fraction * 100f))), tank, user);
                break;
            }
        }

        if (worked)
            comp.Supplies = MathF.Max(0f, comp.Supplies - cost);

        return true;
    }

    /// <summary>Что чинить следующим. Порядок — как у живого мехвода: сначала чтобы поехал, потом чтобы воевал, потом броня.</summary>
    private bool TryPickJob(Entity<DutyTankRepairKitComponent> kit, EntityUid tank, DutyTankModulesComponent modules,
        out DutyTankRepairStage stage, out DutyTankModule module)
    {
        var comp = kit.Comp;

        // 1. Слетевшие гусеницы.
        foreach (var track in Tracks)
        {
            if (_modules.IsWorking(tank, track, modules))
                continue;

            stage = DutyTankRepairStage.TrackTension;
            module = track;
            return true;
        }

        // 2. Вышедшие из строя узлы — замена деталей.
        foreach (var candidate in ReplaceOrder)
        {
            if (_modules.IsWorking(tank, candidate, modules))
                continue;

            stage = DutyTankRepairStage.Replace;
            module = candidate;
            return true;
        }

        // 3. Самый побитый из живых узлов, пока он ниже потолка.
        var worst = 0f;
        var found = false;
        module = default;
        foreach (var candidate in AllModules)
        {
            var health = _modules.GetHealth(tank, candidate, modules);
            if (health >= comp.ModuleCap || found && health >= worst)
                continue;

            worst = health;
            module = candidate;
            found = true;
        }

        if (found)
        {
            stage = DutyTankRepairStage.Repair;
            return true;
        }

        // 4. Корпус: только если он не разбит в ноль — это уже работа сварщика.
        if (_hardpoints.DutyTryGetFrameFraction(tank, out var fraction) && fraction > 0f && fraction < comp.HullCap - 0.001f)
        {
            stage = DutyTankRepairStage.Hull;
            return true;
        }

        stage = default;
        return false;
    }

    private static float StageCost(DutyTankRepairKitComponent comp, DutyTankRepairStage stage)
    {
        return stage switch
        {
            DutyTankRepairStage.Inspect => 0f,
            DutyTankRepairStage.TrackTension => comp.TrackTensionCost,
            DutyTankRepairStage.Replace => comp.ReplaceCost,
            DutyTankRepairStage.Hull => comp.HullCost,
            _ => comp.RepairCost,
        };
    }

    private void ReportInspection(Entity<DutyTankRepairKitComponent> kit, EntityUid tank, EntityUid user, DutyTankModulesComponent modules)
    {
        var broken = 0;
        var damaged = 0;
        foreach (var module in AllModules)
        {
            var health = _modules.GetHealth(tank, module, modules);
            if (health <= 0f)
                broken++;
            else if (health < kit.Comp.ModuleCap)
                damaged++;
        }

        var hull = _hardpoints.DutyTryGetFrameFraction(tank, out var fraction) ? (int) (fraction * 100f) : 100;
        _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-inspect",
            ("broken", broken), ("damaged", damaged), ("hull", hull)), tank, user);

        if (hull <= 0)
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-hull-wrecked"), user, user, PopupType.MediumCaution);
    }

    private string StageStartText(DutyTankRepairStage stage, DutyTankModule module)
    {
        return stage switch
        {
            DutyTankRepairStage.TrackTension => Loc.GetString("duty-tank-repair-kit-start-track", ("module", ModuleName(module))),
            DutyTankRepairStage.Replace => Loc.GetString("duty-tank-repair-kit-start-replace", ("module", ModuleName(module))),
            DutyTankRepairStage.Hull => Loc.GetString("duty-tank-repair-kit-start-hull"),
            _ => Loc.GetString("duty-tank-repair-kit-start-repair", ("module", ModuleName(module))),
        };
    }

    private string ModuleName(DutyTankModule module)
    {
        // Те же ключи, что у осмотра и ремонта ключами (DutyTankDamageSystem.Verbs.cs).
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

    #endregion

    #region Пополнение и осмотр

    private void OnInteractUsing(Entity<DutyTankRepairKitComponent> kit, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp(args.Used, out StackComponent? stack)
            || !kit.Comp.RefillPerSheet.TryGetValue(stack.StackTypeId, out var perSheet) || perSheet <= 0f)
            return;

        args.Handled = true;

        var missing = kit.Comp.MaxSupplies - kit.Comp.Supplies;
        if (missing < 1f)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-full"), kit, args.User);
            return;
        }

        // Берём ровно столько листов, сколько влезет; последний лист может дать чуть больше нужного — отрезок не жалко.
        var sheets = Math.Min(stack.Count, (int) MathF.Ceiling(missing / perSheet));
        if (sheets <= 0 || !_stack.TryUse((args.Used, stack), sheets))
            return;

        kit.Comp.Supplies = MathF.Min(kit.Comp.MaxSupplies, kit.Comp.Supplies + sheets * perSheet);
        _audio.PlayPvs(kit.Comp.StageSound, kit);
        _popup.PopupEntity(Loc.GetString("duty-tank-repair-kit-refilled",
            ("sheets", sheets), ("percent", SuppliesPercent(kit.Comp))), kit, args.User);
    }

    private void OnExamined(Entity<DutyTankRepairKitComponent> kit, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("duty-tank-repair-kit-examine", ("percent", SuppliesPercent(kit.Comp))));
    }

    private static int SuppliesPercent(DutyTankRepairKitComponent comp)
    {
        return comp.MaxSupplies <= 0f ? 0 : (int) (comp.Supplies / comp.MaxSupplies * 100f);
    }

    #endregion
}
