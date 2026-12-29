// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Hatch;

/// <summary>
/// Люк танка. Открыт — музыка и звуки салона слышны снаружи громче (и наоборот).
/// Заперт — снаружи не войти. Заварен — ни войти, ни выйти, пока не разварят сваркой (снаружи или изнутри).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyTankHatchComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Open;

    [DataField, AutoNetworkedField]
    public bool Locked;

    [DataField, AutoNetworkedField]
    public bool Welded;

    /// <summary>Заварить или разварить люк — долго: шов по всему периметру.</summary>
    [DataField]
    public float WeldTime = 4f;

    [DataField]
    public float WeldFuel = 5f;

    [DataField]
    public SoundSpecifier OpenSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/hatch_open.ogg");

    [DataField]
    public SoundSpecifier CloseSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/hatch_close.ogg");

    [DataField]
    public SoundSpecifier SealedCloseSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/hatch_sealed_close.ogg");

    [DataField]
    public SoundSpecifier LockSound = new SoundPathSpecifier("/Audio/Machines/boltsdown.ogg");

    [DataField]
    public SoundSpecifier UnlockSound = new SoundPathSpecifier("/Audio/Machines/boltsup.ogg");
}

/// <summary>Изнутри люком управляют с точки выхода (метка VehicleExitArea в интерьере).</summary>
[RegisterComponent]
public sealed partial class DutyTankHatchPanelComponent : Component;

/// <summary>Кресло командира: выдаёт действия «Люк» и «Запор люка».</summary>
[RegisterComponent]
public sealed partial class DutyTankHatchSeatComponent : Component
{
    [DataField]
    public EntProtoId ToggleAction = "DutyActionTankHatchToggle";

    [DataField]
    public EntProtoId LockAction = "DutyActionTankHatchLock";
}

/// <summary>Командир на месте; хранит выданные действия, чтобы снять их при выходе из кресла.</summary>
[RegisterComponent]
public sealed partial class DutyTankHatchCrewComponent : Component
{
    [ViewVariables]
    public EntityUid Tank;

    [ViewVariables]
    public EntityUid? ToggleAction;

    [ViewVariables]
    public EntityUid? LockAction;
}

public sealed partial class DutyTankHatchToggleActionEvent : InstantActionEvent;

public sealed partial class DutyTankHatchLockActionEvent : InstantActionEvent;

/// <summary>
/// Заварка или срезание шва. Целевое состояние зашито в событие: два параллельных DoAfter с разных сторон
/// (снаружи и с панели в салоне) не должны переключить люк туда-сюда, а должны привести его к одному и тому же.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class DutyTankHatchWeldDoAfterEvent : DoAfterEvent
{
    /// <summary>Каким должно стать <c>Welded</c> по завершении.</summary>
    public bool TargetWelded;

    public DutyTankHatchWeldDoAfterEvent()
    {
    }

    public DutyTankHatchWeldDoAfterEvent(bool targetWelded)
    {
        TargetWelded = targetWelded;
    }

    public override DoAfterEvent Clone()
    {
        return new DutyTankHatchWeldDoAfterEvent(TargetWelded);
    }
}
