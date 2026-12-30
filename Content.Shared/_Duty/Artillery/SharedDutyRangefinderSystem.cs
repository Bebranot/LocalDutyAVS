// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Linq;
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Общая система дальномера / лазерного целеуказателя.
/// Проверяет прямую линию видимости (LOS) по физическому лучу и запрещает просвет сквозь стены/интерьеры.
/// </summary>
public abstract class SharedDutyRangefinderSystem : EntitySystem
{
    [Dependency] protected ActionBlockerSystem ActionBlocker = default!;
    [Dependency] protected INetManager Net = default!;
    [Dependency] protected SharedPhysicsSystem Physics = default!;
    [Dependency] protected SharedPopupSystem Popup = default!;
    [Dependency] protected SharedTransformSystem TransformSys = default!;
    [Dependency] protected SharedUserInterfaceSystem Ui = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyRangefinderComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<DutyRangefinderComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<DutyRangefinderComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<DutyRangefinderComponent, UseInHandEvent>(OnUseInHand);
    }

    /// <summary>
    /// Проверяет наличие прямой видимости (LOS) между пользователем и точкой цели.
    /// Возвращает true только если луч не перекрыт непрозрачным препятствием (стеной, дверью, скалой).
    /// </summary>
    public bool HasLineOfSight(
        EntityUid user,
        EntityUid rangefinder,
        MapCoordinates origin,
        MapCoordinates target,
        float maxRange,
        out float distance)
    {
        distance = 0f;
        if (origin.MapId == MapId.Nullspace || origin.MapId != target.MapId)
            return false;

        var delta = target.Position - origin.Position;
        distance = delta.Length();

        if (!float.IsFinite(distance) || distance > maxRange)
            return false;

        if (distance <= 0.25f)
            return true;

        var dir = delta / distance;
        var ray = new CollisionRay(origin.Position, dir, (int) CollisionGroup.Opaque);

        // Проверяем до чуть меньшего расстояния, чтобы клик по фасаду стены/техники засчитывался,
        // а замер ЗА стеной (внутри интерьера) блокировался.
        var checkLength = MathF.Max(0.1f, distance - 0.6f);
        var state = (user, rangefinder);
        var hit = Physics.IntersectRayWithPredicate(
            origin.MapId,
            ray,
            state,
            static (ent, ignored) => ent == ignored.user || ent == ignored.rangefinder,
            checkLength,
            returnOnFirstHit: true).FirstOrDefault();

        return hit.HitEntity == EntityUid.Invalid;
    }

    private void OnExamined(Entity<DutyRangefinderComponent> ent, ref ExaminedEvent args)
    {
        var comp = ent.Comp;
        var modeKey = comp.Mode == DutyRangefinderMode.Designator
            ? "duty-rangefinder-mode-designator"
            : "duty-rangefinder-mode-rangefinder";

        args.PushMarkup(Loc.GetString("duty-rangefinder-examine-mode",
            ("mode", Loc.GetString(modeKey)),
            ("range", comp.MaxRange.ToString("0"))));

        if (comp.HasMeasurement)
        {
            args.PushMarkup(Loc.GetString("duty-rangefinder-examine-last",
                ("x", comp.LastTargetX.ToString("0.0")),
                ("y", comp.LastTargetY.ToString("0.0")),
                ("dist", comp.LastDistance.ToString("0.0")),
                ("azimuth", comp.LastAzimuthDeg.ToString("0"))));
        }

        if (comp.LinkedMortar is { } mortar && Exists(mortar))
        {
            args.PushMarkup(Loc.GetString("duty-rangefinder-examine-linked"));
        }
    }

    private void OnUseInHand(Entity<DutyRangefinderComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        TryRequestOpenUi(ent, args.User);
    }

    private void OnAfterInteract(Entity<DutyRangefinderComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled)
            return;

        // Если клик был по миномёту — связывание обрабатывает миномёт.
        if (args.Target is { } target && HasComp<DutyMortarComponent>(target))
            return;

        var targetCoords = TransformSys.ToMapCoordinates(args.ClickLocation);
        if (targetCoords.MapId == MapId.Nullspace)
            return;

        args.Handled = true;
        TryRequestMeasure(ent, args.User, targetCoords);
    }

    private void OnGetVerbs(Entity<DutyRangefinderComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !ActionBlocker.CanInteract(args.User, ent))
            return;

        var user = args.User;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("duty-rangefinder-verb-open-ui"),
            Act = () => TryRequestOpenUi(ent, user),
            Priority = 10,
        });

        if (ent.Comp.CanDesignate)
        {
            var nextMode = ent.Comp.Mode == DutyRangefinderMode.Rangefinder
                ? DutyRangefinderMode.Designator
                : DutyRangefinderMode.Rangefinder;

            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString(nextMode == DutyRangefinderMode.Designator
                    ? "duty-rangefinder-verb-mode-designator"
                    : "duty-rangefinder-verb-mode-rangefinder"),
                Act = () => TryRequestSetMode(ent, user, nextMode),
                Priority = 9,
            });
        }

        if (ent.Comp.HasMeasurement)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-rangefinder-verb-clear"),
                Act = () => TryRequestClear(ent, user),
                Priority = 8,
            });
        }
    }

    protected virtual void TryRequestOpenUi(Entity<DutyRangefinderComponent> ent, EntityUid user)
    {
    }

    protected virtual void TryRequestMeasure(Entity<DutyRangefinderComponent> ent, EntityUid user, MapCoordinates targetCoords)
    {
    }

    protected virtual void TryRequestSetMode(Entity<DutyRangefinderComponent> ent, EntityUid user, DutyRangefinderMode mode)
    {
    }

    protected virtual void TryRequestClear(Entity<DutyRangefinderComponent> ent, EntityUid user)
    {
    }
}
