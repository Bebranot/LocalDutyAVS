using System.Collections.Generic;
using Content.Shared._RMC14.Vehicle;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.Client._RMC14.Vehicle;

public sealed class VehicleHardpointVisualizerSystem : VisualizerSystem<VehicleHardpointVisualsComponent>
{
    protected override void OnAppearanceChange(EntityUid uid, VehicleHardpointVisualsComponent component, ref AppearanceChangeEvent args)
    {
        var sprite = args.Sprite;
        if (sprite == null)
            return;

        if (!AppearanceSystem.TryGetData(uid, VehicleHardpointVisualsVisuals.Layers, out VehicleHardpointLayersData? layers) ||
            layers == null)
        {
            return;
        }

        foreach (var entry in layers.Layers)
        {
            UpdateLayer((uid, sprite), entry.Layer, entry.State);
        }
    }

    private void UpdateLayer(Entity<SpriteComponent?> sprite, string layerMap, string state)
    {
        if (!SpriteSystem.LayerMapTryGet(sprite, layerMap, out var layer, false))
            return;

        if (string.IsNullOrWhiteSpace(state))
        {
            SpriteSystem.LayerSetVisible(sprite, layer, false);
            return;
        }

        SpriteSystem.LayerSetRsiState(sprite, layer, state);
        SpriteSystem.LayerSetVisible(sprite, layer, true);
    }
}
