// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Robust.Shared.Audio;

namespace Content.Shared._Duty.Tank;

/// <summary>
/// Гусеницы давят тех, кто под корпусом. В RMC наезд лишь сбивает с ног на скорости от 4 клеток/с (и 8 урона за раз) —
/// наш танк разгоняется до 3, поэтому без своего порога не давил никого.
/// </summary>
[RegisterComponent]
public sealed partial class DutyTankCrusherComponent : Component
{
    /// <summary>Скорость (клеток/с), с которой танк сбивает с ног и давит.</summary>
    [DataField]
    public float MinSpeed = 0.6f;

    /// <summary>Урон за один шаг давки каждому, кто под корпусом.</summary>
    [DataField(required: true)]
    public DamageSpecifier Damage = new();

    /// <summary>Шаг давки.</summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(0.25);

    /// <summary>Насколько хитбокс давки выступает за корпус: центр моба, по которому проехал край гусеницы, чуть снаружи.</summary>
    [DataField]
    public float Margin = 0.2f;

    [DataField]
    public SoundSpecifier? KillSound = new SoundCollectionSpecifier("gib");

    /// <summary>Сколько секунд после выхода из салона давка не трогает вылезшего: люк открывается прямо в зону гусениц.</summary>
    [DataField]
    public float ExitImmunitySeconds = 2f;

    /// <summary>Накопитель интервала, только сервер.</summary>
    public TimeSpan NextCrush;

    /// <summary>Пассажиры на прошлом шаге: кто пропал из списка, только что вышел. Только сервер.</summary>
    [ViewVariables]
    public HashSet<EntityUid> PrevPassengers = new();

    /// <summary>До какого момента вышедший не давится. Только сервер.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> ExitImmunity = new();
}
