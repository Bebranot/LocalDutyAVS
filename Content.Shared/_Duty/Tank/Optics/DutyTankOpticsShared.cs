// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Tank.Optics;

/// <summary>
/// Общие ограничения и вспомогательные проверки для командирской и наводческой оптики Т-90М.
/// </summary>
public static class DutyTankOpticsShared
{
    public const float MinZoomMultiplier = 1.0f;
    public const float MaxZoomMultiplier = 1.5f;
    public const float MaxAllowedZoom = 1.5f;
    public const float MaxCommanderExtraPvsScale = 1.0f;
    public const float MaxGunnerExtraPvsScale = 1.5f;
    public const float MaxCommanderExtraCursorOffset = 8.0f;
    public const float MaxGunnerCursorOffset = 8.5f;
    public const float MaxGunnerBarrelLead = 4.0f;
    public const float MaxGunnerTotalOffset = 10.5f;
    public const float MinCursorOffsetSpeed = 0.05f;
    public const float DegradedOpticsThreshold = 0.5f;

    /// <summary>
    /// Рассчитывает итоговый зум в режиме оптики, строго соблюдая серверный потолок <see cref="MaxAllowedZoom"/>.
    /// </summary>
    public static Vector2 ComputeDesiredZoom(Vector2 savedTargetZoom, Vector2 savedMaxZoom, float zoomMultiplier)
    {
        var factor = Math.Clamp(zoomMultiplier, MinZoomMultiplier, MaxZoomMultiplier);
        var desiredZoom = savedTargetZoom * factor;
        var maxAllowed = new Vector2(
            MathF.Max(savedMaxZoom.X, MaxAllowedZoom),
            MathF.Max(savedMaxZoom.Y, MaxAllowedZoom));

        return Vector2.Clamp(desiredZoom, SharedContentEyeSystem.MinZoom, maxAllowed);
    }

    /// <summary>Проверка, что сущность удалена или уже завершает существование.</summary>
    public static bool IsTerminatingOrDeleted(EntityUid uid, IEntityManager entMan)
    {
        return entMan.Deleted(uid) ||
               (entMan.TryGetComponent<MetaDataComponent>(uid, out var meta) &&
                meta.EntityLifeStage >= EntityLifeStage.Terminating);
    }

    /// <summary>Смотрит ли игрок сейчас наружу (а не внутрь интерьера танка).</summary>
    public static bool IsOutsideView(EntityUid user, IEntityManager entMan)
    {
        if (entMan.TryGetComponent<VehicleViewToggleComponent>(user, out var toggle))
            return toggle.IsOutside;

        if (!entMan.TryGetComponent<EyeComponent>(user, out var eye) ||
            eye.Target is not { } target ||
            IsTerminatingOrDeleted(target, entMan))
        {
            return false;
        }

        return entMan.GetComponent<TransformComponent>(target).MapID !=
               entMan.GetComponent<TransformComponent>(user).MapID;
    }

    /// <summary>Не уничтожен ли корпус танка и существует ли сущность.</summary>
    public static bool IsTankOperational(EntityUid tank, IEntityManager entMan)
    {
        if (IsTerminatingOrDeleted(tank, entMan))
            return false;

        if (entMan.TryGetComponent<HardpointIntegrityComponent>(tank, out var integrity) &&
            integrity.Integrity <= 0f)
        {
            return false;
        }

        return true;
    }

    /// <summary>Работает ли оптика и не уничтожен ли танк.</summary>
    public static bool IsOpticsUsable(EntityUid tank, IEntityManager entMan, DutyTankModulesSystem modules)
    {
        return IsTankOperational(tank, entMan) && modules.IsWorking(tank, DutyTankModule.Optics);
    }
}

/// <summary>
/// Кратковременное возмущение прицела (отдача, близкий разрыв, попадание по броне).
/// Поднимается локально на сущности игрока или широковещательно; амплитуда строго ограничена клиентом.
/// </summary>
[ByRefEvent]
public readonly record struct DutyTankOpticsDisturbanceEvent(EntityUid Tank, float Intensity, float Duration);

/// <summary>
/// Кресло наводчика, с которого доступен дальнобойный стабилизированный прицел (Сосна-У).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankGunnerOpticsSeatComponent : Component
{
    [DataField]
    public EntProtoId Action = "DutyActionTankGunnerOptics";

    /// <summary>Множитель отдаления камеры в режиме прицела (ограничивается серверным потолком).</summary>
    [DataField]
    public float ZoomMultiplier = 1.4f;

    /// <summary>Дополнительный множитель PVS при активном прицеле и внешнем обзоре.</summary>
    [DataField]
    public float ExtraPvsScale = 1.25f;

    /// <summary>Максимальное смещение камеры за курсором (в тайлах).</summary>
    [DataField]
    public float ExtraCursorOffset = 7.5f;

    /// <summary>Вынос камеры вдоль оси ствола для 125-мм орудия (в тайлах).</summary>
    [DataField]
    public float BarrelLeadCannon = 3.0f;

    /// <summary>Вынос камеры вдоль оси ствола для вспомогательного/спаренного оружия (в тайлах).</summary>
    [DataField]
    public float BarrelLeadSecondary = 1.5f;

    /// <summary>Общий потолок смещения камеры (курсор + вынос вдоль ствола, в тайлах).</summary>
    [DataField]
    public float MaxTotalOffset = 10.0f;

    /// <summary>Скорость сглаживания камеры в режиме прицела.</summary>
    [DataField]
    public float CursorOffsetSpeed = 0.55f;

    [DataField]
    public SoundSpecifier ToggleOnSound =
        new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/optics_toggle_on.ogg", AudioParams.Default.WithVolume(-6f));

    [DataField]
    public SoundSpecifier ToggleOffSound =
        new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/optics_toggle_off.ogg", AudioParams.Default.WithVolume(-6f));
}

/// <summary>
/// Выдаётся наводчику, пока он пристёгнут к креслу с <see cref="DutyTankGunnerOpticsSeatComponent"/>.
/// Полностью независим от <see cref="DutyTankCommanderOpticsUserComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class DutyTankGunnerOpticsUserComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Tank;

    [DataField, AutoNetworkedField]
    public EntityUid? Action;

    [DataField, AutoNetworkedField]
    public bool Active;

    [DataField, AutoNetworkedField]
    public float ZoomMultiplier = 1.4f;

    [DataField, AutoNetworkedField]
    public float ExtraPvsScale = 1.25f;

    [DataField, AutoNetworkedField]
    public float ExtraCursorOffset = 7.5f;

    [DataField, AutoNetworkedField]
    public float BarrelLeadCannon = 3.0f;

    [DataField, AutoNetworkedField]
    public float BarrelLeadSecondary = 1.5f;

    [DataField, AutoNetworkedField]
    public float MaxTotalOffset = 10.0f;

    [DataField, AutoNetworkedField]
    public float CursorOffsetSpeed = 0.55f;

    /// <summary>Исходный зум до включения прицела (только сервер, для точного восстановления).</summary>
    [ViewVariables]
    public Vector2 SavedTargetZoom = Vector2.One;

    [ViewVariables]
    public Vector2 SavedMaxZoom = Vector2.One;

    [ViewVariables]
    public bool HasSavedZoom;
}

/// <summary>Действие «Прицел наводчика (Сосна-У)» на хотбаре.</summary>
public sealed partial class DutyTankGunnerOpticsActionEvent : InstantActionEvent;
