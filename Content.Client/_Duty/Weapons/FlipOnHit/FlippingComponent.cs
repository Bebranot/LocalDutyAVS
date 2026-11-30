// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Client._Duty.Weapons.FlipOnHit;

/// <summary>
/// Метка "во время сальто пришло ещё одно попадание": по завершении анимации она запустится заново.
/// </summary>
[RegisterComponent]
public sealed partial class FlippingComponent : Component
{
    public const string AnimationKey = "flip";
}
