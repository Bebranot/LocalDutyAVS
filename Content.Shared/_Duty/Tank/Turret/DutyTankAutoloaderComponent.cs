// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._Duty.Tank.Turret;

/// <summary>
/// Общий автомат заряжания на башне. Три пушечных хардпоинта — один ствол с тремя типами снаряда: АЗ хранит только то,
/// какой тип сейчас в казённике. Боезапас остаётся в хардпоинтах.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class DutyTankAutoloaderComponent : Component
{
    /// <summary>Пушечный хардпоинт, снаряд которого заряжен.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? ChamberedSlot;

    /// <summary>Тип, который заряжается сейчас.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? LoadingTarget;

    /// <summary>Тип, который был в стволе последним; по нему понятно, надо ли проворачивать карусель.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? LastType;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan LoadStart;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan LoadEnd;

    /// <summary>Заряжание тем же типом, с.</summary>
    [DataField]
    public float SameTypeTime = 6.5f;

    /// <summary>Другой тип: карусель проворачивается, с.</summary>
    [DataField]
    public float ChangeTypeTime = 10f;

    /// <summary>Нет питания или узел Autoloader сломан: досылаем вручную, с.</summary>
    [DataField]
    public float ManualTime = 25f;

    /// <summary>Множитель времени, когда узел Autoloader ниже 50 %.</summary>
    [DataField]
    public float DamagedMultiplier = 1.6f;

    [DataField]
    public SoundSpecifier EjectorSound = new SoundCollectionSpecifier("DutyT90AutoloaderEjector");

    [DataField]
    public SoundSpecifier CarouselSound = new SoundCollectionSpecifier("DutyT90AutoloaderCarousel");

    [DataField]
    public SoundSpecifier RamSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/autoloader_ram.ogg");

    [DataField]
    public SoundSpecifier EndSound = new SoundPathSpecifier("/Audio/_Duty/T90M/Turret/autoloader_end_turn.ogg");

    // --- Только сервер ---

    /// <summary>Середина цикла уже озвучена (досыл).</summary>
    [ViewVariables]
    public bool RamPlayed;

    /// <summary>Не чаще раза в несколько секунд напоминать наводчику, почему нет выстрела.</summary>
    [ViewVariables]
    public TimeSpan NextHint;

    [ViewVariables]
    public TimeSpan NextPoll;

    /// <summary>
    /// В каком режиме посчитана длительность текущего заряжания (<see cref="DutyTankAutoloaderSystem"/>):
    /// от него зависит, надо ли пересчитать срок, если питание или узел изменились на полпути.
    /// </summary>
    [ViewVariables]
    public int LoadMode;
}
