// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Система дымовых гранат 902В «Туча» на танке: залп веером вперёд башни. Гранаты заряжают снаружи
/// обычной дымовой гранатой (клик по танку).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyTankSmokeLauncherComponent : Component
{
    [DataField, AutoNetworkedField]
    public int Grenades = 12;

    [DataField]
    public int MaxGrenades = 12;

    /// <summary>Гранат в одном залпе.</summary>
    [DataField]
    public int Salvo = 4;

    /// <summary>Полуширина веера, градусы.</summary>
    [DataField]
    public float SpreadDegrees = 30f;

    /// <summary>Дальность разрыва, клеток.</summary>
    [DataField]
    public float Range = 6f;

    /// <summary>Пауза между залпами, с.</summary>
    [DataField]
    public float Cooldown = 2f;

    [DataField]
    public float SmokeDuration = 20f;

    [DataField]
    public int SmokeSpread = 20;

    /// <summary>Облако дыма; им же определяется, какие гранаты годятся для перезарядки.</summary>
    [DataField]
    public EntProtoId SmokePrototype = "Smoke";

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextFire;

    [DataField]
    public SoundSpecifier FireSound = new SoundCollectionSpecifier("DutyT90SmokeLauncherFire");

    [DataField]
    public SoundSpecifier BurstSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Weapons/smoke_grenade_burst.ogg");
}

/// <summary>Кресло, с которого можно стрелять дымовыми гранатами (командир, наводчик).</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankSmokeSeatComponent : Component
{
    [DataField]
    public EntProtoId Action = "DutyActionTankSmoke";
}

/// <summary>Действие «Дымовая завеса» на хотбаре.</summary>
public sealed partial class DutyTankSmokeActionEvent : InstantActionEvent
{
}
