// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Eui;
using Robust.Shared.Network;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._Duty.AntagObjectives;

/// <summary>
/// Принудительный результат цели, выставленный админом в панели заданий.
/// None — прогресс считают обычные системы условий.
/// </summary>
[Serializable, NetSerializable]
public enum DutyObjectiveForcedState : byte
{
    None,
    Done,
    Failed,
}

/// <summary>
/// Строка левой колонки — игрок с разумом. Отключившиеся тоже попадают: их цели всё ещё в итогах раунда.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyObjectivePlayerEntry
{
    public NetUserId UserId;
    public string Username = string.Empty;
    public string CharacterName = string.Empty;
    /// <summary>Уже локализованные названия ролей через запятую.</summary>
    public string Roles = string.Empty;
    public bool IsAntag;
    public bool Connected;
    public int ObjectiveCount;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveEntry
{
    public NetEntity Objective;
    public string ProtoId = string.Empty;
    public string Title = string.Empty;
    public string Description = string.Empty;
    public SpriteSpecifier? Icon;
    /// <summary>null — система условий не дала прогресс (сломанная цель).</summary>
    public float? Progress;
    public string Issuer = string.Empty;
    public DutyObjectiveForcedState Forced;
    public bool IsCustom;
    /// <summary>Цель с жертвой (убить/защитить/…) — можно сменить цель.</summary>
    public bool HasTarget;
    public string? TargetName;
}

/// <summary>Кандидат в жертвы — чужой разум с персонажем.</summary>
[Serializable, NetSerializable]
public sealed class DutyObjectiveTargetCandidate
{
    public NetEntity Mind;
    public string Label = string.Empty;
}

[Serializable, NetSerializable]
public sealed class DutyObjectivePrototypeEntry
{
    public string Id = string.Empty;
    public string Name = string.Empty;
}

[Serializable, NetSerializable]
public sealed class DutyObjectivePanelEuiState : EuiStateBase
{
    public List<DutyObjectivePlayerEntry> Players = new();
    public NetUserId? Selected;
    /// <summary>Шапка выбранного игрока: «Имя (ckey)».</summary>
    public string SelectedHeader = string.Empty;
    public string SelectedSubHeader = string.Empty;
    public bool SelectedHasMind;
    public List<DutyObjectiveEntry> Objectives = new();
    public List<DutyObjectivePrototypeEntry> Prototypes = new();
    public List<DutyObjectiveTargetCandidate> TargetCandidates = new();
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveSelectPlayerMessage(NetUserId user) : EuiMessageBase
{
    public readonly NetUserId User = user;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveRefreshMessage : EuiMessageBase;

[Serializable, NetSerializable]
public sealed class DutyObjectiveAddPrototypeMessage(string protoId, bool notify) : EuiMessageBase
{
    public readonly string ProtoId = protoId;
    public readonly bool Notify = notify;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveAddCustomMessage(string title, string description, bool notify) : EuiMessageBase
{
    public readonly string Title = title;
    public readonly string Description = description;
    public readonly bool Notify = notify;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveEditCustomMessage(NetEntity objective, string title, string description, bool notify) : EuiMessageBase
{
    public readonly NetEntity Objective = objective;
    public readonly string Title = title;
    public readonly string Description = description;
    public readonly bool Notify = notify;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveRemoveMessage(NetEntity objective, bool notify) : EuiMessageBase
{
    public readonly NetEntity Objective = objective;
    public readonly bool Notify = notify;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveSetForcedMessage(NetEntity objective, DutyObjectiveForcedState state) : EuiMessageBase
{
    public readonly NetEntity Objective = objective;
    public readonly DutyObjectiveForcedState State = state;
}

[Serializable, NetSerializable]
public sealed class DutyObjectiveSetTargetMessage(NetEntity objective, NetEntity targetMind, bool notify) : EuiMessageBase
{
    public readonly NetEntity Objective = objective;
    public readonly NetEntity TargetMind = targetMind;
    public readonly bool Notify = notify;
}

/// <summary>Ограничения на свой текст — чтобы не уронить чат/меню персонажа простынёй.</summary>
public static class DutyObjectivePanelLimits
{
    public const int MaxTitle = 120;
    public const int MaxDescription = 600;
}
