// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.Camera;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Tank.Optics;

/// <summary>
/// Общая логика режима командирской оптики Т-90М.
/// Добавляет ограниченный PVS-бонус только при активной оптике и включённом внешнем обзоре.
/// </summary>
public abstract class SharedDutyTankCommanderOpticsSystem : EntitySystem
{
    public const float MinZoomMultiplier = 1.0f;
    public const float MaxZoomMultiplier = 1.5f;
    public const float MaxAllowedZoom = 1.5f;
    public const float MaxExtraPvsScale = 1.0f;
    public const float MaxExtraCursorOffset = 8.0f;

    [Dependency] protected readonly SharedContentEyeSystem ContentEye = default!;
    [Dependency] protected readonly MobStateSystem MobState = default!;
    [Dependency] protected readonly DutyTankModulesSystem Modules = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, GetEyePvsScaleEvent>(OnGetEyePvsScale);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DutyTankCommanderOpticsUserComponent, VehicleViewToggledEvent>(OnViewToggled);
    }

    private void OnGetEyePvsScale(Entity<DutyTankCommanderOpticsUserComponent> ent, ref GetEyePvsScaleEvent args)
    {
        if (!ent.Comp.Active || !IsOutsideView(ent.Owner))
            return;

        if (ent.Comp.Tank is { } tank && (TerminatingOrDeleted(tank) || !Modules.IsWorking(tank, DutyTankModule.Optics)))
            return;

        args.Scale += Math.Clamp(ent.Comp.ExtraPvsScale, 0f, MaxExtraPvsScale);
    }

    private void OnHandleState(Entity<DutyTankCommanderOpticsUserComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        RefreshPvsScale(ent.Owner);
    }

    private void OnStartup(Entity<DutyTankCommanderOpticsUserComponent> ent, ref ComponentStartup args)
    {
        RefreshPvsScale(ent.Owner);
    }

    protected virtual void OnShutdown(Entity<DutyTankCommanderOpticsUserComponent> ent, ref ComponentShutdown args)
    {
        RefreshPvsScale(ent.Owner);
    }

    protected virtual void OnViewToggled(Entity<DutyTankCommanderOpticsUserComponent> ent, ref VehicleViewToggledEvent args)
    {
        RefreshPvsScale(ent.Owner);
    }

    protected void RefreshPvsScale(EntityUid uid)
    {
        if (!HasComp<EyeComponent>(uid) || !HasComp<ContentEyeComponent>(uid))
            return;

        ContentEye.UpdatePvsScale(uid);
    }

    /// <summary>Смотрит ли игрок сейчас наружу (а не внутрь интерьера танка).</summary>
    public bool IsOutsideView(EntityUid user)
    {
        if (TryComp<VehicleViewToggleComponent>(user, out var toggle))
            return toggle.IsOutside;

        if (!TryComp<EyeComponent>(user, out var eye) || eye.Target is not { } target || TerminatingOrDeleted(target))
            return false;

        return Transform(target).MapID != Transform(user).MapID;
    }

    /// <summary>Может ли игрок сейчас пользоваться командирской оптикой.</summary>
    public bool CanUseOptics(EntityUid user, out EntityUid tank)
    {
        tank = EntityUid.Invalid;

        if (!MobState.IsAlive(user))
            return false;

        if (!TryComp<BuckleComponent>(user, out var buckle) || buckle.BuckledTo is not { } seat)
            return false;

        if (!HasComp<DutyTankCommanderOpticsSeatComponent>(seat))
            return false;

        if (!TryComp<VehicleWeaponsOperatorComponent>(user, out var op) ||
            op.Vehicle is not { } vehicle ||
            TerminatingOrDeleted(vehicle) ||
            !HasComp<VehicleEnterComponent>(vehicle))
        {
            return false;
        }

        tank = vehicle;
        return true;
    }
}
