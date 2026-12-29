// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.Popups;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._Duty.Tank.Hatch;

/// <summary>
/// Люк танка: командир открывает/закрывает и запирает его с хотбара; изнутри (точка выхода) запереть может любой;
/// заварить и разварить — сваркой и снаружи (альт-клик по танку), и изнутри (альт-клик по точке выхода).
/// Вход и выход блокирует <see cref="VehicleSystem"/> по состоянию этого компонента.
/// Состояние меняет только сервер: действия и глаголы на клиенте тоже срабатывают (предсказание),
/// а мигание попапов и двойной звук от этого никому не нужны.
/// </summary>
public sealed partial class DutyTankHatchSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private VehicleSystem _vehicle = default!;

    private static readonly ProtoId<ToolQualityPrototype> WeldingQuality = SharedToolSystem.WeldingQuality;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyTankHatchSeatComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<DutyTankHatchSeatComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<DutyTankHatchCrewComponent, ComponentShutdown>(OnCrewShutdown);
        SubscribeLocalEvent<DutyTankHatchCrewComponent, DutyTankHatchToggleActionEvent>(OnToggleAction);
        SubscribeLocalEvent<DutyTankHatchCrewComponent, DutyTankHatchLockActionEvent>(OnLockAction);

        SubscribeLocalEvent<DutyTankHatchComponent, GetVerbsEvent<AlternativeVerb>>(OnTankVerbs);
        SubscribeLocalEvent<DutyTankHatchComponent, DutyTankHatchWeldDoAfterEvent>(OnTankWeld);
        SubscribeLocalEvent<DutyTankHatchPanelComponent, GetVerbsEvent<AlternativeVerb>>(OnPanelVerbs);
        SubscribeLocalEvent<DutyTankHatchPanelComponent, DutyTankHatchWeldDoAfterEvent>(OnPanelWeld);
    }

    #region Проверки для VehicleSystem

    /// <summary>Снаружи не войти: люк заперт или заварен.</summary>
    public bool IsEntryBlocked(EntityUid tank)
    {
        return TryComp(tank, out DutyTankHatchComponent? hatch) && (hatch.Locked || hatch.Welded);
    }

    /// <summary>Изнутри не выйти: замок открывается изнутри рукой, а шов — только сваркой.</summary>
    public bool IsExitBlocked(EntityUid tank)
    {
        return TryComp(tank, out DutyTankHatchComponent? hatch) && hatch.Welded;
    }

    #endregion

    #region Действия командира

    private void OnStrapped(Entity<DutyTankHatchSeatComponent> ent, ref StrappedEvent args)
    {
        if (_net.IsClient ||
            !_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) ||
            tank is not { } tankUid ||
            !HasComp<DutyTankHatchComponent>(tankUid))
        {
            return;
        }

        var user = args.Buckle.Owner;
        var crew = EnsureComp<DutyTankHatchCrewComponent>(user);
        ClearActions(crew);
        crew.Tank = tankUid;
        crew.ToggleAction = _actions.AddAction(user, ent.Comp.ToggleAction);
        crew.LockAction = _actions.AddAction(user, ent.Comp.LockAction);
        SyncActions(tankUid);
    }

    private void OnUnstrapped(Entity<DutyTankHatchSeatComponent> ent, ref UnstrappedEvent args)
    {
        if (_net.IsClient)
            return;

        RemCompDeferred<DutyTankHatchCrewComponent>(args.Buckle.Owner);
    }

    private void OnCrewShutdown(Entity<DutyTankHatchCrewComponent> ent, ref ComponentShutdown args)
    {
        ClearActions(ent.Comp);
    }

    private void ClearActions(DutyTankHatchCrewComponent crew)
    {
        if (crew.ToggleAction is { } toggle)
        {
            _actions.RemoveAction(toggle);
            QueueDel(toggle);
        }

        if (crew.LockAction is { } locker)
        {
            _actions.RemoveAction(locker);
            QueueDel(locker);
        }

        crew.ToggleAction = null;
        crew.LockAction = null;
    }

    private void OnToggleAction(Entity<DutyTankHatchCrewComponent> ent, ref DutyTankHatchToggleActionEvent args)
    {
        if (args.Handled || _net.IsClient)
            return;

        args.Handled = true;
        TryToggleOpen(ent.Comp.Tank, ent.Owner);
    }

    private void OnLockAction(Entity<DutyTankHatchCrewComponent> ent, ref DutyTankHatchLockActionEvent args)
    {
        if (args.Handled || _net.IsClient)
            return;

        args.Handled = true;
        TryToggleLock(ent.Comp.Tank, ent.Owner);
    }

    #endregion

    #region Открыть / запереть

    private void TryToggleOpen(EntityUid tank, EntityUid user)
    {
        if (!TryComp(tank, out DutyTankHatchComponent? hatch))
            return;

        if (hatch.Welded)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-hatch-welded-shut"), user, user, PopupType.SmallCaution);
            return;
        }

        // Открыть запертый люк — значит и отпереть его: изнутри замок снимается той же рукой.
        hatch.Open = !hatch.Open;
        if (hatch.Open)
            hatch.Locked = false;

        Dirty(tank, hatch);
        PlayBothSides(hatch.Open ? hatch.OpenSound : hatch.CloseSound, tank, user);
        _popup.PopupEntity(Loc.GetString(hatch.Open ? "duty-tank-hatch-opened" : "duty-tank-hatch-closed"), user, user);
        SyncActions(tank);
    }

    private void TryToggleLock(EntityUid tank, EntityUid user)
    {
        if (!TryComp(tank, out DutyTankHatchComponent? hatch))
            return;

        if (hatch.Welded)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-hatch-welded-shut"), user, user, PopupType.SmallCaution);
            return;
        }

        // Задраить можно только закрытый люк — закрываем его тем же движением.
        hatch.Locked = !hatch.Locked;
        var closed = false;
        if (hatch.Locked && hatch.Open)
        {
            hatch.Open = false;
            closed = true;
        }

        Dirty(tank, hatch);
        if (closed)
            PlayBothSides(hatch.SealedCloseSound, tank, user);
        PlayBothSides(hatch.Locked ? hatch.LockSound : hatch.UnlockSound, tank, user);
        _popup.PopupEntity(Loc.GetString(hatch.Locked ? "duty-tank-hatch-locked" : "duty-tank-hatch-unlocked"), user, user);
        SyncActions(tank);
    }

    /// <summary>Звук люка слышат и снаружи у корпуса, и в салоне у того, кто его дёрнул (это разные карты).</summary>
    private void PlayBothSides(Robust.Shared.Audio.SoundSpecifier sound, EntityUid tank, EntityUid user)
    {
        _audio.PlayPvs(sound, tank);
        if (Transform(user).MapID != Transform(tank).MapID)
            _audio.PlayPvs(sound, user);
    }

    /// <summary>Подсветка действий на хотбаре: «включено» = люк открыт / заперт.</summary>
    private void SyncActions(EntityUid tank)
    {
        if (!TryComp(tank, out DutyTankHatchComponent? hatch))
            return;

        var query = EntityQueryEnumerator<DutyTankHatchCrewComponent>();
        while (query.MoveNext(out _, out var crew))
        {
            if (crew.Tank != tank)
                continue;

            if (crew.ToggleAction is { } toggle)
                _actions.SetToggled(toggle, hatch.Open);

            if (crew.LockAction is { } locker)
                _actions.SetToggled(locker, hatch.Locked);
        }
    }

    #endregion

    #region Сварка

    private void OnTankVerbs(Entity<DutyTankHatchComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        // Снаружи — только заварить/разварить: запирают изнутри.
        AddWeldVerb(ent.Owner, ent.Comp, ent.Owner, ref args);
    }

    private void OnPanelVerbs(Entity<DutyTankHatchPanelComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanInteract ||
            !_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) ||
            tank is not { } tankUid ||
            !TryComp(tankUid, out DutyTankHatchComponent? hatch))
        {
            return;
        }

        AddWeldVerb(tankUid, hatch, ent.Owner, ref args);

        if (hatch.Welded)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(hatch.Locked ? "duty-tank-hatch-verb-unlock" : "duty-tank-hatch-verb-lock"),
            Icon = new SpriteSpecifier.Texture(new ResPath(hatch.Locked
                ? "/Textures/Interface/VerbIcons/unlock.svg.192dpi.png"
                : "/Textures/Interface/VerbIcons/lock.svg.192dpi.png")),
            Priority = 2,
            Act = () =>
            {
                if (_net.IsServer)
                    TryToggleLock(tankUid, user);
            },
        });
    }

    /// <param name="target">Кого держать в пределах досягаемости во время сварки: сам танк снаружи или точка выхода внутри.</param>
    private void AddWeldVerb(EntityUid tank, DutyTankHatchComponent hatch, EntityUid target, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanInteract ||
            args.Using is not { } tool ||
            !_tool.HasQuality(tool, SharedToolSystem.WeldingQuality))
        {
            return;
        }

        var user = args.User;
        var welded = hatch.Welded;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(welded ? "duty-tank-hatch-verb-unweld" : "duty-tank-hatch-verb-weld"),
            Priority = 3,
            Act = () => TryStartWeld(tank, target, user, tool),
        });
    }

    private void TryStartWeld(EntityUid tank, EntityUid target, EntityUid user, EntityUid tool)
    {
        if (!TryComp(tank, out DutyTankHatchComponent? hatch))
            return;

        if (!hatch.Welded && hatch.Open)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-hatch-weld-open"), user, user);
            return;
        }

        // UseTool сам проверит, что сварка зажжена и в ней хватает топлива, и проиграет её звук.
        _tool.UseTool(tool, user, target, hatch.WeldTime, WeldingQuality, new DutyTankHatchWeldDoAfterEvent(!hatch.Welded), hatch.WeldFuel);
    }

    private void OnTankWeld(Entity<DutyTankHatchComponent> ent, ref DutyTankHatchWeldDoAfterEvent args)
    {
        FinishWeld(ent.Owner, ent.Comp, ref args);
    }

    private void OnPanelWeld(Entity<DutyTankHatchPanelComponent> ent, ref DutyTankHatchWeldDoAfterEvent args)
    {
        if (!_vehicle.TryGetVehicleFromInterior(ent.Owner, out var tank) ||
            tank is not { } tankUid ||
            !TryComp(tankUid, out DutyTankHatchComponent? hatch))
        {
            return;
        }

        FinishWeld(tankUid, hatch, ref args);
    }

    private void FinishWeld(EntityUid tank, DutyTankHatchComponent hatch, ref DutyTankHatchWeldDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        if (_net.IsClient)
            return;

        // Уже в нужном состоянии (второй DoAfter доварил то же самое): не переключаем обратно.
        if (hatch.Welded == args.TargetWelded)
            return;

        hatch.Welded = args.TargetWelded;
        if (hatch.Welded)
            hatch.Open = false;

        Dirty(tank, hatch);
        _popup.PopupEntity(Loc.GetString(hatch.Welded ? "duty-tank-hatch-welded" : "duty-tank-hatch-unwelded"), args.User, args.User);
        SyncActions(tank);
    }

    #endregion
}
