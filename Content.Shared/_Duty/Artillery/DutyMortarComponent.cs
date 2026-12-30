// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Полевой переносной миномёт расчётного типа (адаптация RMC-14 M402 под LocalDutyAVS).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class DutyMortarComponent : Component
{
    [DataField, AutoNetworkedField]
    public string ContainerId = "duty_mortar_shell";

    [DataField, AutoNetworkedField]
    public bool Deployed;

    /// <summary>
    /// Прототип переносного комплекта при сворачивании (если отличается от текущего — выполняется замена сущности).
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntProtoId? KitPrototype = "DutySVOMortarKit";

    /// <summary>
    /// Прототип развёрнутого миномёта (если отличается от текущего — выполняется замена сущности).
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntProtoId? MortarPrototype = "DutySVOMortar";

    [DataField, AutoNetworkedField]
    public int TargetX;

    [DataField, AutoNetworkedField]
    public int TargetY;

    [DataField, AutoNetworkedField]
    public int DialX;

    [DataField, AutoNetworkedField]
    public int DialY;

    [DataField, AutoNetworkedField]
    public int MaxTarget = 500;

    [DataField, AutoNetworkedField]
    public int MaxDial = 15;

    [DataField, AutoNetworkedField]
    public float MinimumRange = 20f;

    [DataField, AutoNetworkedField]
    public float MaximumRange = 160f;

    [DataField, AutoNetworkedField]
    public TimeSpan TravelDelay = TimeSpan.FromSeconds(4.5);

    [DataField, AutoNetworkedField]
    public TimeSpan FireDelay = TimeSpan.FromSeconds(3.0);

    [DataField, AutoNetworkedField]
    public int[] FireRandomOffset = new[] { -1, 0, 0, 1 };

    [DataField, AutoNetworkedField]
    public EntityUid? LoadedShell;

    [DataField, AutoNetworkedField]
    public bool IsFiring;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan LastFiredAt;

    [DataField, AutoNetworkedField]
    public TimeSpan DeployDoAfter = TimeSpan.FromSeconds(4.0);

    [DataField, AutoNetworkedField]
    public TimeSpan PackDoAfter = TimeSpan.FromSeconds(3.0);

    [DataField, AutoNetworkedField]
    public TimeSpan LoadDoAfter = TimeSpan.FromSeconds(1.5);

    [DataField, AutoNetworkedField]
    public TimeSpan UnloadDoAfter = TimeSpan.FromSeconds(1.0);

    [DataField, AutoNetworkedField]
    public TimeSpan DialDoAfter = TimeSpan.FromSeconds(1.0);

    [DataField, AutoNetworkedField]
    public TimeSpan TargetDoAfter = TimeSpan.FromSeconds(2.0);

    [DataField, AutoNetworkedField]
    public TimeSpan LinkDesignatorDoAfter = TimeSpan.FromSeconds(2.5);

    [DataField, AutoNetworkedField]
    public EntityUid? LinkedDesignator;

    [DataField, AutoNetworkedField]
    public bool LaserTargetingMode;

    [DataField, AutoNetworkedField]
    public EntityWhitelist? AllowedShellWhitelist;

    [DataField, AutoNetworkedField]
    public string FixtureId = "mortar";

    [DataField, AutoNetworkedField]
    public float MaxOperateRange = 2.5f;

    [DataField, AutoNetworkedField]
    public float FireCameraShakeIntensity = 1.4f;

    [DataField, AutoNetworkedField]
    public float FireCameraShakeRange = 10f;

    [DataField, AutoNetworkedField]
    public SoundSpecifier? DeploySound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_unpack.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? PackSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_unpack.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? LoadSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_reload.ogg", AudioParams.Default.WithVariation(0.2f));

    [DataField, AutoNetworkedField]
    public SoundSpecifier? UnloadSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_reload.ogg", AudioParams.Default.WithVariation(0.2f));

    [DataField, AutoNetworkedField]
    public SoundSpecifier? FireSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_fire.ogg", AudioParams.Default.AddVolume(4f));

    [DataField, AutoNetworkedField]
    public SoundSpecifier? DialSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_click.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? TargetSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_click.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? IncomingSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_travel.ogg");
}
