// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Engine;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Map;

namespace Content.Server._Duty.Tank.Engine;

/// <summary>
/// Заправка шлангом из цистерны рядом: канистрой по сто единиц в шестисотый бак не натаскаешься.
/// Канистра тоже работает — на танке RefillableSolution.
/// </summary>
public sealed partial class DutyTankRefuelSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private DutyTankEngineSystem _engine = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float HoseRange = 5f;
    private const float PerCycle = 100f;
    private const string TankSolution = "tank";

    private readonly HashSet<Entity<ReagentTankComponent>> _tanks = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankEngineComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        SubscribeLocalEvent<DutyTankEngineComponent, DutyTankRefuelDoAfterEvent>(OnRefuel);
    }

    private void OnVerbs(Entity<DutyTankEngineComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || FindSource(ent) is not { } source)
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("duty-tank-verb-refuel"),
            Message = Loc.GetString("duty-tank-verb-refuel-desc", ("source", source)),
            Act = () => StartRefuel(ent, user),
        });
    }

    private void StartRefuel(Entity<DutyTankEngineComponent> ent, EntityUid user)
    {
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(3), new DutyTankRefuelDoAfterEvent(), ent, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            DistanceThreshold = 3f,
        });
    }

    private void OnRefuel(Entity<DutyTankEngineComponent> ent, ref DutyTankRefuelDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (FindSource(ent) is not { } source ||
            _engine.GetFuelSolution(ent) is not { } fuel ||
            !_solution.TryGetSolution(source.Owner, TankSolution, out var sourceSoln, out _))
        {
            return;
        }

        var amount = FixedPoint2.Min(fuel.Comp.Solution.AvailableVolume, FixedPoint2.New(PerCycle));
        if (amount <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-refuel-full"), ent, args.User);
            return;
        }

        var portion = _solution.SplitSolution(sourceSoln.Value, amount);
        _solution.TryAddSolution(fuel, portion);
        _popup.PopupEntity(Loc.GetString("duty-tank-refuel-done", ("amount", portion.Volume.Int())), ent, args.User);

        // Цикл продолжается сам, пока есть что лить и куда.
        args.Repeat = fuel.Comp.Solution.AvailableVolume > FixedPoint2.Zero && FindSource(ent) != null;
    }

    private Entity<ReagentTankComponent>? FindSource(EntityUid tank)
    {
        _tanks.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(tank), HoseRange, _tanks);
        foreach (var candidate in _tanks)
        {
            if (candidate.Comp.TankType != ReagentTankType.Fuel)
                continue;

            if (_solution.TryGetSolution(candidate.Owner, TankSolution, out _, out var solution) &&
                solution.GetTotalPrototypeQuantity(DutyTankEngineSystem.FuelReagent) > FixedPoint2.Zero)
            {
                return candidate;
            }
        }

        return null;
    }
}
