// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.Artillery;
using Robust.Shared.Map.Components;

namespace Content.Server._Duty.Artillery;

/// <summary>
/// Серверная инициализация защищённых зон и игровых границ для карт СВО при старте карты.
/// </summary>
public sealed class DutyArtilleryZoneServerSystem : EntitySystem
{
    [Dependency] private DutyArtilleryZoneSystem _zones = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MapComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<MapComponent> map, ref MapInitEvent args)
    {
        _zones.EnsureDefaultZones(map.Owner);
    }
}
