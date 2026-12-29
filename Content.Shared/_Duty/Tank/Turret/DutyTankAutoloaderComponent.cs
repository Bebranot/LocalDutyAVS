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
    /// <summary>Фиксированное сокращение времени текущего цикла при успешном попадании в окно QTE.</summary>
    public static readonly TimeSpan QteBonusDuration = TimeSpan.FromSeconds(0.5);

    /// <summary>Максимальная односторонняя компенсация задержки сети (половина RTT), с.</summary>
    public static readonly TimeSpan MaxLatencyCompensation = TimeSpan.FromMilliseconds(150);

    /// <summary>Небольшой симметричный допуск на джиттер/квантование тиков у границ окна QTE.</summary>
    public static readonly TimeSpan JitterTolerance = TimeSpan.FromMilliseconds(35);

    /// <summary>Сколько времени после правого края окна шкала QTE мягко остаётся видимой до исчезновения.</summary>
    public static readonly TimeSpan QteLateGrace = TimeSpan.FromMilliseconds(200);

    /// <summary>Минимальная длительность цикла, при которой предлагается QTE с гарантированным полным бонусом -0.5 с.</summary>
    public const float MinQteLoadSeconds = 1.8f;

    /// <summary>Пушечный хардпоинт, снаряд которого заряжен.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? ChamberedSlot;

    /// <summary>Тип, который заряжается сейчас.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? LoadingTarget;

    /// <summary>Тип, который был в стволе последним; по нему понятно, надо ли проворачивать карусель.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? LastType;

    /// <summary>Монотонный идентификатор цикла заряжания внутри башни (0 — циклов ещё не было).</summary>
    [DataField, AutoNetworkedField]
    public uint CycleId;

    /// <summary>Режим расчёта длительности текущего заряжания.</summary>
    [DataField, AutoNetworkedField]
    public DutyTankAutoloaderMode LoadMode = DutyTankAutoloaderMode.Normal;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan LoadStart;

    /// <summary>Авторитетный момент завершения текущего цикла (уже с учётом бонуса QTE -0.5 с, если он применён).</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan LoadEnd;

    // --- Состояние проверки тайминга (QTE) ---

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan QteWindowStart;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan QteWindowEnd;

    [DataField, AutoNetworkedField]
    public bool QteActive;

    [DataField, AutoNetworkedField]
    public bool QteAttempted;

    [DataField, AutoNetworkedField]
    public bool QteSucceeded;

    [DataField, AutoNetworkedField]
    public bool QteBonusApplied;

    [DataField, AutoNetworkedField]
    public DutyTankQteResult QteResult = DutyTankQteResult.None;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan QteResultAt;

    /// <summary>Заряжание тем же типом, с.</summary>
    [DataField]
    public float SameTypeTime = 7.5f;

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

    /// <summary>Базовая длительность текущего режима без бонуса QTE — нужна для идемпотентного пересчёта при смене режима.</summary>
    [ViewVariables]
    public float BaseLoadDuration;

    /// <summary>Диагностика последней отмены цикла (только сервер).</summary>
    [ViewVariables]
    public uint LastCancelledCycleId;

    [ViewVariables]
    public EntityUid? LastCancelledCannon;

    [ViewVariables]
    public DutyTankLoadCancelReason? LastCancelReason;
}
