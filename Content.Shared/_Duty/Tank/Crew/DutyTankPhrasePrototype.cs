// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;

namespace Content.Shared._Duty.Tank.Crew;

/// <summary>
/// Категория быстрых фраз радиального меню экипажа Т-90М.
/// </summary>
[Prototype("dutyTankPhraseCategory")]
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
/// </summary>
[Prototype("dutyTankPhrase")]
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

    [DataField("clips", required: true)]
    public List<string> Clips { get; private set; } = new();

    [DataField("sequential")]
    public bool Sequential { get; private set; }

    [DataField("isShout")]
    public bool IsShout { get; private set; }

    [DataField("priority")]
    public DutyTankVoicePriority Priority { get; private set; } = DutyTankVoicePriority.Interactive;

    [DataField("order")]
    public int Order { get; private set; }

    public bool IsAllowedFor(DutyTankCrewRole role)
    {
        return AllowedRoles.Count == 0 || AllowedRoles.Contains(role);
    }
}
