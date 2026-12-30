// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Shared._Duty.Artillery;
using Robust.Client.GameObjects;

namespace Content.Client._Duty.Artillery;

public sealed class DutyMortarVisualizerSystem : VisualizerSystem<DutyMortarComponent>
{
    private const string StateCarry = "mortar_m402_carry";
    private const string StateDeployed = "mortar_m402";
    private const string StateFiring = "mortar_m402_fire";

    protected override void OnAppearanceChange(EntityUid uid, DutyMortarComponent component, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        if (!AppearanceSystem.TryGetData<DutyMortarVisuals>(uid, DutyMortarVisualLayers.State, out var visualState, args.Component))
            visualState = component.Deployed ? DutyMortarVisuals.Deployed : DutyMortarVisuals.Item;

        var rsiState = visualState switch
        {
            DutyMortarVisuals.Item => StateCarry,
            DutyMortarVisuals.Firing => StateFiring,
            DutyMortarVisuals.Loaded => StateDeployed,
            DutyMortarVisuals.Deployed => StateDeployed,
            _ => StateDeployed,
        };

        if (SpriteSystem.LayerMapTryGet((uid, args.Sprite), DutyMortarVisualLayers.State, out var layer, false))
            SpriteSystem.LayerSetRsiState((uid, args.Sprite), layer, rsiState);
        else
            SpriteSystem.LayerSetRsiState((uid, args.Sprite), 0, rsiState);
    }
}
