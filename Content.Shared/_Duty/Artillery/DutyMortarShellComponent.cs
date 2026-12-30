// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Параметры миномётного выстрела (ОФ, осколочный, дымовой, осветительный).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyMortarShellComponent : Component
{
    [DataField, AutoNetworkedField]
    public DutyMortarShellType ShellType = DutyMortarShellType.HE;

    /// <summary>
    /// Защитный буфер радиуса поражения для проверки запрещённых зон (тайлов).
    /// </summary>
    [DataField, AutoNetworkedField]
    public float SafetyRadius = 10f;

    [DataField, AutoNetworkedField]
    public TimeSpan LoadDelay = TimeSpan.FromSeconds(1.5);

    [DataField, AutoNetworkedField]
    public TimeSpan TravelDelay = TimeSpan.FromSeconds(4.5);

    /// <summary>
    /// За сколько секунд до падения проигрывается звук свиста подлёта.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan IncomingWarningOffset = TimeSpan.FromSeconds(2.0);

    [DataField, AutoNetworkedField]
    public float ImpactCameraShakeIntensity = 2.6f;

    [DataField, AutoNetworkedField]
    public float ImpactCameraShakeRange = 28f;

    // ── ОФ (HE) ───────────────────────────────────────────────────────────────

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

    // ── Осколочный (Frag) ─────────────────────────────────────────────────────

    [DataField, AutoNetworkedField]
    public EntProtoId ProjectilePrototype = "BulletHeavyRifle";

    [DataField, AutoNetworkedField]
    public int ProjectileCount = 36;

    [DataField, AutoNetworkedField]
    public float ProjectileSpeed = 32f;

    /// <summary>
    /// Угол разлёта осколков в градусах (360 = круговое поражение).
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Spread = 360f;

    [DataField, AutoNetworkedField]
    public float FragExplosionIntensity = 35f;

    [DataField, AutoNetworkedField]
    public float FragExplosionSlope = 6f;

    [DataField, AutoNetworkedField]
    public float FragExplosionMaxIntensity = 8f;

    // ── Дымовой (Smoke) ───────────────────────────────────────────────────────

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

    // ── Осветительный (Flare) ─────────────────────────────────────────────────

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

    // ── Звуки ─────────────────────────────────────────────────────────────────

    [DataField, AutoNetworkedField]
    public SoundSpecifier? TravelSound = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_travel.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? ImpactSoundClose = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_impact_close.ogg");

    [DataField, AutoNetworkedField]
    public SoundSpecifier? ImpactSoundDistant = new SoundPathSpecifier("/Audio/_Duty/SVO/Artillery/mortar_impact_distant.ogg");
}
