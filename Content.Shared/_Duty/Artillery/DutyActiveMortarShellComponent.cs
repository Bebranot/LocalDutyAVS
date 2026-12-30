// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Серверный трекер летящего снаряда миномёта с повторной проверкой защищённой зоны перед детонацией.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyActiveMortarShellComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Shooter;

    [DataField, AutoNetworkedField]
    public EntityUid? Mortar;

    [DataField, AutoNetworkedField]
    public MapCoordinates TargetMapCoords;

    [DataField, AutoNetworkedField]
    public EntityUid? MapUid;

    [DataField, AutoNetworkedField]
    public EntityUid? GridUid;

    [DataField, AutoNetworkedField]
    public MapCoordinates FiredFromCoords;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan ImpactTime;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan IncomingSoundTime;

    [DataField, AutoNetworkedField]
    public bool IncomingSoundPlayed;

    [DataField, AutoNetworkedField]
    public bool IsCancelled;

    // ── Снимок параметров боеприпаса на момент выстрела ───────────────────────

    [DataField, AutoNetworkedField]
    public DutyMortarShellType ShellType = DutyMortarShellType.HE;

    [DataField, AutoNetworkedField]
    public float SafetyRadius = 10f;

    [DataField, AutoNetworkedField]
    public float ImpactCameraShakeIntensity = 2.6f;

    [DataField, AutoNetworkedField]
    public float ImpactCameraShakeRange = 28f;

    [DataField, AutoNetworkedField]
    public float IncomingSoundRange = 28f;

    [DataField, AutoNetworkedField]
    public float ImpactSoundCloseRange = 22f;

    [DataField, AutoNetworkedField]
    public float ImpactSoundDistantRange = 95f;

    [DataField, AutoNetworkedField]
    public string ExplosionPrototype = "DutySVOVehicleWreck";

    [DataField, AutoNetworkedField]
    public float TotalIntensity = 120f;

    [DataField, AutoNetworkedField]
    public float Slope = 4f;

    [DataField, AutoNetworkedField]
    public float MaxIntensity = 18f;

    [DataField, AutoNetworkedField]
    public float TileBreakScale = 0f;

    [DataField, AutoNetworkedField]
    public int MaxTileBreak = 0;

    [DataField, AutoNetworkedField]
    public bool CanCreateVacuum = false;

    [DataField, AutoNetworkedField]
    public EntProtoId ProjectilePrototype = "BulletHeavyRifle";

    [DataField, AutoNetworkedField]
    public int ProjectileCount = 36;

    [DataField, AutoNetworkedField]
    public float ProjectileSpeed = 32f;

    [DataField, AutoNetworkedField]
    public float Spread = 360f;

    [DataField, AutoNetworkedField]
    public float FragExplosionIntensity = 35f;

    [DataField, AutoNetworkedField]
    public float FragExplosionSlope = 6f;

    [DataField, AutoNetworkedField]
    public float FragExplosionMaxIntensity = 8f;

    [DataField, AutoNetworkedField]
    public EntProtoId SmokePrototype = "Smoke";

    [DataField, AutoNetworkedField]
    public string SmokeReagent = "Ash";

    [DataField, AutoNetworkedField]
    public float SmokeSolutionVolume = 100f;

    [DataField, AutoNetworkedField]
    public float SmokeDuration = 22f;

    [DataField, AutoNetworkedField]
    public int SmokeSpread = 10;

    [DataField, AutoNetworkedField]
    public Color SmokeColor = new(0.82f, 0.84f, 0.82f, 0.9f);

    [DataField, AutoNetworkedField]
    public EntProtoId FlarePrototype = "DutySVOMortarFlare";

    [DataField, AutoNetworkedField]
    public float FlareDuration = 120f;

    [DataField, AutoNetworkedField]
    public Color FlareLightColor = Color.FromHex("#FFE0A3");

    [DataField, AutoNetworkedField]
    public float FlareLightEnergy = 4.0f;

    [DataField, AutoNetworkedField]
    public float FlareLightRadius = 18f;

    [DataField, AutoNetworkedField]
    public SoundSpecifier? TravelSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_travel.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? ImpactSoundClose = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_impact_close.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? ImpactSoundDistant = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_impact_distant.ogg");
}
