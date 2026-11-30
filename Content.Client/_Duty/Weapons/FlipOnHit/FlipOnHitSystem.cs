// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Weapons.FlipOnHit;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Animations;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Weapons.FlipOnHit;

public sealed class FlipOnHitSystem : SharedFlipOnHitSystem
{
    [Dependency] private AnimationPlayerSystem _animationSystem = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FlippingComponent, AnimationCompletedEvent>(OnAnimationComplete);
        SubscribeNetworkEvent<FlipOnHitEvent>(ev => PlayAnimation(GetEntity(ev.Target)));
    }

    private void OnAnimationComplete(Entity<FlippingComponent> ent, ref AnimationCompletedEvent args)
    {
        if (args.Key != FlippingComponent.AnimationKey)
            return;

        // Пока шла анимация, пришло ещё одно попадание — крутим ещё раз.
        PlayAnimation(ent);
    }

    protected override void PlayAnimation(EntityUid target)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        if (TerminatingOrDeleted(target))
            return;

        if (_animationSystem.HasRunningAnimation(target, FlippingComponent.AnimationKey))
        {
            EnsureComp<FlippingComponent>(target);
            return;
        }

        RemComp<FlippingComponent>(target);

        var baseAngle = Angle.Zero;
        if (TryComp(target, out SpriteComponent? sprite))
            baseAngle = sprite.Rotation;

        var animation = new Animation
        {
            Length = TimeSpan.FromMilliseconds(500),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Rotation),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(baseAngle, 0f),
                        new AnimationTrackProperty.KeyFrame(baseAngle + Angle.FromDegrees(180), 0.25f),
                        new AnimationTrackProperty.KeyFrame(baseAngle + Angle.FromDegrees(360), 0.25f),
                        new AnimationTrackProperty.KeyFrame(baseAngle, 0f),
                    },
                },
            },
        };

        _animationSystem.Play(target, animation, FlippingComponent.AnimationKey);
    }
}
