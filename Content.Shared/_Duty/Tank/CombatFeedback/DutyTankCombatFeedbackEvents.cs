// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Modules;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.CombatFeedback;

/// <summary>Тип боевого события танка Т-90М для согласованной обратной связи.</summary>
[Serializable, NetSerializable]
public enum DutyTankFeedbackKind : byte
{
    CannonFire = 0,
    CoaxSustainedFire = 1,
    LightRicochet = 2,
    HeavyNonPenHit = 3,
    NearbyExplosion = 4,
    DirectRpgOrHeavyHit = 5,
    Penetration = 6,
    ModuleDisabled = 7,
    FireStart = 8,
    MobilityLoss = 9,
    SevereDamage = 10,
    Destroyed = 11,
}

/// <summary>Перспектива наблюдателя относительно танка.</summary>
public enum DutyTankFeedbackPerspective : byte
{
    ExteriorObserver = 0,
    InteriorPassenger = 1,
    SightView = 2,
}

/// <summary>
/// Единое сетевое событие обратной связи Т-90М (один выстрел/попадание = одна реакция на наблюдателя).
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankCombatFeedbackEvent : EntityEventArgs
{
    public NetEntity Tank;
    public DutyTankFeedbackKind Kind;
    public float Severity;
    public Vector2 LocalDirection;
    public DutyTankArmorSector Sector;
    public DutyTankModule? Module;
    public bool HasShrapnel;
    public uint SequenceId;

    public DutyTankCombatFeedbackEvent(
        NetEntity tank,
        DutyTankFeedbackKind kind,
        float severity,
        Vector2 localDirection,
        DutyTankArmorSector sector,
        DutyTankModule? module,
        bool hasShrapnel,
        uint sequenceId)
    {
        Tank = tank;
        Kind = kind;
        Severity = severity;
        LocalDirection = localDirection;
        Sector = sector;
        Module = module;
        HasShrapnel = hasShrapnel;
        SequenceId = sequenceId;
    }
}

/// <summary>
/// Кратковременное серверно-авторитетное состояние приглушения слуха/оглушения экипажа Т-90М.
/// Применяется только при серьёзных ударах, пробитиях, контузиях и разрушении — никогда от штатной стрельбы.
/// Не влияет на разборчивость речи и работу бумбокса.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyTankCrewShockComponent : Component
{
    /// <summary>Танк, в котором был получен последний удар/контузия.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid Tank;

    /// <summary>Момент окончания приглушения механического шума и лёгкого звона.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan HearingSuppressionUntil;

    /// <summary>Нормализованная сила приглушения (0..1).</summary>
    [DataField, AutoNetworkedField]
    public float SuppressionStrength;

    /// <summary>Максимальная длительность одного приглушения слуха, с.</summary>
    public const float MaxSuppressionSeconds = 8f;

    /// <summary>Максимальная длительность одного короткого оглушения (stun), с.</summary>
    public const float MaxStunSeconds = 2f;

    /// <summary>Минимальная пауза между повторными оглушениями, исключающая бесконечный станлок.</summary>
    public const float StunCooldownSeconds = 6f;
}
