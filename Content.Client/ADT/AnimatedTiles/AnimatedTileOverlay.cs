using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client.ADT.AnimatedTiles;

/// <summary>
/// Draws animated frames over tiles whose type has an <see cref="Content.Shared.ADT.AnimatedTiles.AnimatedTilePrototype"/>
/// </summary>
public sealed class AnimatedTileOverlay : Overlay
{
    [Dependency] private IGameTiming _timing = default!;

    private readonly AnimatedTileSystem _system;
    private readonly SpriteSystem _sprite;
    private readonly SharedMapSystem _map;
    private readonly SharedTransformSystem _transform;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    private readonly Dictionary<int, Texture> _frames = new();

    private List<Entity<MapGridComponent>> _grids = new();

    public AnimatedTileOverlay(AnimatedTileSystem system, SpriteSystem sprite, SharedMapSystem map, SharedTransformSystem transform)
    {
        _system = system;
        _sprite = sprite;
        _map = map;
        _transform = transform;
        IoCManager.InjectDependencies(this);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _system.GridTiles.Count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var worldAABB = args.WorldAABB;

        _grids.Clear();
        _map.FindGridsIntersecting(args.MapId, worldAABB, ref _grids);

        if (_grids.Count == 0)
            return;

        var curTime = _timing.RealTime;
        _frames.Clear();

        foreach (var grid in _grids)
        {
            if (!_system.GridTiles.TryGetValue(grid.Owner, out var tiles))
                continue;

            var tileSize = grid.Comp.TileSize;
            var (_, _, matrix, invMatrix) = _transform.GetWorldPositionRotationMatrixWithInv(grid.Owner);
            var localAABB = invMatrix.TransformBox(worldAABB);
            var drawn = false;

            // _Duty-start: раньше перебирали ВСЕ анимированные тайлы грида каждый кадр (на станции их тысячи),
            // проверяя пересечение с экраном. Теперь, если видимый прямоугольник меньше набора тайлов,
            // идём по видимым индексам и смотрим в словарь — стоимость кадра зависит от экрана, а не от карты.
            var minX = (int) MathF.Floor(localAABB.Left / tileSize);
            var minY = (int) MathF.Floor(localAABB.Bottom / tileSize);
            var maxX = (int) MathF.Floor(localAABB.Right / tileSize);
            var maxY = (int) MathF.Floor(localAABB.Top / tileSize);
            var visibleCount = (long) (maxX - minX + 1) * (maxY - minY + 1);

            if (visibleCount < tiles.Count)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var indices = new Vector2i(x, y);
                        if (!tiles.TryGetValue(indices, out var typeId))
                            continue;

                        DrawTile(handle, indices, typeId, tileSize, matrix, curTime, ref drawn);
                    }
                }

                continue;
            }

            foreach (var (indices, typeId) in tiles)
            {
                var bottomLeft = indices * tileSize;
                var box = new Box2(bottomLeft, bottomLeft + new Vector2(tileSize, tileSize));

                if (!localAABB.Intersects(box))
                    continue;

                DrawTile(handle, indices, typeId, tileSize, matrix, curTime, ref drawn);
            }
            // _Duty-end
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    // _Duty: общий код отрисовки одного тайла для обоих путей перебора.
    private void DrawTile(DrawingHandleWorld handle, Vector2i indices, int typeId, ushort tileSize, Matrix3x2 matrix, TimeSpan curTime, ref bool drawn)
    {
        if (!_system.Animated.TryGetValue(typeId, out var proto))
            return;

        if (!_frames.TryGetValue(typeId, out var texture))
        {
            texture = _sprite.GetFrame(proto.Sprite, curTime);
            _frames[typeId] = texture;
        }

        if (!drawn)
        {
            handle.SetTransform(matrix);
            drawn = true;
        }

        var bottomLeft = indices * tileSize;
        handle.DrawTextureRect(texture, new Box2(bottomLeft, bottomLeft + new Vector2(tileSize, tileSize)), proto.Color);
    }
}
