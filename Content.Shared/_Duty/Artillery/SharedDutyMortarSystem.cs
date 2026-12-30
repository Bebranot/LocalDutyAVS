// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Общая часть системы миномёта: расчёт координат/азимута/разброса, осмотр и контекстные глаголы.
/// Все мутирующие действия выполняются авторитетно на сервере.
/// </summary>
public abstract class SharedDutyMortarSystem : EntitySystem
{
    [Dependency] protected ActionBlockerSystem ActionBlocker = default!;
    [Dependency] protected SharedContainerSystem Container = default!;
    [Dependency] protected EntityWhitelistSystem Whitelist = default!;
    [Dependency] protected INetManager Net = default!;
    [Dependency] protected SharedPopupSystem Popup = default!;
    [Dependency] protected IGameTiming Timing = default!;
    [Dependency] protected SharedTransformSystem TransformSys = default!;
    [Dependency] protected SharedUserInterfaceSystem Ui = default!;
    [Dependency] protected DutyArtilleryZoneSystem Zones = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutyMortarComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<DutyMortarComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<DutyMortarComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<DutyMortarComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
    }

    /// <summary>
    /// Вычисляет азимут в градусах по компасу (0° = север / +Y, 90° = восток / +X).
    /// </summary>
    public static float ComputeAzimuthDegrees(Vector2 from, Vector2 to)
    {
        var delta = to - from;
        if (delta.LengthSquared() <= 0.0001f)
            return 0f;

        var rad = MathF.Atan2(delta.X, delta.Y);
        var deg = MathHelper.RadiansToDegrees(rad);
        return (deg + 360f) % 360f;
    }

    /// <summary>
    /// Максимальный радиус случайного отклонения для проверки защищённых зон.
    /// </summary>
    public static float GetMaxDispersion(DutyMortarComponent mortar)
    {
        if (mortar.LaserTargetingMode)
            return 0f;

        if (mortar.FireRandomOffset is not { Length: > 0 } offsets)
            return 0f;

        var maxAbs = 0;
        for (var i = 0; i < offsets.Length; i++)
        {
            var abs = Math.Abs(offsets[i]);
            if (abs > maxAbs)
                maxAbs = abs;
        }

        // Разброс применяется независимо по X и Y, поэтому максимальная диагональ = maxAbs * sqrt(2).
        return maxAbs * MathF.Sqrt(2f);
    }

    /// <summary>
    /// Возвращает эффективную точку прицеливания в мировых координатах.
    /// </summary>
    public bool TryGetEffectiveTarget(
        Entity<DutyMortarComponent> mortar,
        out Vector2i effectiveTarget,
        out MapCoordinates targetMapCoords)
    {
        var mortarCoords = TransformSys.GetMapCoordinates(mortar);

        if (mortar.Comp.LaserTargetingMode &&
            mortar.Comp.LinkedDesignator is { } designator &&
            Exists(designator) &&
            TryComp<DutyRangefinderComponent>(designator, out var rf) &&
            rf.HasMeasurement &&
            rf.LastMapId == mortarCoords.MapId)
        {
            var rx = (int) MathF.Round(rf.LastTargetX);
            var ry = (int) MathF.Round(rf.LastTargetY);
            effectiveTarget = new Vector2i(rx, ry);
            targetMapCoords = new MapCoordinates(new Vector2(rf.LastTargetX, rf.LastTargetY), rf.LastMapId);
            return true;
        }

        var tx = mortar.Comp.TargetX + mortar.Comp.DialX;
        var ty = mortar.Comp.TargetY + mortar.Comp.DialY;
        effectiveTarget = new Vector2i(tx, ty);
        targetMapCoords = new MapCoordinates(new Vector2(tx, ty), mortarCoords.MapId);
        return true;
    }

    /// <summary>
    /// Проверяет, совместим ли снаряд с данным миномётом.
    /// </summary>
    public bool IsShellCompatible(DutyMortarComponent mortar, EntityUid shell)
    {
        if (!HasComp<DutyMortarShellComponent>(shell))
            return false;

        return Whitelist.IsWhitelistPassOrNull(mortar.AllowedShellWhitelist, shell);
    }

    /// <summary>
    /// Возвращает текущий загруженный снаряд из контейнера миномёта.
    /// </summary>
    public EntityUid? GetLoadedShell(Entity<DutyMortarComponent> mortar)
    {
        if (!Container.TryGetContainer(mortar, mortar.Comp.ContainerId, out var container))
            return mortar.Comp.LoadedShell is { } fallback && Exists(fallback) ? fallback : null;

        if (container.ContainedEntities.Count == 0)
            return null;

        return container.ContainedEntities[0];
    }

    private void OnExamined(Entity<DutyMortarComponent> mortar, ref ExaminedEvent args)
    {
        if (!mortar.Comp.Deployed)
        {
            args.PushMarkup(Loc.GetString("duty-mortar-examine-kit"));
            return;
        }

        var mortarCoords = TransformSys.GetMapCoordinates(mortar);
        TryGetEffectiveTarget(mortar, out var effective, out var targetCoords);
        var dist = (targetCoords.Position - mortarCoords.Position).Length();
        var azimuth = ComputeAzimuthDegrees(mortarCoords.Position, targetCoords.Position);

        args.PushMarkup(Loc.GetString("duty-mortar-examine-deployed",
            ("x", effective.X),
            ("y", effective.Y),
            ("dist", dist.ToString("0.0")),
            ("azimuth", azimuth.ToString("0"))));

        if (GetLoadedShell(mortar) is { } shell)
        {
            args.PushMarkup(Loc.GetString("duty-mortar-examine-loaded", ("shell", shell)));
        }
        else
        {
            args.PushMarkup(Loc.GetString("duty-mortar-examine-empty"));
        }

        if (mortar.Comp.LinkedDesignator is { } des && Exists(des))
        {
            args.PushMarkup(Loc.GetString(mortar.Comp.LaserTargetingMode
                ? "duty-mortar-examine-laser-active"
                : "duty-mortar-examine-laser-linked"));
        }
    }

    private void OnUseInHand(Entity<DutyMortarComponent> mortar, ref UseInHandEvent args)
    {
        if (args.Handled || mortar.Comp.Deployed)
            return;

        args.Handled = true;
        TryRequestDeploy(mortar, args.User);
    }

    private void OnInteractUsing(Entity<DutyMortarComponent> mortar, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (HasComp<DutyRangefinderComponent>(args.Used))
        {
            args.Handled = true;
            TryRequestLinkDesignator(mortar, args.Used, args.User);
            return;
        }

        if (HasComp<DutyMortarShellComponent>(args.Used))
        {
            args.Handled = true;
            TryRequestLoadShell(mortar, args.Used, args.User);
        }
    }

    private void OnGetVerbs(Entity<DutyMortarComponent> mortar, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !ActionBlocker.CanInteract(args.User, mortar))
            return;

        var user = args.User;

        if (!mortar.Comp.Deployed)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-mortar-verb-deploy"),
                Act = () => TryRequestDeploy(mortar, user),
                Priority = 10,
            });
            return;
        }

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("duty-mortar-verb-open-ui"),
            Act = () => TryRequestOpenUi(mortar, user),
            Priority = 10,
        });

        var loaded = GetLoadedShell(mortar);
        if (loaded != null)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-mortar-verb-fire"),
                Act = () => TryRequestFire(mortar, user),
                Priority = 9,
            });

            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-mortar-verb-unload"),
                Act = () => TryRequestUnloadShell(mortar, user),
                Priority = 8,
            });
        }
        else if (!mortar.Comp.IsFiring)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("duty-mortar-verb-pack"),
                Act = () => TryRequestPack(mortar, user),
                Priority = 7,
            });
        }
    }

    protected virtual void TryRequestDeploy(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
    }

    protected virtual void TryRequestPack(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
    }

    protected virtual void TryRequestLoadShell(Entity<DutyMortarComponent> mortar, EntityUid shell, EntityUid user)
    {
    }

    protected virtual void TryRequestUnloadShell(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
    }

    protected virtual void TryRequestLinkDesignator(Entity<DutyMortarComponent> mortar, EntityUid designator, EntityUid user)
    {
    }

    protected virtual void TryRequestOpenUi(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
    }

    protected virtual void TryRequestFire(Entity<DutyMortarComponent> mortar, EntityUid user)
    {
    }
}
