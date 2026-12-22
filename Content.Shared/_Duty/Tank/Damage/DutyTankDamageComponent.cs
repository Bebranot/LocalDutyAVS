// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Modules;
using Content.Shared.DoAfter;
using Content.Shared.Explosion;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._Duty.Tank.Damage;

/// <summary>
/// Модель повреждений Т-90М: попадания по узлам, пожар МТО и ППО, сброс гусениц, ремонт и заправка.
/// Здоровье узлов лежит в <see cref="DutyTankModulesComponent"/>, здесь — настройки и серверные таймеры.
/// Состояние не сетевое: клиенту оно не нужно, всё видно через модули.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankDamageComponent : Component
{
    // --- Настройка ---

    /// <summary>Суммарный урон попадания, с которого узлы вообще страдают.</summary>
    [DataField]
    public float HitThreshold = 40f;

    /// <summary>С этого урона страдают сразу два узла.</summary>
    [DataField]
    public float DoubleHitThreshold = 80f;

    // --- Динамическая защита «Реликт» ---

    /// <summary>Множитель шанса пробития спереди и с бортов, если блок «Реликта» цел, для кумулятивных попаданий (Heat+Structural не меньше половины).</summary>
    [DataField]
    public float ReliktShapedChargeMultiplier = 0.4f;

    /// <summary>То же для остальных пробивающих попаданий (подкалиберные, пули): ДЗ их гасит хуже кумулятива.</summary>
    [DataField]
    public float ReliktOtherMultiplier = 0.7f;

    // --- Осколки по экипажу ---

    /// <summary>Шанс, что пробитие ранит кого-то из экипажа.</summary>
    [DataField]
    public float ShrapnelChance = 0.5f;

    [DataField]
    public float ShrapnelMin = 15f;

    [DataField]
    public float ShrapnelMax = 30f;

    /// <summary>Дополнительный Heat, если попадание взрывное.</summary>
    [DataField]
    public float ShrapnelHeat = 10f;

    // --- Детонация боекомплекта ---

    /// <summary>Шанс детонации при полной карусели; с меньшим числом снарядов пропорционально ниже.</summary>
    [DataField]
    public float AmmoDetonationChance = 0.35f;

    /// <summary>Снарядов в полной карусели АЗ (по описанию автомата заряжания).</summary>
    [DataField]
    public int AmmoFullRounds = 22;

    /// <summary>Если танк не горит, детонация возможна только от попадания не слабее этого урона.</summary>
    [DataField]
    public float AmmoDetonationMinHit = 300f;

    /// <summary>Урон каждому члену экипажа при детонации: вместе это крит или смерть, но не гибель в фарш.</summary>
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
    public SoundSpecifier FireSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/module_fire.ogg");

    [DataField]
    public SoundSpecifier ExtinguisherSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/extinguisher.ogg");

    [DataField]
    public SoundSpecifier RepairSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/repair.ogg");

    [DataField]
    public SoundSpecifier TrackDropSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Impacts/crash_suspension_skew.ogg");

    [DataField]
    public SoundSpecifier TrackScreechSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Engine/tracks_screech_1.ogg");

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
    public TimeSpan NextTda;

    /// <summary>
    /// Один взрыв поднимает DamageModifyEvent по нескольку раз за тик (по тайлам рамы): бросок по узлам и звук — раз за тик.
    /// </summary>
    [ViewVariables]
    public GameTick LastModuleHitTick;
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

/// <summary>Ручное тушение МТО огнетушителем закончено.</summary>
[Serializable, NetSerializable]
public sealed partial class DutyTankFireFightDoAfterEvent : SimpleDoAfterEvent;
