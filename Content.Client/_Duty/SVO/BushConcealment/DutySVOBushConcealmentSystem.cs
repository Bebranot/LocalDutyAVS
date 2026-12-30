// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using Content.Client.Administration.Managers;
using Content.Client.Graphics;
using Content.Client.Stealth;
using Content.Shared._Duty.SVO.BushConcealment;
using Content.Shared.Ghost.Components;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Client._Duty.SVO.BushConcealment;

/// <summary>
/// Клиентская часть маскировки в кустах СВО:
/// - владелец, призраки и активные администраторы видят скрытого бойца без шейдера;
/// - обычные наблюдатели вплотную различают силуэт, а издалека боец полностью скрыт;
/// - крона куста мягко становится полупрозрачной только когда локальный игрок находится внутри
///   (наведение мыши не выдаёт позицию спрятавшегося).
/// </summary>
public sealed class DutySVOBushConcealmentSystem : EntitySystem
{
    private const float CanopyQueryRadius = 1.6f;
    private const float CanopyFadeSpeed = 3.5f;

    [Dependency] private IClientAdminManager _clientAdmin = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private StealthSystem _stealth = default!;

    private readonly Dictionary<EntityUid, float> _fadedBushes = new();
    private readonly HashSet<EntityUid> _insideNow = new();
    private readonly HashSet<Entity<DutySVOBushConcealmentComponent>> _nearbyBuffer = new();
    private readonly List<EntityUid> _fadeKeysBuffer = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutySVOBushConcealedComponent, CheckStealthWhitelistEvent>(OnCheckStealthWhitelist);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, BeforePostShaderRenderEvent>(
            OnBeforePostShaderRender,
            after: [typeof(StealthSystem)]);
        SubscribeLocalEvent<DutySVOBushConcealmentComponent, ComponentShutdown>(OnBushShutdown);

        _player.LocalPlayerAttached += OnLocalPlayerChanged;
        _player.LocalPlayerDetached += OnLocalPlayerChanged;
        _clientAdmin.AdminStatusUpdated += OnAdminStatusUpdated;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _player.LocalPlayerAttached -= OnLocalPlayerChanged;
        _player.LocalPlayerDetached -= OnLocalPlayerChanged;
        _clientAdmin.AdminStatusUpdated -= OnAdminStatusUpdated;
    }

    private void OnLocalPlayerChanged(EntityUid _)
    {
        RefreshAllConcealedShaders();
    }

    private void OnAdminStatusUpdated()
    {
        RefreshAllConcealedShaders();
    }

    private void RefreshAllConcealedShaders()
    {
        var query = EntityQueryEnumerator<DutySVOBushConcealedComponent, StealthComponent>();
        while (query.MoveNext(out var uid, out _, out var stealth))
        {
            _stealth.RefreshShader(uid, stealth);
        }
    }

    private void OnBushShutdown(Entity<DutySVOBushConcealmentComponent> ent, ref ComponentShutdown args)
    {
        if (!_fadedBushes.Remove(ent.Owner))
            return;

        if (!TerminatingOrDeleted(ent.Owner) && TryComp<SpriteComponent>(ent.Owner, out var sprite))
            _sprite.SetColor((ent.Owner, sprite), sprite.Color.WithAlpha(1f));
    }

    private void OnCheckStealthWhitelist(Entity<DutySVOBushConcealedComponent> ent, ref CheckStealthWhitelistEvent args)
    {
        if (!ent.Comp.Concealed)
            return;

        var viewer = args.User;
        // Владелец, призраки и активные администраторы видят бойца в кусте напрямую.
        if (viewer == ent.Owner ||
            (viewer.HasValue && HasComp<GhostComponent>(viewer.Value)) ||
            _clientAdmin.IsActive())
        {
            args.Cancelled = true;
        }
    }

    private void OnBeforePostShaderRender(Entity<DutySVOBushConcealedComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        if (args.Id != ContentPostShaderIds.Stealth ||
            !ent.Comp.Concealed ||
            !TryComp<StealthComponent>(ent.Owner, out var stealth) ||
            !stealth.Enabled)
        {
            return;
        }

        var viewer = _player.LocalEntity;
        if (viewer == null || !Exists(viewer.Value))
            return;

        var viewerXform = Transform(viewer.Value);
        var targetXform = Transform(ent.Owner);
        if (viewerXform.MapUid != targetXform.MapUid)
            return;

        var dist = (_transform.GetWorldPosition(viewerXform) - _transform.GetWorldPosition(targetXform)).Length();
        if (dist >= ent.Comp.ProximityHideDistance)
            return;

        var range = MathF.Max(0.01f, ent.Comp.ProximityHideDistance - ent.Comp.ProximityRevealDistance);
        var t = 1f - Math.Clamp((dist - ent.Comp.ProximityRevealDistance) / range, 0f, 1f);
        var proximityVis = MathHelper.Lerp(ent.Comp.ConcealedVisibility, ent.Comp.ProximityRevealVisibility, t);
        var baseVis = _stealth.GetVisibility(ent.Owner, stealth);
        var effectiveVis = Math.Clamp(MathF.Max(baseVis, proximityVis), -1f, 1f);

        args.Shader.SetParameter("visibility", effectiveVis);

        var tint = MathF.Max(0f, effectiveVis);
        _sprite.SetColor((ent.Owner, args.Sprite), new Color(tint, tint, 1f, 1f));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _insideNow.Clear();
        var local = _player.LocalEntity;
        if (local.HasValue && Exists(local.Value) && TryComp<TransformComponent>(local.Value, out var localXform))
        {
            var localCoords = _transform.GetMapCoordinates(local.Value, localXform);
            var localWorldPos = localCoords.Position;
            _nearbyBuffer.Clear();
            _lookup.GetEntitiesInRange(localCoords, CanopyQueryRadius, _nearbyBuffer);

            foreach (var bushEnt in _nearbyBuffer)
            {
                var bush = bushEnt.Owner;
                var bushComp = bushEnt.Comp;
                if (!TryComp<FixturesComponent>(bush, out var fixtures) ||
                    !fixtures.Fixtures.TryGetValue(bushComp.FixtureId, out var fixture))
                {
                    continue;
                }

                var bushPhysicsXform = _physics.GetPhysicsTransform(bush);
                if (!_fixtures.TestPoint(fixture.Shape, bushPhysicsXform, localWorldPos))
                    continue;

                _insideNow.Add(bush);
                if (!_fadedBushes.ContainsKey(bush))
                    _fadedBushes[bush] = 1f;
            }
        }

        if (_fadedBushes.Count == 0)
            return;

        var step = CanopyFadeSpeed * frameTime;
        _fadeKeysBuffer.Clear();
        _fadeKeysBuffer.AddRange(_fadedBushes.Keys);

        foreach (var bush in _fadeKeysBuffer)
        {
            if (TerminatingOrDeleted(bush) ||
                !TryComp<SpriteComponent>(bush, out var sprite) ||
                !TryComp<DutySVOBushConcealmentComponent>(bush, out var bushComp))
            {
                _fadedBushes.Remove(bush);
                continue;
            }

            var current = _fadedBushes[bush];
            var target = _insideNow.Contains(bush) ? Math.Clamp(bushComp.CanopyFadeAlpha, 0.15f, 1f) : 1f;
            var next = current < target
                ? MathF.Min(target, current + step)
                : MathF.Max(target, current - step);

            if (!MathHelper.CloseTo(next, current, 0.001f))
            {
                _fadedBushes[bush] = next;
                _sprite.SetColor((bush, sprite), sprite.Color.WithAlpha(next));
            }

            if (!_insideNow.Contains(bush) && next >= 0.999f)
            {
                _sprite.SetColor((bush, sprite), sprite.Color.WithAlpha(1f));
                _fadedBushes.Remove(bush);
            }
        }
    }
}
