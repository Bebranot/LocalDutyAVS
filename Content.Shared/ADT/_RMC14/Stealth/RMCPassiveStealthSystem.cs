using Content.Shared.Foldable;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Stealth;

public sealed class RMCPassiveStealthSystem : EntitySystem
{
    [Dependency] private SharedEntityStorageSystem _entityStorage = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;

    // _Duty: троттлинг Dirty при фейде
    private static readonly TimeSpan FadeDirtyInterval = TimeSpan.FromMilliseconds(100);
    private TimeSpan _nextFadeDirty;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RMCPassiveStealthComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<RMCPassiveStealthComponent, FoldedEvent>(OnFolded, after: [typeof(SharedEntityStorageSystem)]);
        SubscribeLocalEvent<RMCPassiveStealthComponent, ActivateInWorldEvent>(OnToggle);
    }

    private void OnInit(Entity<RMCPassiveStealthComponent> ent, ref ComponentInit args)
    {
        if (_timing.ApplyingState)
            return;

        if (Paused(ent.Owner))
            return;

        ent.Comp.Enabled = false;
        EnsureComp<EntityTurnInvisibleComponent>(ent.Owner);
    }

    private void OnFolded(Entity<RMCPassiveStealthComponent> ent, ref FoldedEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if (ent.Comp.Enabled == null)
            return;

        if (!args.IsFolded)
        {
            _entityStorage.OpenStorage(ent.Owner);
            ent.Comp.Enabled = false;
            return;
        }
        ent.Comp.Enabled = false;
        RemCompDeferred<EntityActiveInvisibleComponent>(ent.Owner);
    }

    private void OnToggle(Entity<RMCPassiveStealthComponent> ent, ref ActivateInWorldEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if (!ent.Comp.Toggleable)
            return;

        if (TryComp<FoldableComponent>(ent.Owner, out var fold) && fold.IsFolded)
            return;

        ent.Comp.Enabled ??= false;

        if (ent.Comp.Enabled.Value)
        {
            ent.Comp.Enabled = false;
            ent.Comp.ToggleTime = _timing.CurTime;
            Dirty(ent.Owner, ent.Comp);
        }
        else
        {
            ent.Comp.Enabled = true;
            ent.Comp.ToggleTime = _timing.CurTime;
            Dirty(ent.Owner, ent.Comp);
        }
    }

    public override void Update(float frameTime)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        // _Duty-start: Dirty во время фейда не чаще ~10 Гц; значение считаем каждый тик, финальное синхронизируем всегда
        if (_net.IsClient)
            return;

        var dirtyNow = _timing.CurTime >= _nextFadeDirty;
        if (dirtyNow)
            _nextFadeDirty = _timing.CurTime + FadeDirtyInterval;
        // _Duty-end

        var stealth = EntityQueryEnumerator<RMCPassiveStealthComponent>();
        while (stealth.MoveNext(out var uid, out var stealthComp))
        {
            if (!stealthComp.Enabled.HasValue)
                continue;

            if (_net.IsClient)
                continue;

            var time = _timing.CurTime - stealthComp.ToggleTime;
            if (stealthComp.Enabled.Value)
            {
                var invis = EnsureComp<EntityActiveInvisibleComponent>(uid);
                var fading = time < stealthComp.Delay; // _Duty
                var newOpacity = fading
                    ? (float)(stealthComp.MaxOpacity - (time / stealthComp.Delay) * (stealthComp.MaxOpacity - stealthComp.MinOpacity)) // Linear function from 1 to MinOpacity
                    : stealthComp.MinOpacity;

                // _Duty-start: в установившемся режиме значение не меняется — не Dirty-им вхолостую
                if (newOpacity != invis.Opacity)
                {
                    invis.Opacity = newOpacity;
                    if (!fading || dirtyNow)
                        Dirty(uid, invis);
                }
                // _Duty-end
            }
            else
            {
                if (!TryComp<EntityActiveInvisibleComponent>(uid, out var invis))
                    continue;

                if (time < stealthComp.Delay)
                {
                    invis.Opacity = (float)(stealthComp.MinOpacity + (time / stealthComp.Delay) * (stealthComp.MaxOpacity - stealthComp.MinOpacity)); // Linear function from MinOpacity to 1
                    if (dirtyNow) // _Duty
                        Dirty(uid, invis);
                    continue;
                }

                RemCompDeferred<EntityActiveInvisibleComponent>(uid);
            }
        }
    }
}
