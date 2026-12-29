// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Tank.Crew;

/// <summary>
/// Один вариант озвучки (альтернативный дубль): либо один клип, либо упорядоченная
/// последовательность сегментов одной реплики. Сегменты внутри варианта никогда не перемешиваются.
/// </summary>
[DataDefinition]
public sealed partial class DutyTankVoiceVariant
{
    [DataField("clips", required: true)]
    public List<string> Clips { get; private set; } = new();

    public DutyTankVoiceVariant()
    {
    }

    public DutyTankVoiceVariant(params string[] clips)
    {
        Clips.AddRange(clips);
    }
}

/// <summary>
/// Набор пулов озвучки, строго разделённых по эмоциональному состоянию танка.
/// Состояния никогда не смешиваются внутри одного пула.
/// </summary>
[DataDefinition]
public sealed partial class DutyTankToneClips
{
    [DataField("regular")]
    public List<DutyTankVoiceVariant> Regular { get; private set; } = new();

    [DataField("combat")]
    public List<DutyTankVoiceVariant> Combat { get; private set; } = new();

    [DataField("panic")]
    public List<DutyTankVoiceVariant> Panic { get; private set; } = new();

    public bool HasAny => Regular.Count > 0 || Combat.Count > 0 || Panic.Count > 0;

    /// <summary>
    /// Возвращает пул вариантов для запрошенного тона с детерминированным откатом к ближайшему доступному.
    /// </summary>
    public List<DutyTankVoiceVariant>? TryGetVariants(DutyTankMarkTone requestedTone, out DutyTankMarkTone resolvedTone)
    {
        switch (requestedTone)
        {
            case DutyTankMarkTone.Panic:
                if (Panic.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Panic;
                    return Panic;
                }
                if (Combat.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Combat;
                    return Combat;
                }
                if (Regular.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Regular;
                    return Regular;
                }
                break;

            case DutyTankMarkTone.Combat:
                if (Combat.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Combat;
                    return Combat;
                }
                if (Regular.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Regular;
                    return Regular;
                }
                if (Panic.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Panic;
                    return Panic;
                }
                break;

            default:
                if (Regular.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Regular;
                    return Regular;
                }
                if (Combat.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Combat;
                    return Combat;
                }
                if (Panic.Count > 0)
                {
                    resolvedTone = DutyTankMarkTone.Panic;
                    return Panic;
                }
                break;
        }

        resolvedTone = requestedTone;
        return null;
    }
}

/// <summary>
/// Категория быстрых фраз радиального меню экипажа Т-90М.
/// </summary>
[Prototype]
public sealed partial class DutyTankPhraseCategoryPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField("labelKey", required: true)]
    public LocId LabelKey { get; private set; } = string.Empty;

    [DataField("icon", required: true)]
    public string Icon { get; private set; } = string.Empty;

    [DataField("allowedRoles")]
    public List<DutyTankCrewRole> AllowedRoles { get; private set; } = new();

    [DataField("order")]
    public int Order { get; private set; }

    public bool IsAllowedFor(DutyTankCrewRole role)
    {
        return AllowedRoles.Count == 0 || AllowedRoles.Contains(role);
    }
}

/// <summary>
/// Быстрая голосовая фраза экипажа Т-90М.
/// Поддерживает как новый формат тональных пулов (<see cref="Tones"/>) с альтернативными дублями и
/// упорядоченными сегментами, так и обратную совместимость со списком <see cref="Clips"/>.
/// </summary>
[Prototype]
public sealed partial class DutyTankPhrasePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField("category", required: true)]
    public ProtoId<DutyTankPhraseCategoryPrototype> Category { get; private set; } = string.Empty;

    [DataField("labelKey", required: true)]
    public LocId LabelKey { get; private set; } = string.Empty;

    [DataField("chatKey", required: true)]
    public LocId ChatKey { get; private set; } = string.Empty;

    [DataField("icon", required: true)]
    public string Icon { get; private set; } = string.Empty;

    [DataField("allowedRoles")]
    public List<DutyTankCrewRole> AllowedRoles { get; private set; } = new();

    /// <summary>Устаревший/простой список клипов (обратная совместимость).</summary>
    [DataField("clips")]
    public List<string> Clips { get; private set; } = new();

    /// <summary>Тональные пулы озвучки (Regular / Combat / Panic).</summary>
    [DataField("tones")]
    public DutyTankToneClips? Tones { get; private set; }

    /// <summary>Минимальный тон фразы (например, Combat для «Раненый!», чтобы никогда не звучал спокойный дубль).</summary>
    [DataField("forceMinTone")]
    public DutyTankMarkTone? ForceMinTone { get; private set; }

    [DataField("sequential")]
    public bool Sequential { get; private set; }

    [DataField("isShout")]
    public bool IsShout { get; private set; }

    [DataField("priority")]
    public DutyTankVoicePriority Priority { get; private set; } = DutyTankVoicePriority.Interactive;

    [DataField("order")]
    public int Order { get; private set; }

    public bool HasAnyClips => (Tones != null && Tones.HasAny) || Clips.Count > 0;

    public bool IsAllowedFor(DutyTankCrewRole role)
    {
        return AllowedRoles.Count == 0 || AllowedRoles.Contains(role);
    }

    public DutyTankMarkTone GetEffectiveTone(DutyTankMarkTone currentTone)
    {
        if (ForceMinTone is not { } minTone)
            return currentTone;

        return currentTone < minTone ? minTone : currentTone;
    }

    /// <summary>
    /// Возвращает список альтернативных вариантов для указанного тона танка
    /// (с учётом <see cref="ForceMinTone"/> и детерминированного отката при отсутствии записей).
    /// </summary>
    public List<DutyTankVoiceVariant> GetVariantsForTone(
        DutyTankMarkTone currentTone,
        out DutyTankMarkTone resolvedTone)
    {
        var effectiveTone = GetEffectiveTone(currentTone);
        if (Tones != null && Tones.TryGetVariants(effectiveTone, out resolvedTone) is { } toneVariants)
            return toneVariants;

        resolvedTone = effectiveTone;
        var legacy = new List<DutyTankVoiceVariant>();
        if (Clips.Count == 0)
            return legacy;

        if (Sequential || Clips.Count == 1)
        {
            legacy.Add(new DutyTankVoiceVariant(Clips.ToArray()));
        }
        else
        {
            for (var i = 0; i < Clips.Count; i++)
                legacy.Add(new DutyTankVoiceVariant(Clips[i]));
        }

        return legacy;
    }
}
