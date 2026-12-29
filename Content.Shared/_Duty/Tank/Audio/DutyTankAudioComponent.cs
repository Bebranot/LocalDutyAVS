// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Audio;

/// <summary>
/// Разовый звук внутри кабины Т-90М, проигрываемый клиентом с плавным приглушением
/// (ducking) во время активной голосовой реплики экипажа.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankCabinOneShotEvent : EntityEventArgs
{
    public ResolvedSoundSpecifier? Sound;
    public float VolumeDb;
    public bool Duckable = true;
    public float DuckWeight = 1f;
}

/// <summary>
/// Набор звуков танка: петли мотора/гусениц/башни играет клиент (DutyTankAudioSystem),
/// разовые — сервер (DutyTankSoundEventsSystem, боевые и экипажные — DutyTankCombatAudioSystem). Состояния нет, поэтому без автосостояния:
/// настройки приходят из прототипа на обе стороны.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankAudioComponent : Component
{
    private const string Engine = "/Audio/_Duty/T90M/Engine/";
    private const string Turret = "/Audio/_Duty/T90M/Turret/";
    private const string Weapons = "/Audio/_Duty/T90M/Weapons/";
    private const string Impacts = "/Audio/_Duty/T90M/Impacts/";

    // --- Петли (клиент) ---

    [DataField]
    public SoundSpecifier EngineIdle = new SoundPathSpecifier(Engine + "engine_idle_loop.ogg");

    [DataField]
    public SoundSpecifier EngineMid = new SoundPathSpecifier(Engine + "engine_run_mid_loop.ogg");

    [DataField]
    public SoundSpecifier EngineHigh = new SoundPathSpecifier(Engine + "engine_run_high_loop.ogg");

    [DataField]
    public SoundSpecifier EngineIdleInt = new SoundPathSpecifier(Engine + "engine_idle_int_loop.ogg");

    [DataField]
    public SoundSpecifier EngineMidInt = new SoundPathSpecifier(Engine + "engine_run_mid_int_loop.ogg");

    [DataField]
    public SoundSpecifier EngineHighInt = new SoundPathSpecifier(Engine + "engine_run_high_int_loop.ogg");

    [DataField]
    public SoundSpecifier EngineBroken = new SoundPathSpecifier(Engine + "engine_broken_loop.ogg");

    [DataField]
    public SoundSpecifier TracksSlow = new SoundPathSpecifier(Engine + "tracks_slow_loop.ogg");

    [DataField]
    public SoundSpecifier TracksMid = new SoundPathSpecifier(Engine + "tracks_mid_loop.ogg");

    [DataField]
    public SoundSpecifier TracksFast = new SoundPathSpecifier(Engine + "tracks_fast_loop.ogg");

    /// <summary>Низкочастотный гул и вибрация корпуса внутри при движении.</summary>
    [DataField]
    public SoundSpecifier TurbulenceRumble = new SoundPathSpecifier(Engine + "turbulence_rumble_loop.ogg");

    /// <summary>Толчки/удары подвески внутри кабины.</summary>
    [DataField]
    public List<SoundSpecifier> TurbulenceClunk = new()
    {
        new SoundPathSpecifier(Engine + "turbulence_clunk_1.ogg"),
        new SoundPathSpecifier(Engine + "turbulence_clunk_2.ogg"),
        new SoundPathSpecifier(Engine + "turbulence_clunk_3.ogg"),
    };

    [DataField]
    public SoundSpecifier TurretTurn = new SoundPathSpecifier(Turret + "turret_turn_loop.ogg");

    [DataField]
    public SoundSpecifier TurretTurnSlow = new SoundPathSpecifier(Turret + "turret_turn_slow_loop.ogg");

    /// <summary>Скрежет повреждённого привода башни при вращении.</summary>
    [DataField]
    public SoundSpecifier TurretGrind = new SoundPathSpecifier(Turret + "turret_grind_loop.ogg");

    /// <summary>Одиночный звук, когда башня остановилась.</summary>
    [DataField]
    public SoundSpecifier TurretStop = new SoundPathSpecifier(Turret + "turret_turn_stop.ogg");

    /// <summary>Тормоз привода башни при резкой остановке.</summary>
    [DataField]
    public List<SoundSpecifier> TurretBrake = new()
    {
        new SoundPathSpecifier(Turret + "turret_brake_1.ogg"),
        new SoundPathSpecifier(Turret + "turret_brake_2.ogg"),
    };

    // --- Разовые (сервер) ---

    [DataField]
    public SoundSpecifier EngineStart = new SoundPathSpecifier(Engine + "engine_start.ogg");

    [DataField]
    public SoundSpecifier EngineStop = new SoundPathSpecifier(Engine + "engine_stop.ogg");

    [DataField]
    public SoundSpecifier GearsBroken = new SoundPathSpecifier(Engine + "gears_broken.ogg");

    [DataField]
    public SoundSpecifier BrakeSqueak = new SoundPathSpecifier(Engine + "brake_squeak.ogg");

    /// <summary>Тихие толчки при переключении передачи.</summary>
    [DataField]
    public List<SoundSpecifier> GearShift = new()
    {
        new SoundPathSpecifier(Engine + "engine_load_1.ogg"),
        new SoundPathSpecifier(Engine + "engine_load_2.ogg"),
        new SoundPathSpecifier(Engine + "engine_load_3.ogg"),
        new SoundPathSpecifier(Engine + "engine_load_4.ogg"),
    };

    [DataField]
    public List<SoundSpecifier> TracksScreech = new()
    {
        new SoundPathSpecifier(Engine + "tracks_screech_1.ogg"),
        new SoundPathSpecifier(Engine + "tracks_screech_2.ogg"),
    };

    // --- Петля стабилизатора (клиент, только экипажу) ---

    /// <summary>Гул гидравлики стабилизатора вооружения: слышен в башне, пока есть бортовая сеть.</summary>
    [DataField]
    public SoundSpecifier Stabilizer = new SoundPathSpecifier(Turret + "stabilizer_loop.ogg");

    /// <summary>Стабилизатор тише мотора: он фон, а не главный звук кабины.</summary>
    [DataField]
    public float StabilizerGain = 0.35f;

    // --- Пушка (сервер, DutyTankCombatAudioSystem) ---

    /// <summary>Выстрел 125-мм пушки, как его слышно изнутри башни.</summary>
    [DataField]
    public List<SoundSpecifier> CannonFireInt = new()
    {
        new SoundPathSpecifier(Weapons + "cannon_fire_int_1.ogg"),
        new SoundPathSpecifier(Weapons + "cannon_fire_int_2.ogg"),
        new SoundPathSpecifier(Weapons + "cannon_fire_int_3.ogg"),
    };

    /// <summary>Дальний раскат выстрела: ближний звук пушки движок режет на 15 клетках.</summary>
    [DataField]
    public List<SoundSpecifier> CannonFar = new()
    {
        new SoundPathSpecifier(Weapons + "cannon_fire_far_1.ogg"),
        new SoundPathSpecifier(Weapons + "cannon_fire_far_2.ogg"),
        new SoundPathSpecifier(Weapons + "cannon_fire_far_3.ogg"),
    };

    /// <summary>Хвост выстрела на улице (эхо после дульной волны).</summary>
    [DataField]
    public SoundSpecifier CannonTail = new SoundPathSpecifier(Weapons + "cannon_muzzle_tail.ogg");

    /// <summary>Затвор после отката — слышит только экипаж.</summary>
    [DataField]
    public List<SoundSpecifier> CannonBreech = new()
    {
        new SoundPathSpecifier(Weapons + "cannon_breech_mech_1.ogg"),
        new SoundPathSpecifier(Weapons + "cannon_breech_mech_2.ogg"),
    };

    /// <summary>Выброс поддона гильзы через люк башни — слышит только экипаж.</summary>
    [DataField]
    public SoundSpecifier StubEject = new SoundPathSpecifier(Turret + "autoloader_eject_junk.ogg");

    /// <summary>Звуки автомата заряжания внутри башни.</summary>
    [DataField]
    public SoundSpecifier AutoloaderStartInt = new SoundPathSpecifier(Turret + "autoloader_start_int.ogg");

    [DataField]
    public SoundSpecifier AutoloaderCarouselInt = new SoundPathSpecifier(Turret + "autoloader_carousel_int.ogg");

    [DataField]
    public SoundSpecifier AutoloaderRamInt = new SoundPathSpecifier(Turret + "autoloader_ram_int.ogg");

    [DataField]
    public SoundSpecifier AutoloaderEndInt = new SoundPathSpecifier(Turret + "autoloader_end_int.ogg");

    /// <summary>С какой дистанции вместо ближнего звука пушки слышен дальний; чуть меньше 15, чтобы слои перекрылись.</summary>
    [DataField]
    public float CannonFarMinRange = 12f;

    [DataField]
    public float CannonFarMaxRange = 60f;

    // --- Попадания по броне (сервер) ---

    /// <summary>Непробитие средним калибром.</summary>
    [DataField]
    public List<SoundSpecifier> HitNoPenMid = new()
    {
        new SoundPathSpecifier(Impacts + "hit_mid_nopen_1.ogg"),
        new SoundPathSpecifier(Impacts + "hit_mid_nopen_2.ogg"),
    };

    [DataField]
    public SoundSpecifier HitNoPenBig = new SoundPathSpecifier(Impacts + "hit_big_nopen.ogg");

    [DataField]
    public List<SoundSpecifier> Ricochet = new()
    {
        new SoundPathSpecifier(Impacts + "ricochet_1.ogg"),
        new SoundPathSpecifier(Impacts + "ricochet_2.ogg"),
        new SoundPathSpecifier(Impacts + "ricochet_3.ogg"),
    };

    /// <summary>Пробитие бронебойным (снаружи). У взрывчатки свой звук взрыва, ей слой не нужен.</summary>
    [DataField]
    public List<SoundSpecifier> Pierce = new()
    {
        new SoundPathSpecifier(Impacts + "pierce_ap_2.ogg"),
        new SoundPathSpecifier(Impacts + "pierce_aphe.ogg"),
    };

    /// <summary>Удар по корпусу, как его слышат изнутри.</summary>
    [DataField]
    public SoundSpecifier HitInsideBig = new SoundPathSpecifier(Impacts + "hit_inside_big.ogg");

    [DataField]
    public SoundSpecifier HitInside = new SoundPathSpecifier(Impacts + "projectile_impact_inside.ogg");

    /// <summary>Внутренние слои пробития брони.</summary>
    [DataField]
    public List<SoundSpecifier> ArmorPenInt = new()
    {
        new SoundPathSpecifier(Impacts + "armor_pen_int_1.ogg"),
        new SoundPathSpecifier(Impacts + "armor_pen_int_2.ogg"),
    };

    /// <summary>Звон брони/индикатор пробития внутри корпуса.</summary>
    [DataField]
    public SoundSpecifier ArmorPenBell = new SoundPathSpecifier(Impacts + "armor_pen_bell.ogg");

    /// <summary>Детонация/срыв боекомплекта.</summary>
    [DataField]
    public List<SoundSpecifier> CookoffBang = new()
    {
        new SoundPathSpecifier(Impacts + "cookoff_bang_1.ogg"),
        new SoundPathSpecifier(Impacts + "cookoff_bang_2.ogg"),
    };

    /// <summary>Искрит проводка после пробития.</summary>
    [DataField]
    public SoundSpecifier SparksInside = new SoundPathSpecifier(Impacts + "sparks_damaged_inside.ogg");

    /// <summary>Урон, ниже которого попадание по броне не озвучиваем (пули и осколки звучат сами).</summary>
    [DataField]
    public float HitSoundMinDamage = 12f;

    /// <summary>Урон, с которого непробитие звучит как удар крупного калибра.</summary>
    [DataField]
    public float HitSoundBigDamage = 60f;

    // --- Прочее (сервер) ---

    [DataField]
    public SoundSpecifier HatchOpen = new SoundPathSpecifier(Turret + "hatch_open.ogg");

    [DataField]
    public SoundSpecifier HatchClose = new SoundPathSpecifier(Turret + "hatch_close.ogg");

    /// <summary>Шипение пара из радиатора при перегреве.</summary>
    [DataField]
    public SoundSpecifier RadiatorSteam = new SoundPathSpecifier(Impacts + "radiator_steam.ogg");

    [DataField]
    public SoundSpecifier SmokeLauncherInterior = new SoundPathSpecifier(Weapons + "smoke_launcher_interior.ogg");

    [DataField]
    public SoundSpecifier SmokeLauncherFar = new SoundPathSpecifier(Weapons + "smoke_launcher_far_1.ogg");

    /// <summary>Только сервер: пауза между звуками попаданий, чтобы взрыв не озвучивался по разу на тайл.</summary>
    [ViewVariables]
    public TimeSpan NextHitSound;

    // --- Настройка ---

    /// <summary>Общая громкость петель, дБ.</summary>
    [DataField]
    public float LoopVolume = 0f;

    /// <summary>Приглушение корпусом для тех, кто сидит внутри, дБ.</summary>
    [DataField]
    public float InteriorMuffleDb = -4f;

    /// <summary>Временное приглушение петель внутри кабины во время голосовой реплики экипажа, дБ.</summary>
    [DataField]
    public float CrewVoiceDuckDb = -6f;

    /// <summary>Временное приглушение механических разовых звуков (карусель, досыл, затвор, выброс поддона) во время речи, дБ.</summary>
    [DataField]
    public float CrewVoiceDuckMechanicalDb = -10f;

    [DataField]
    public float MaxDistance = 40f;

    [DataField]
    public float ReferenceDistance = 5f;

    [DataField]
    public float RolloffFactor = 1.2f;
}
