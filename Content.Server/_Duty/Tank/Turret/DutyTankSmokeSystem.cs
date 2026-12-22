// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Audio;
using Content.Server._Duty.Tank.Notice;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Trigger.Components.Effects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Turret;

/// <summary>Действие командира и наводчика: залп дымовыми гранатами; перезарядка кликом дымовой гранаты по танку.</summary>
public sealed partial class DutyTankSmokeSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private DutyTankCombatAudioSystem _combatAudio = default!;
    [Dependency] private DutyTankCrewNoticeSystem _notice = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SmokeSystem _smoke = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;
    [Dependency] private VehicleSystem _vehicle = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankSmokeSeatComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<DutyTankSmokeSeatComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<DutyTankSmokeCrewComponent, DutyTankSmokeActionEvent>(OnAction);
        SubscribeLocalEvent<DutyTankSmokeCrewComponent, ComponentShutdown>(OnCrewShutdown);
        SubscribeLocalEvent<DutyTankSmokeLauncherComponent, InteractUsingEvent>(OnInteractUsing);
    }

    private void OnStrapped(Entity<DutyTankSmokeSeatComponent> ent, ref StrappedEvent args)
    {
        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) ||
            tank is not { } tankUid ||
            !HasComp<DutyTankSmokeLauncherComponent>(tankUid))
        {
            return;
        }

        var user = args.Buckle.Owner;
        var crew = EnsureComp<DutyTankSmokeCrewComponent>(user);
        crew.Tank = tankUid;
        ClearAction(crew);
        crew.Action = _actions.AddAction(user, ent.Comp.Action);

        // Сел посреди перезарядки пусковых — на хотбаре сразу видно остаток, а не «готово».
        if (crew.Action is { } newAction &&
            TryComp(tankUid, out DutyTankSmokeLauncherComponent? launcher) &&
            launcher.NextFire > _timing.CurTime)
        {
            _actions.SetCooldown(newAction, _timing.CurTime, launcher.NextFire);
        }

        var gunner = TryComp(ent, out VehicleWeaponsSeatComponent? seat) && seat.IsPrimaryOperatorSeat;
        _notice.NotifyOne(user, gunner ? "duty-tank-notice-role-gunner" : "duty-tank-notice-role-commander");
    }

    private void OnUnstrapped(Entity<DutyTankSmokeSeatComponent> ent, ref UnstrappedEvent args)
    {
        // Пересел на другое кресло с дымовыми: компонент и действие остаются.
        // Remove сразу, а не Deferred: иначе при пересадке в тот же тик отложенное удаление снесло бы свежевыданное действие.
        var user = args.Buckle.Owner;
        if (args.Buckle.Comp.BuckledTo is { } current &&
            current != ent.Owner &&
            HasComp<DutyTankSmokeSeatComponent>(current))
        {
            return;
        }

        RemComp<DutyTankSmokeCrewComponent>(user);
    }

    private void OnCrewShutdown(Entity<DutyTankSmokeCrewComponent> ent, ref ComponentShutdown args)
    {
        ClearAction(ent.Comp);
    }

    private void ClearAction(DutyTankSmokeCrewComponent crew)
    {
        if (crew.Action is not { } action)
            return;

        _actions.RemoveAction(action);
        QueueDel(action);
        crew.Action = null;
    }

    private void OnAction(Entity<DutyTankSmokeCrewComponent> ent, ref DutyTankSmokeActionEvent args)
    {
        if (args.Handled)
            return;

        var tank = ent.Comp.Tank;
        if (!TryComp(tank, out DutyTankSmokeLauncherComponent? launcher))
            return;

        var now = _timing.CurTime;
        if (now < launcher.NextFire)
            return;

        // Система 902В отстреливает гранаты электрозапалом: без бортового питания пуска нет.
        if (TryComp(tank, out DutyTankEngineComponent? engine) && !engine.Powered)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-smoke-no-power"), tank, ent.Owner);
            return;
        }

        if (launcher.Grenades <= 0)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-smoke-empty"), tank, ent.Owner);
            _notice.NotifyCrew(tank, "duty-tank-notice-smoke-empty", TimeSpan.FromSeconds(10));
            return;
        }

        args.Handled = true;

        var count = Math.Min(launcher.Salvo, launcher.Grenades);

        // Веер идёт от ствола башни; если наводчик ничего не выбрал — от курса корпуса.
        var forward = _transform.GetWorldRotation(tank);
        if (TryComp(ent.Owner, out VehicleWeaponsOperatorComponent? op) &&
            op.SelectedWeapon is { } weapon &&
            _turret.TryGetBarrelWorldRotation(weapon, out var barrel))
        {
            forward = barrel;
        }

        // Гранаты списываем только за облака, которые реально встали: залп в пустоту не тратит боезапас.
        var origin = _transform.GetMapCoordinates(tank);
        var launched = 0;
        for (var i = 0; i < count; i++)
        {
            // Веер по фактическому числу гранат: остаток в 2 штуки ложится симметрично, а не в левую половину.
            var t = count > 1 ? i / (float) (count - 1) : 0.5f;
            var angle = forward + Angle.FromDegrees(-launcher.SpreadDegrees + 2f * launcher.SpreadDegrees * t);
            if (SpawnSmoke(launcher, origin, angle.ToWorldVec()))
                launched++;
        }

        if (launched == 0)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-smoke-no-target"), tank, ent.Owner);
            return;
        }

        launcher.Grenades -= launched;
        launcher.NextFire = now + TimeSpan.FromSeconds(launcher.Cooldown);
        Dirty(tank, launcher);
        _notice.NotifyCrew(tank, "duty-tank-notice-smoke-fired", TimeSpan.Zero, ("left", launcher.Grenades));

        // Пусковые общие у наводчика и командира: перезарядку видно на хотбаре у обоих, а не «молча не нажимается».
        var cooldown = TimeSpan.FromSeconds(launcher.Cooldown);
        var crewQuery = EntityQueryEnumerator<DutyTankSmokeCrewComponent>();
        while (crewQuery.MoveNext(out _, out var crew))
        {
            if (crew.Tank == tank && crew.Action is { } action)
                _actions.SetCooldown(action, cooldown);
        }

        _audio.PlayPvs(launcher.FireSound, tank);
        _combatAudio.PlaySmokeSalvo(tank);
    }

    /// <summary>
    /// Ставит облако на дальности залпа; если там нет плитки, отступает к танку по клетке, пока не найдёт опору.
    /// </summary>
    private bool SpawnSmoke(DutyTankSmokeLauncherComponent launcher, MapCoordinates origin, Vector2 dir)
    {
        for (var dist = launcher.Range; dist >= 1f; dist -= 1f)
        {
            if (TrySpawnSmokeAt(launcher, new MapCoordinates(origin.Position + dir * dist, origin.MapId)))
                return true;
        }

        return false;
    }

    private bool TrySpawnSmokeAt(DutyTankSmokeLauncherComponent launcher, MapCoordinates target)
    {
        if (!_map.TryFindGridAt(target, out var gridUid, out var gridComp))
            return false;

        var coords = _map.MapToGrid(gridUid, target);
        if (!_map.TryGetTileRef(gridUid, gridComp, coords, out var tileRef) || tileRef.Tile.IsEmpty)
            return false;

        var smoke = SpawnAttachedTo(launcher.SmokePrototype, coords.SnapToGrid());
        if (!TryComp(smoke, out SmokeComponent? smokeComp))
        {
            Log.Error($"Smoke prototype {launcher.SmokePrototype} was missing SmokeComponent");
            Del(smoke);
            return false;
        }

        _smoke.StartSmoke(smoke, new Solution(), launcher.SmokeDuration, launcher.SmokeSpread, smokeComp);
        _audio.PlayPvs(launcher.BurstSound, smoke);
        return true;
    }

    private void OnInteractUsing(Entity<DutyTankSmokeLauncherComponent> ent, ref InteractUsingEvent args)
    {
        // Берём только обычные дымовые гранаты: чужие предметы (инструменты, ремонт хардпоинтов) пропускаем.
        if (args.Handled ||
            !TryComp(args.Used, out SmokeOnTriggerComponent? grenade) ||
            grenade.SmokePrototype != ent.Comp.SmokePrototype ||
            grenade.Solution.Contents.Count > 0)
        {
            return;
        }

        args.Handled = true;
        if (ent.Comp.Grenades >= ent.Comp.MaxGrenades)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-smoke-full"), ent.Owner, args.User);
            return;
        }

        ent.Comp.Grenades++;
        Dirty(ent);
        QueueDel(args.Used);
        _popup.PopupEntity(
            Loc.GetString("duty-tank-smoke-loaded", ("count", ent.Comp.Grenades), ("max", ent.Comp.MaxGrenades)),
            ent.Owner,
            args.User);
    }
}

/// <summary>Член экипажа на месте со стрельбой дымовыми гранатами; хранит выданное действие.</summary>
[RegisterComponent]
public sealed partial class DutyTankSmokeCrewComponent : Component
{
    [ViewVariables]
    public EntityUid Tank;

    [ViewVariables]
    public EntityUid? Action;
}
