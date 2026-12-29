// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Tank.Crew;

/// <summary>
/// Запрос клиента на воспроизведение быстрой голосовой фразы экипажа Т-90М.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankPhraseRequestEvent : EntityEventArgs
{
    public string PhraseId = string.Empty;
}

/// <summary>
/// Ответ сервера с моментом окончания кулдауна быстрых фраз для игрока.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyTankPhraseCooldownEvent : EntityEventArgs
{
    public TimeSpan CooldownEnd;
}
