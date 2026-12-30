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
/// Общая логика дальнобойного прицела наводчика Т-90М (Сосна-У).
/// Добавляет ограниченный PVS-бонус только при активном прицеле, внешнем обзоре и исправной оптике/корпусе.
/// </summary>
public abstract class SharedDutyTankGunnerOpticsSystem : EntitySystem
{
    [Dependency] protected readonly SharedContentEyeSystem ContentEye = default!;
    [Dependency] protected readonly MobStateSystem MobState = default!;
    [Dependency] protected readonly DutyTankModulesSystem Modules = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, GetEyePvsScaleEvent>(OnGetEyePvsScale);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DutyTankGunnerOpticsUserComponent, VehicleViewToggledEvent>(OnViewToggled);
    }

    private void OnGetEyePvsScale(Entity<DutyTankGunnerOpticsUserComponent> ent, ref GetEyePvsScaleEvent args)
    {
        if (!ent.Comp.Active || !IsOutsideView(ent.Owner))
            return;

        if (ent.Comp.Tank is { } tank && !DutyTankOpticsShared.IsOpticsUsable(tank, EntityManager, Modules))
            return;

        args.Scale += Math.Clamp(ent.Comp.ExtraPvsScale, 0f, DutyTankOpticsShared.MaxGunnerExtraPvsScale);
    }

    private void OnHandleState(Entity<DutyTankGunnerOpticsUserComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        RefreshPvsScale(ent.Owner);
    }

    private void OnStartup(Entity<DutyTankGunnerOpticsUserComponent> ent, ref ComponentStartup args)
    {
        RefreshPvsScale(ent.Owner);
    }

    protected virtual void OnShutdown(Entity<DutyTankGunnerOpticsUserComponent> ent, ref ComponentShutdown args)
    {
        RefreshPvsScale(ent.Owner);
    }

    protected virtual void OnViewToggled(Entity<DutyTankGunnerOpticsUserComponent> ent, ref VehicleViewToggledEvent args)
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
        return DutyTankOpticsShared.IsOutsideView(user, EntityManager);
    }

    /// <summary>Может ли игрок сейчас пользоваться прицелом наводчика.</summary>
    public bool CanUseOptics(EntityUid user, out EntityUid tank)
    {
        tank = EntityUid.Invalid;

        if (!MobState.IsAlive(user))
            return false;

        if (!TryComp<BuckleComponent>(user, out var buckle) || buckle.BuckledTo is not { } seat)
            return false;

        if (!HasComp<DutyTankGunnerOpticsSeatComponent>(seat))
            return false;

        if (!TryComp<VehicleWeaponsOperatorComponent>(user, out var op) ||
            op.Vehicle is not { } vehicle ||
            !DutyTankOpticsShared.IsTankOperational(vehicle, EntityManager) ||
            !HasComp<VehicleEnterComponent>(vehicle))
        {
            return false;
        }

        tank = vehicle;
        return true;
    }
}
