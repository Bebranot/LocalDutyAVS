using System;
using Content.Shared._RMC14.Vehicle;
using Robust.Client.GameObjects;

namespace Content.Client._RMC14.Vehicle;

public sealed class VehicleFrameDamageVisualizerSystem : VisualizerSystem<HardpointIntegrityComponent>
{
    private const float ShowThreshold = 0.9f;
    private const float MinAlpha = 0.1f;

    protected override void OnAppearanceChange(EntityUid uid, HardpointIntegrityComponent component, ref AppearanceChangeEvent args)
    {
        var sprite = args.Sprite;
        if (sprite == null)
            return;

        var spriteEnt = (uid, sprite);
        if (!SpriteSystem.LayerMapTryGet(spriteEnt, VehicleFrameDamageLayers.DamagedFrame, out var layer, false))
            return;

        float fraction;
        if (!AppearanceSystem.TryGetData(uid, VehicleFrameDamageVisuals.IntegrityFraction, out fraction))
        {
            var max = component.MaxIntegrity > 0f ? component.MaxIntegrity : 1f;
            fraction = Math.Clamp(component.Integrity / max, 0f, 1f);
        }

        if (fraction >= ShowThreshold)
        {
            SpriteSystem.LayerSetVisible(spriteEnt, layer, false);
            return;
        }

        var t = fraction / ShowThreshold;
        var alpha = MinAlpha + (1f - MinAlpha) * (1f - t);

        SpriteSystem.LayerSetVisible(spriteEnt, layer, true);
        SpriteSystem.LayerSetColor(spriteEnt, layer, sprite.Color.WithAlpha(alpha));
    }
}
