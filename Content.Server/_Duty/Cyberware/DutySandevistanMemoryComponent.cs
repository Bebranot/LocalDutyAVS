// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Duty.Cyberware;

/// <summary>
/// _Duty: память Сандевистана на носителе. <c>SandevistanUserComponent</c> удаляется вместе с имплантом, а с ним
/// пропадали бы кулдаун, откат и счётчик запусков — «вынул и вставил» обходил бы все штрафы. Здесь копия этих
/// таймеров; при следующем вживлении они возвращаются в новый компонент, а память удаляется.
/// Только сервер, не сериализуется: рестарт раунда и так всё сбрасывает.
/// </summary>
[RegisterComponent]
public sealed partial class DutySandevistanMemoryComponent : Component
{
    public TimeSpan SavedAt;
    public TimeSpan? CooldownUntil;
    public TimeSpan? CrashUntil;
    public TimeSpan EmpLastPulse;
    public TimeSpan LastEnabled;
    public float CurrentLoad;
    public int UsesCount;
    public float UseDecayElapsed;
}
