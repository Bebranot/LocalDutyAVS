using Content.Shared.Ghost;
using Content.Shared.Ghost.Components;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map;

namespace Content.Shared.ADT.Movement;
public sealed class TileSpeedModifierSystem : EntitySystem
{
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private MovementSpeedModifierSystem _speedModifier = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MovementSpeedModifierComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<TileSpeedModifierComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    private void OnMove(Entity<MovementSpeedModifierComponent> ent, ref MoveEvent args)
    {
        if (args.NewPosition == args.OldPosition)
            return;

        // _Duty-start: MoveEvent приходит на каждое смещение каждого моба (десятки раз в секунду на сущность),
        // а скорость тайла меняется только при переходе на другой тайл. Пока родитель и тайл те же — выходим
        // до поиска тайла. Тайлы гридов 1×1, поэтому индекс — пол от локальной позиции.
        if (args.NewPosition.EntityId == args.OldPosition.EntityId
            && MathF.Floor(args.NewPosition.X) == MathF.Floor(args.OldPosition.X)
            && MathF.Floor(args.NewPosition.Y) == MathF.Floor(args.OldPosition.Y))
            return;
        // _Duty-end

        var speed = GetTileSpeedModifier(args.NewPosition);

        if (HasComp<GhostComponent>(ent))
            speed = 1f;

        if (MathHelper.CloseTo(speed, 1f))
        {
            if (HasComp<TileSpeedModifierComponent>(ent))
            {
                RemComp<TileSpeedModifierComponent>(ent);
                _speedModifier.RefreshMovementSpeedModifiers(ent.Owner);
            }

            return;
        }

        var comp = EnsureComp<TileSpeedModifierComponent>(ent);
        if (MathHelper.CloseTo(comp.WalkSpeedModifier, speed)
            && MathHelper.CloseTo(comp.SprintSpeedModifier, speed))
        {
            return;
        }

        comp.WalkSpeedModifier = speed;
        comp.SprintSpeedModifier = speed;
        _speedModifier.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRefreshSpeed(Entity<TileSpeedModifierComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.WalkSpeedModifier, ent.Comp.SprintSpeedModifier);
    }

    private float GetTileSpeedModifier(EntityCoordinates coordinates)
    {
        if (!_turf.TryGetTileRef(coordinates, out var tileRef))
            return 1f;

        return _turf.GetContentTileDefinition(tileRef.Value).SpeedModifier;
    }
}
