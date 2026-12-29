// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Tank.Optics;

/// <summary>
/// Кресло командира, с которого доступен переключаемый режим оптики (дальнобойное наблюдение ТКН).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankCommanderOpticsSeatComponent : Component
{
    [DataField]
    public EntProtoId Action = "DutyActionTankCommanderOptics";

    /// <summary>Множитель отдаления камеры в режиме оптики (ограничивается серверными пределами).</summary>
    [DataField]
    public float ZoomMultiplier = 1.35f;

    /// <summary>Дополнительный множитель PVS поверх базового обзора командира.</summary>
    [DataField]
    public float ExtraPvsScale = 0.75f;

    /// <summary>Дополнительное смещение камеры за курсором (в тайлах) поверх базового.</summary>
    [DataField]
    public float ExtraCursorOffset = 6f;

    /// <summary>Скорость смещения камеры за курсором в режиме оптики.</summary>
    [DataField]
    public float CursorOffsetSpeed = 0.45f;

    [DataField]
    public SoundSpecifier ToggleOnSound =
        new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/optics_toggle_on.ogg", AudioParams.Default.WithVolume(-6f));

    [DataField]
    public SoundSpecifier ToggleOffSound =
        new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/optics_toggle_off.ogg", AudioParams.Default.WithVolume(-6f));
}

/// <summary>
/// Выдаётся командиру, пока он пристёгнут к креслу с <see cref="DutyTankCommanderOpticsSeatComponent"/>.
/// Хранит состояние режима оптики и ссылку на действие на хотбаре.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class DutyTankCommanderOpticsUserComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Tank;

    [DataField, AutoNetworkedField]
    public EntityUid? Action;

    [DataField, AutoNetworkedField]
    public bool Active;

    [DataField, AutoNetworkedField]
    public float ZoomMultiplier = 1.35f;

    [DataField, AutoNetworkedField]
    public float ExtraPvsScale = 0.75f;

    [DataField, AutoNetworkedField]
    public float ExtraCursorOffset = 6f;

    [DataField, AutoNetworkedField]
    public float CursorOffsetSpeed = 0.45f;

    /// <summary>Исходный зум до включения оптики (только сервер, для точного восстановления).</summary>
    [ViewVariables]
    public Vector2 SavedTargetZoom = Vector2.One;

    [ViewVariables]
    public Vector2 SavedMaxZoom = Vector2.One;

    [ViewVariables]
    public bool HasSavedZoom;
}

/// <summary>Действие «Оптика командира» на хотбаре.</summary>
public sealed partial class DutyTankCommanderOpticsActionEvent : InstantActionEvent;
