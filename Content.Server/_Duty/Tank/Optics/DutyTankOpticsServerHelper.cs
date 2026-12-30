// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._Duty.Tank.Optics;

/// <summary>
/// Общие серверные операции для командирской и наводческой оптики:
/// защита от дублей действий на хотбаре и корректное сохранение/восстановление зума.
/// </summary>
internal static class DutyTankOpticsServerHelper
{
    public static void ApplyZoomBoost(
        EntityUid user,
        float zoomMultiplier,
        ref Vector2 savedTargetZoom,
        ref Vector2 savedMaxZoom,
        ref bool hasSavedZoom,
        IEntityManager entMan,
        SharedContentEyeSystem contentEye)
    {
        if (!entMan.TryGetComponent<ContentEyeComponent>(user, out var eye))
            return;

        if (!hasSavedZoom)
        {
            savedTargetZoom = eye.TargetZoom;
            savedMaxZoom = eye.MaxZoom;
            hasSavedZoom = true;
        }

        var clampedZoom = DutyTankOpticsShared.ComputeDesiredZoom(savedTargetZoom, savedMaxZoom, zoomMultiplier);
        var requiredMax = new Vector2(
            MathF.Max(savedMaxZoom.X, clampedZoom.X),
            MathF.Max(savedMaxZoom.Y, clampedZoom.Y));

        if (requiredMax != eye.MaxZoom)
            contentEye.SetMaxZoom(user, requiredMax, eye);

        contentEye.SetZoom(user, clampedZoom, eye: eye);
    }

    public static void RestoreZoom(
        EntityUid user,
        ref Vector2 savedTargetZoom,
        ref Vector2 savedMaxZoom,
        ref bool hasSavedZoom,
        IEntityManager entMan,
        SharedContentEyeSystem contentEye)
    {
        if (!hasSavedZoom)
            return;

        if (entMan.TryGetComponent<ContentEyeComponent>(user, out var eye))
        {
            contentEye.SetMaxZoom(user, savedMaxZoom, eye);
            contentEye.SetZoom(user, savedTargetZoom, eye: eye);
        }

        hasSavedZoom = false;
    }

    public static EntityUid? ReplaceAction(
        EntityUid user,
        EntityUid? currentAction,
        EntProtoId actionId,
        IEntityManager entMan,
        SharedActionsSystem actions)
    {
        RemoveActionAndDuplicates(user, currentAction, actionId, entMan, actions);
        var granted = actions.AddAction(user, actionId);
        if (granted is { } actionUid)
            actions.SetToggled(actionUid, false);

        return granted;
    }

    public static void RemoveActionAndDuplicates(
        EntityUid user,
        EntityUid? currentAction,
        EntProtoId? actionId,
        IEntityManager entMan,
        SharedActionsSystem actions)
    {
        if (currentAction is { } action && !DutyTankOpticsShared.IsTerminatingOrDeleted(action, entMan))
            RemoveSingleAction(user, action, entMan, actions);

        if (actionId == null)
            return;

        var targetId = actionId.Value.Id;

        if (entMan.TryGetComponent<ActionsComponent>(user, out var actionsComp))
        {
            foreach (var uid in actionsComp.Actions.ToArray())
            {
                if (IsPrototype(uid, targetId, entMan))
                    RemoveSingleAction(user, uid, entMan, actions);
            }
        }

        if (entMan.TryGetComponent<ActionsContainerComponent>(user, out var containerComp))
        {
            foreach (var uid in containerComp.Container.ContainedEntities.ToArray())
            {
                if (IsPrototype(uid, targetId, entMan))
                    RemoveSingleAction(user, uid, entMan, actions);
            }
        }
    }

    private static bool IsPrototype(EntityUid uid, string protoId, IEntityManager entMan)
    {
        if (DutyTankOpticsShared.IsTerminatingOrDeleted(uid, entMan) ||
            !entMan.TryGetComponent<MetaDataComponent>(uid, out var meta))
        {
            return false;
        }

        return meta.EntityPrototype?.ID == protoId;
    }

    private static void RemoveSingleAction(
        EntityUid user,
        EntityUid action,
        IEntityManager entMan,
        SharedActionsSystem actions)
    {
        if (DutyTankOpticsShared.IsTerminatingOrDeleted(action, entMan))
            return;

        if (entMan.TryGetComponent<ActionComponent>(action, out var actionComp) &&
            actionComp.AttachedEntity == user)
        {
            actions.RemoveAction(user, action);
        }
        else
        {
            actions.RemoveAction(action);
        }

        if (entMan.EntityExists(action))
            entMan.QueueDeleteEntity(action);
    }
}
