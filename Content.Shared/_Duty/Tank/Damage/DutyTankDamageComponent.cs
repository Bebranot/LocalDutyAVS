// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared.DoAfter;
using Content.Shared.Explosion;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Tank.Damage;

/// <summary>Сектор корпуса/ДЗ «Реликт» относительно носа танка.</summary>
[Serializable, NetSerializable]
public enum DutyTankArmorSector : byte
{
    Unknown,
    Front,
    Rear,
    Left,
    Right,
}

/// <summary>
/// Модель повреждений Т-90М: порог рикошета пуль, направленная броня и посекторная ДЗ «Реликт»,
/// попадания по узлам, пожар МТО и ППО, отсчёт возгорания БК (cook-off), сброс гусениц, ремонт и заправка.
/// Здоровье узлов лежит в <see cref="DutyTankModulesComponent"/>, здесь — настройки и серверные таймеры.
/// Состояние не сетевое: клиенту оно не нужно, всё видно через модули.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankDamageComponent : Component
{
    // --- Порог стрелкового оружия и рикошет ---

    /// <summary>
    /// Порог исходного прямого урона одной пули (сумма всех типов урона до модификаторов брони).
    /// Всё, что строго ниже этого значения (для не-взрывных/не-ЭМИ пуль), рикошетит или останавливается с нулевым уроном.
    /// </summary>
    [DataField]
    public float SmallArmsDamageThreshold = 35f;

    /// <summary>Множитель скорости при рикошете пули (часть энергии теряется).</summary>
    [DataField]
    public float RicochetSpeedMultiplier = 0.65f;

    /// <summary>Максимальный разброс угла отражения пули в обе стороны, град.</summary>
    [DataField]
    public float RicochetScatterDegrees = 10f;

    /// <summary>Ограничение оставшегося времени жизни срикошетившей пули, с.</summary>
    [DataField]
    public float RicochetMaxLifetime = 0.45f;

    /// <summary>Минимальная пауза между звуками рикошетов пуль по броне, с.</summary>
    [DataField]
    public float RicochetSoundCooldown = 0.1f;

    // --- Пороги и масштабирование пробития ---

    /// <summary>Эффективный пробивающий урон (после угла, сектора и ДЗ), с которого начинается шанс пробития узлов.</summary>
    [DataField]
    public float HitThreshold = 40f;

    /// <summary>Эффективный пробивающий урон, с которого удар может зацепить сразу два узла.</summary>
    [DataField]
    public float DoubleHitThreshold = 110f;

    /// <summary>Базовый делитель для шанса пробития (effectivePen / scale).</summary>
    [DataField]
    public float PenetrationChanceScale = 190f;

    /// <summary>Нижний и верхний пределы шанса пробития при достижении <see cref="HitThreshold"/>.</summary>
    [DataField]
    public float MinPenetrationChance = 0.12f;

    [DataField]
    public float MaxPenetrationChance = 0.85f;

    /// <summary>Диапазон урона одному узлу при обычном пробитии.</summary>
    [DataField]
    public float ModuleDamageMin = 22f;

    [DataField]
    public float ModuleDamageMax = 44f;

    /// <summary>Потолок урона по одному узлу за одно обычное пробитие (не даёт одному взрыву стереть все узлы).</summary>
    [DataField]
    public float MaxModuleDamagePerHit = 65f;

    /// <summary>Потолок урона по одному узлу при экстремальном пробитии (напр., прямой 125-мм подкалиберный).</summary>
    [DataField]
    public float MaxOvermatchModuleDamage = 85f;

    /// <summary>С этого эффективного пробития действует повышенный потолок урона узлу.</summary>
    [DataField]
    public float OvermatchThreshold = 260f;

    // --- Направленное бронирование и угол встречи ---

    /// <summary>Множитель эффективного пробития спереди (лоб — самый толстый).</summary>
    [DataField]
    public float FrontArmorMultiplier = 0.45f;

    /// <summary>Множитель эффективного пробития с бортов.</summary>
    [DataField]
    public float SideArmorMultiplier = 0.8f;

    /// <summary>Множитель эффективного пробития с кормы (уязвимое МТО, нет ДЗ).</summary>
    [DataField]
    public float RearArmorMultiplier = 1.25f;

    /// <summary>Множитель для внешнего взрыва без установленного направления (ударная волна/фугас рядом).</summary>
    [DataField]
    public float UnknownArmorMultiplier = 0.65f;

    /// <summary>Минимальный множитель при скользящем (рикошетном) угле попадания тяжёлого снаряда.</summary>
    [DataField]
    public float MinObliqueFactor = 0.55f;

    /// <summary>Порог косинуса угла встречи, ниже которого попадание считается сильно наклонным.</summary>
    [DataField]
    public float ObliqueCosThreshold = 0.45f;

    // --- Динамическая защита «Реликт» (по секторам: лоб, левый борт, правый борт) ---

    /// <summary>Максимальный заряд одного сектора ДЗ «Реликт».</summary>
    public const float MaxReliktSectorCharge = 100f;

    /// <summary>
    /// Запас блоков ДЗ «Реликт» по секторам (0..100). Отсутствие ключа означает целый сектор (100).
    /// Корма ДЗ не прикрыта. При поломке хардпоинта <c>armor</c> до 0 ни один сектор не работает.
    /// </summary>
    [DataField]
    public Dictionary<DutyTankArmorSector, float> ReliktSectorCharge = new();

    /// <summary>Множитель шанса и силы пробития при свежем секторе ДЗ для кумулятивных/взрывных ударов.</summary>
    [DataField]
    public float ReliktShapedChargeMultiplier = 0.35f;

    /// <summary>То же для прочих пробивающих ударов (кинетика, тяжёлые пули).</summary>
    [DataField]
    public float ReliktOtherMultiplier = 0.72f;

    /// <summary>Сколько заряда сектора ДЗ снимает одно взрывное/кумулятивное попадание (масштабируется от силы).</summary>
    [DataField]
    public float ReliktExplosiveDepletionBase = 45f;

    /// <summary>Сколько заряда сектора ДЗ снимает одно тяжёлое кинетическое попадание (>= 35 урона).</summary>
    [DataField]
    public float ReliktKineticDepletionBase = 12f;

    /// <summary>Максимальная потеря заряда сектора за одно попадание.</summary>
    [DataField]
    public float ReliktMaxDepletionPerHit = 85f;

    /// <summary>Насколько целый сектор ДЗ ослабляет урон по самому корпусу при взрыве.</summary>
    [DataField]
    public float ReliktHullMitigation = 0.55f;

    // --- Осколки по экипажу ---

    /// <summary>Шанс, что реальное пробитие брони ранит члена экипажа осколками.</summary>
    [DataField]
    public float ShrapnelChance = 0.45f;

    [DataField]
    public float ShrapnelMin = 10f;

    [DataField]
    public float ShrapnelMax = 22f;

    /// <summary>Дополнительный Heat, если пробившее попадание взрывное.</summary>
    [DataField]
    public float ShrapnelHeat = 6f;

    // --- Возгорание и детонация боеукладки (отдельно от поломки АЗ) ---

    /// <summary>Время от начала возгорания боеукладки (cook-off) до детонации, с. Успешное тушение пожара останавливает отсчёт.</summary>
    [DataField]
    public float CookOffDelay = 12f;

    /// <summary>Шанс немедленной детонации при экстремальном прямом пробитии в горящий танк или выбитую БК.</summary>
    [DataField]
    public float AmmoDetonationChance = 0.35f;

    /// <summary>Снарядов в полной карусели АЗ (по описанию автомата заряжания).</summary>
    [DataField]
    public int AmmoFullRounds = 22;

    /// <summary>Если танк не горит, мгновенная детонация возможна только от экстремального эффективного пробития не ниже этого порога.</summary>
    [DataField]
    public float AmmoDetonationMinHit = 360f;

    /// <summary>Урон каждому члену экипажа при детонации: крит или смерть, но не гибель в фарш.</summary>
    [DataField]
    public float AmmoDetonationHeat = 80f;

    [DataField]
    public float AmmoDetonationBlunt = 60f;

    /// <summary>Урон корпусу (целостность хардпоинта рамы) от детонации.</summary>
    [DataField]
    public float AmmoDetonationHullDamage = 400f;

    /// <summary>Тип и сила взрыва: без пролома пола, на пару стен вокруг.</summary>
    [DataField]
    public ProtoId<ExplosionPrototype> AmmoDetonationExplosion = "DutyTank125HE";

    [DataField]
    public float AmmoDetonationIntensity = 500f;

    [DataField]
    public float AmmoDetonationSlope = 3f;

    [DataField]
    public float AmmoDetonationMaxTileIntensity = 15f;

    // --- ЭМИ ---

    /// <summary>На сколько секунд ЭМИ глушит аккумуляторы, привод башни и автомат заряжания.</summary>
    [DataField]
    public float EmpDuration = 15f;

    /// <summary>Боковое ускорение (клеток/с²), выше которого гусеница может слететь.</summary>
    [DataField]
    public float TrackLateralLimit = 3.6f;

    [DataField]
    public float RepairTime = 8f;

    [DataField]
    public float RepairAmount = 25f;

    /// <summary>Сколько заряда возвращается каждому сектору ДЗ «Реликт» при полевом ремонте или затяжке корпуса.</summary>
    [DataField]
    public float ReliktRepairRestore = 35f;

    /// <summary>Сколько возвращает натяжка гусеницы, слетевшей совсем.</summary>
    [DataField]
    public float TrackRestoreAmount = 60f;

    [DataField]
    public float ExtinguishTime = 5f;

    /// <summary>Сколько воды уходит из огнетушителя на ручное тушение МТО.</summary>
    [DataField]
    public float ExtinguishWater = 20f;

    /// <summary>Какая доля объёма огнетушителя должна быть заполнена, чтобы его можно было пустить на баллон ППО.</summary>
    [DataField]
    public float CylinderMinFill = 0.9f;

    /// <summary>Заряд ячейки, соответствующий полным аккумуляторам танка.</summary>
    [DataField]
    public float CellChargePerFullBattery = 720f;

    [DataField]
    public string FireEffect = "DutyTankFireEffect";

    [DataField]
    public string SmokeEffect = "Smoke";

    [DataField]
    public string RicochetImpactEffect = "BulletImpactEffect";

    [DataField]
    public SoundSpecifier FireSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/module_fire.ogg");

    [DataField]
    public SoundSpecifier ExtinguisherSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/extinguisher.ogg");

    [DataField]
    public SoundSpecifier RepairSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/repair.ogg");

    [DataField]
    public SoundSpecifier TrackDropSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/crash_suspension_skew.ogg");

    [DataField]
    public SoundSpecifier TrackScreechSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/tracks_screech_1.ogg");

    [DataField]
    public SoundSpecifier CookOffWarningSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/armor_pen_bell.ogg");

    [DataField]
    public List<SoundSpecifier> ArmorPenRipSounds = new()
    {
        new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/armor_pen_rip_1.ogg"),
        new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/armor_pen_rip_2.ogg"),
    };

    [DataField]
    public List<SoundSpecifier> ArmorClangHeavySounds = new()
    {
        new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/armor_clang_heavy_1.ogg"),
        new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/armor_clang_heavy_2.ogg"),
    };

    // --- Только сервер ---

    [ViewVariables]
    public TimeSpan BurnStart;

    /// <summary>Через сколько горения огонь начинает жечь раму.</summary>
    [ViewVariables]
    public TimeSpan FrameBurnAt;

    [ViewVariables]
    public TimeSpan NextFire;

    [ViewVariables]
    public TimeSpan NextFrameDamage;

    [ViewVariables]
    public TimeSpan NextFx;

    [ViewVariables]
    public TimeSpan NextFireSound;

    [ViewVariables]
    public TimeSpan NextCookOffWarn;

    [ViewVariables]
    public TimeSpan NextTda;

    [ViewVariables]
    public TimeSpan NextRicochetSound;

    /// <summary>Последний прямой контакт снаряда для определения сектора и угла встречи его же взрыва.</summary>
    [ViewVariables]
    public DutyTankArmorSector LastImpactSector;

    [ViewVariables]
    public float LastImpactAngleFactor = 1f;

    [ViewVariables]
    public bool LastImpactIsTurretZone;

    [ViewVariables]
    public bool LastImpactIsExplosiveProjectile;

    [ViewVariables]
    public EntityUid? LastImpactProjectile;

    [ViewVariables]
    public EntityUid? LastImpactShooter;

    [ViewVariables]
    public Vector2 LastImpactLocalPos;

    [ViewVariables]
    public TimeSpan LastImpactTime;

    [ViewVariables]
    public GameTick LastImpactTick;

    /// <summary>Флаг, что прямой контакт взрывного снаряда уже запустил проверку пробития — его же взрыв не бросает модули второй раз.</summary>
    [ViewVariables]
    public bool LastImpactModuleProcessed;

    /// <summary>Краткая память уже обработанных отдельных попаданий по источнику на текущем тике (защищает от дублей, не глотает два разных снаряда).</summary>
    [ViewVariables]
    public GameTick LastProcessedTick;

    [ViewVariables]
    public HashSet<EntityUid> ProcessedOriginsThisTick = new();

    [ViewVariables]
    public bool ProcessedNullOriginThisTick;

    /// <summary>Контекст текущего удара, рассчитанный в <c>VehicleHardpointDamageRouteEvent</c> для <c>OnDamageModify</c>.</summary>
    [ViewVariables]
    public bool HasPendingRouteContext;

    [ViewVariables]
    public DutyTankArmorSector PendingSector;

    [ViewVariables]
    public float PendingAngleFactor = 1f;

    [ViewVariables]
    public float PendingEraFactor = 1f;

    [ViewVariables]
    public float PendingEraChargeRatio;

    [ViewVariables]
    public bool PendingIsExplosive;

    [ViewVariables]
    public bool PendingDuplicateModuleHit;

    [ViewVariables]
    public bool PendingIsTurretZone;

    [ViewVariables]
    public EntityUid? PendingOrigin;
}

/// <summary>Ремонт узла снаружи закончен.</summary>
[Serializable, NetSerializable]
public sealed partial class DutyTankRepairDoAfterEvent : DoAfterEvent
{
    public DutyTankModule Module;

    public DutyTankRepairDoAfterEvent()
    {
    }

    public DutyTankRepairDoAfterEvent(DutyTankModule module)
    {
        Module = module;
    }

    public override DoAfterEvent Clone()
    {
        return new DutyTankRepairDoAfterEvent(Module);
    }
}

/// <summary>Восстановление израсходованных блоков ДЗ «Реликт» снаружи закончено.</summary>
[Serializable, NetSerializable]
public sealed partial class DutyTankReliktRepairDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Ручное тушение МТО огнетушителем закончено.</summary>
[Serializable, NetSerializable]
public sealed partial class DutyTankFireFightDoAfterEvent : SimpleDoAfterEvent;
