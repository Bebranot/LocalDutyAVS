// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Режим выброса стреляной гильзы или поддона танкового вооружения.
/// </summary>
[Serializable, NetSerializable]
public enum DutyTankCasingEjectMode : byte
{
    /// <summary>Лёгкая клиентская анимация без спавна сущности на сервере (для пулемётов).</summary>
    VisualOnly = 0,

    /// <summary>Визуальная дуга полёта + реальная физическая сущность на земле после приземления (для поддона 125 мм).</summary>
    PersistentEntity = 1,
}

/// <summary>
/// Настройки выброса стреляных гильз/поддонов из конкретного порта башни или турели Т-90М.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class DutyTankCasingEjectorComponent : Component
{
    /// <summary>Подавлять ли стандартный <c>EjectCartridge</c> из <c>GunSystem</c> для этого оружия.</summary>
    [DataField]
    public bool SuppressDefaultEject = true;

    [DataField]
    public DutyTankCasingEjectMode Mode = DutyTankCasingEjectMode.VisualOnly;

    /// <summary>Прототип реального предмета, который появится в точке приземления (для <see cref="DutyTankCasingEjectMode.PersistentEntity"/>).</summary>
    [DataField]
    public EntProtoId? SpawnProto;

    /// <summary>RSI-путь для визуального пролёта (и остаточного спрайта у пулемётов).</summary>
    [DataField]
    public string VisualRsi = "Objects/Weapons/Guns/Ammunition/Casings/ammo_casing.rsi";

    [DataField]
    public string VisualState = "base-spent";

    [DataField]
    public Vector2 VisualScale = Vector2.One;

    [DataField]
    public Color VisualColor = Color.White;

    /// <summary>Смещение окна выброса в локальной системе якоря (башни или самой ДУМВ). Вперёд при 0° = -Y.</summary>
    [DataField]
    public Vector2 LocalOffset;

    /// <summary>Направление выброса в локальной системе якоря (будет нормализовано).</summary>
    [DataField]
    public Vector2 LocalDirection = new(1f, 0f);

    /// <summary>Случайное отклонение направления выброса в каждую сторону, градусы.</summary>
    [DataField]
    public float SpreadDegrees = 18f;

    /// <summary>Минимальная дистанция полёта при свободном пространстве, тайлы.</summary>
    [DataField]
    public float MinDistance = 1.35f;

    /// <summary>Максимальная дистанция полёта при свободном пространстве, тайлы.</summary>
    [DataField]
    public float MaxDistance = 2.8f;

    /// <summary>Высота дуги (визуальный подъём в пике траектории), тайлы.</summary>
    [DataField]
    public float ArcHeight = 0.35f;

    /// <summary>Базовая длительность полёта по полной дистанции, с.</summary>
    [DataField]
    public float FlightDuration = 0.34f;

    /// <summary>Максимальная скорость вращения в воздухе, рад/с.</summary>
    [DataField]
    public float SpinSpeed = 14f;

    /// <summary>Сколько секунд визуальная гильза лежит на полу до плавного исчезновения (0 для реальных сущностей).</summary>
    [DataField]
    public float LingerDuration = 10f;

    /// <summary>Звук падения гильзы/поддона на землю (проигрывается сервером с ограничением частоты).</summary>
    [DataField]
    public SoundSpecifier? LandSound;

    [DataField]
    public float LandVolume = -6f;

    [DataField]
    public float LandMinPitch = 0.9f;

    [DataField]
    public float LandMaxPitch = 1.12f;

    /// <summary>Минимальный интервал между звуками падения для одного оружия, с.</summary>
    [DataField]
    public float SoundCooldown = 0.2f;
}

/// <summary>
/// Сетевое событие для клиентской анимации полёта и лежания стреляной гильзы/поддона.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankCasingEjectedEvent : EntityEventArgs
{
    public MapId MapId;
    public Vector2 StartPos;
    public Vector2 EndPos;
    public Angle StartAngle;
    public Angle EndAngle;
    public float SpinRate;
    public float ArcHeight;
    public float FlightDuration;
    public float LingerDuration;
    public string RsiPath = string.Empty;
    public string RsiState = string.Empty;
    public Vector2 Scale = Vector2.One;
    public Color Color = Color.White;
    public bool HitWall;
}
