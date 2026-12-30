// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared._Duty.SVO.BushConcealment;
using Content.Shared.Administration.Managers;
using Content.Shared.Ghost.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Standing;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Server._Duty.SVO.BushConcealment;

/// <summary>
/// Серверная система мягкой маскировки в густых кустах для карт СВО.
/// Отслеживает только сущности, реально находящиеся внутри сенсорных фикстур кустов,
/// без полного сканирования всех кустов против всех игроков каждый тик.
/// </summary>
public sealed class DutySVOBushConcealmentSystem : EntitySystem
{
    private const float CheckIntervalSeconds = 0.1f;
    private const float MinimumLightRadius = 0.5f;
    private const float TeleportMoveThreshold = 0.08f;
    private const float ConcealedShimmerFrequency = 0.25f;
    private const string BushExamineDesc = "duty-svo-bush-concealed-examine";

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedAdminManager _admin = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly HashSet<EntityUid> _occupants = new();
    private readonly List<EntityUid> _occupantsBuffer = new();
    private readonly List<EntityUid> _bushBuffer = new();
    private float _checkAccumulator;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DutySVOBushConcealmentComponent, StartCollideEvent>(OnBushStartCollide);
        SubscribeLocalEvent<DutySVOBushConcealmentComponent, EndCollideEvent>(OnBushEndCollide);
        SubscribeLocalEvent<DutySVOBushConcealmentComponent, ComponentShutdown>(OnBushShutdown);
        SubscribeLocalEvent<DutySVOBushConcealmentComponent, EntityTerminatingEvent>(OnBushTerminating);

        SubscribeLocalEvent<DutySVOBushConcealedComponent, ComponentShutdown>(OnConcealedShutdown);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, EntityTerminatingEvent>(OnConcealedTerminating);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, EntParentChangedMessage>(OnOccupantParentChanged);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, DownedEvent>(OnOccupantDowned);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, StoodEvent>(OnOccupantStood);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, MobStateChangedEvent>(OnOccupantMobStateChanged, after: [typeof(SharedStealthSystem)]);
        SubscribeLocalEvent<DutySVOBushConcealedComponent, CheckStealthWhitelistEvent>(OnCheckStealthWhitelist);

        SubscribeLocalEvent<GunComponent, GunShotEvent>(OnGunShot);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_occupants.Count == 0)
            return;

        _checkAccumulator += frameTime;
        if (_checkAccumulator < CheckIntervalSeconds)
            return;

        _checkAccumulator = 0f;
        var curTime = _timing.CurTime;

        _occupantsBuffer.Clear();
        _occupantsBuffer.AddRange(_occupants);

        foreach (var mob in _occupantsBuffer)
        {
            if (TerminatingOrDeleted(mob) || !TryComp<DutySVOBushConcealedComponent>(mob, out var comp))
            {
                _occupants.Remove(mob);
                continue;
            }

            EvaluateOccupant(mob, comp, curTime);
        }
    }

    private void OnBushStartCollide(Entity<DutySVOBushConcealmentComponent> ent, ref StartCollideEvent args)
    {
        if (args.OurFixtureId != ent.Comp.FixtureId)
            return;

        var mob = args.OtherEntity;
        if (TerminatingOrDeleted(mob) ||
            !HasComp<StandingStateComponent>(mob) ||
            !HasComp<MobStateComponent>(mob))
        {
            return;
        }

        if (!TryComp<DutySVOBushConcealedComponent>(mob, out var state))
        {
            state = AddComp<DutySVOBushConcealedComponent>(mob);
            SnapshotPreExistingStealth(mob, state);

            var xform = Transform(mob);
            state.LastWorldPos = _transform.GetWorldPosition(xform);
            state.LastMapUid = xform.MapUid;
            state.LastCheckTime = _timing.CurTime;
        }

        state.ActiveBushes.Add(ent.Owner);
        _occupants.Add(mob);
        RefreshEffectiveParameters(state);
        Dirty(mob, state);
    }

    private void OnBushEndCollide(Entity<DutySVOBushConcealmentComponent> ent, ref EndCollideEvent args)
    {
        if (args.OurFixtureId != ent.Comp.FixtureId)
            return;

        RemoveBushFromOccupant(args.OtherEntity, ent.Owner);
    }

    private void OnBushShutdown(Entity<DutySVOBushConcealmentComponent> ent, ref ComponentShutdown args)
    {
        RemoveBushFromAllOccupants(ent.Owner);
    }

    private void OnBushTerminating(Entity<DutySVOBushConcealmentComponent> ent, ref EntityTerminatingEvent args)
    {
        RemoveBushFromAllOccupants(ent.Owner);
    }

    private void RemoveBushFromAllOccupants(EntityUid bush)
    {
        if (_occupants.Count == 0)
            return;

        _occupantsBuffer.Clear();
        _occupantsBuffer.AddRange(_occupants);

        foreach (var mob in _occupantsBuffer)
        {
            RemoveBushFromOccupant(mob, bush);
        }
    }

    private void RemoveBushFromOccupant(EntityUid mob, EntityUid bush)
    {
        if (!TryComp<DutySVOBushConcealedComponent>(mob, out var state))
        {
            _occupants.Remove(mob);
            return;
        }

        if (!state.ActiveBushes.Remove(bush))
            return;

        if (state.ActiveBushes.Count > 0)
        {
            RefreshEffectiveParameters(state);
            Dirty(mob, state);
            return;
        }

        CleanupOccupant(mob, state, removeComponent: true);
    }

    private void OnConcealedShutdown(Entity<DutySVOBushConcealedComponent> ent, ref ComponentShutdown args)
    {
        _occupants.Remove(ent.Owner);
        if (!ent.Comp.CleanedUp && !TerminatingOrDeleted(ent.Owner))
            RestoreStealthState(ent.Owner, ent.Comp);
        ent.Comp.CleanedUp = true;
    }

    private void OnConcealedTerminating(Entity<DutySVOBushConcealedComponent> ent, ref EntityTerminatingEvent args)
    {
        _occupants.Remove(ent.Owner);
        ent.Comp.CleanedUp = true;
    }

    private void OnOccupantParentChanged(Entity<DutySVOBushConcealedComponent> ent, ref EntParentChangedMessage args)
    {
        var mob = ent.Owner;
        if (TerminatingOrDeleted(mob))
        {
            _occupants.Remove(mob);
            return;
        }

        var xform = args.Transform;
        // Если боец сменил карту или оказался внутри контейнера/техники — снимаем маскировку куста.
        if (xform.MapUid != ent.Comp.LastMapUid || (xform.ParentUid != xform.GridUid && xform.ParentUid != xform.MapUid))
        {
            CleanupOccupant(mob, ent.Comp, removeComponent: true);
            return;
        }

        // При заметном телепорте в пределах той же карты немедленно демаскируем и обновляем позицию.
        var pos = _transform.GetWorldPosition(xform);
        if ((pos - ent.Comp.LastWorldPos).Length() > TeleportMoveThreshold)
        {
            ent.Comp.StationarySince = null;
            ent.Comp.LastWorldPos = pos;
            SetConcealed(mob, ent.Comp, false);
        }
    }

    private void OnOccupantDowned(Entity<DutySVOBushConcealedComponent> ent, ref DownedEvent args)
    {
        ent.Comp.StationarySince = null;
        EvaluateOccupant(ent.Owner, ent.Comp, _timing.CurTime);
    }

    private void OnOccupantStood(Entity<DutySVOBushConcealedComponent> ent, ref StoodEvent args)
    {
        ent.Comp.StationarySince = null;
        SetConcealed(ent.Owner, ent.Comp, false);
    }

    private void OnOccupantMobStateChanged(Entity<DutySVOBushConcealedComponent> ent, ref MobStateChangedEvent args)
    {
        // SharedStealthSystem.OnMobStateChanged меняет Enabled при смерти/воскрешении —
        // возвращаем актуальное состояние маскировки куста.
        if (!TryComp<StealthComponent>(ent.Owner, out var stealth))
            return;

        if (ent.Comp.Concealed)
        {
            _stealth.SetEnabled(ent.Owner, true, stealth);
            _stealth.SetVisibility(ent.Owner, ent.Comp.ConcealedVisibility, stealth);
        }
        else if (ent.Comp.ManagedStealth)
        {
            _stealth.SetEnabled(ent.Owner, false, stealth);
            _stealth.SetVisibility(ent.Owner, 1f, stealth);
        }
    }

    private void OnCheckStealthWhitelist(Entity<DutySVOBushConcealedComponent> ent, ref CheckStealthWhitelistEvent args)
    {
        if (!ent.Comp.Concealed)
            return;

        if (!args.User.HasValue)
            return;

        var examiner = args.User.Value;
        // Владелец, призраки и активные администраторы всегда могут осматривать скрытого бойца.
        if (examiner == ent.Owner || HasComp<GhostComponent>(examiner) || _admin.IsAdmin(examiner))
        {
            args.Cancelled = true;
            return;
        }

        // Осмотр вплотную к кусту позволяет заметить и изучить скрытого бойца.
        var examinerXform = Transform(examiner);
        var targetXform = Transform(ent.Owner);
        if (examinerXform.MapUid == targetXform.MapUid)
        {
            var dist = (_transform.GetWorldPosition(examinerXform) - _transform.GetWorldPosition(targetXform)).Length();
            if (dist <= ent.Comp.ProximityRevealDistance)
                args.Cancelled = true;
        }
    }

    private void OnGunShot(Entity<GunComponent> gun, ref GunShotEvent args)
    {
        var shooter = args.User;
        if (!_occupants.Contains(shooter) || !TryComp<DutySVOBushConcealedComponent>(shooter, out var state))
            return;

        var revealDuration = GetMaxShotRevealDuration(state);
        state.RevealUntil = _timing.CurTime + TimeSpan.FromSeconds(revealDuration);
        state.StationarySince = null;
        SetConcealed(shooter, state, false);
    }

    private void EvaluateOccupant(EntityUid mob, DutySVOBushConcealedComponent state, TimeSpan curTime)
    {
        // Удаляем разрушенные/удалённые кусты из списка активных контактов.
        PruneInvalidBushes(mob, state);
        if (state.ActiveBushes.Count == 0)
        {
            CleanupOccupant(mob, state, removeComponent: true);
            return;
        }

        var xform = Transform(mob);
        var curPos = _transform.GetWorldPosition(xform);
        var curMap = xform.MapUid;

        // Если сущность попала в контейнер/технику или сменила карту — выводим из куста.
        if (curMap != state.LastMapUid || (xform.ParentUid != xform.GridUid && xform.ParentUid != xform.MapUid))
        {
            CleanupOccupant(mob, state, removeComponent: true);
            return;
        }

        var elapsed = (float)(curTime - state.LastCheckTime).TotalSeconds;
        var posDelta = (curPos - state.LastWorldPos).Length();
        state.LastWorldPos = curPos;
        state.LastMapUid = curMap;
        state.LastCheckTime = curTime;

        GetEffectiveThresholds(state, out var moveSpeedThreshold, out var concealDelay);

        var isDown = _standing.IsDown(mob);
        var isPulled = TryComp<PullableComponent>(mob, out var pullable) && pullable.BeingPulled;
        var isMovingVelocity = TryComp<PhysicsComponent>(mob, out var physics) && physics.LinearVelocity.Length() > moveSpeedThreshold;
        var isMovingDelta = elapsed > 0.001f ? (posDelta / elapsed) > moveSpeedThreshold : posDelta > TeleportMoveThreshold;
        var isShotRevealed = curTime < state.RevealUntil;
        var hasActiveLight = HasActiveLight(mob);

        if (!isDown || isPulled || isMovingVelocity || isMovingDelta || isShotRevealed || hasActiveLight)
        {
            state.StationarySince = null;
            SetConcealed(mob, state, false);
            return;
        }

        state.StationarySince ??= curTime;
        if ((curTime - state.StationarySince.Value).TotalSeconds >= concealDelay)
        {
            SetConcealed(mob, state, true);
        }
    }

    private void PruneInvalidBushes(EntityUid mob, DutySVOBushConcealedComponent state)
    {
        if (state.ActiveBushes.Count == 0)
            return;

        _bushBuffer.Clear();
        var mobMap = Transform(mob).MapUid;
        foreach (var bush in state.ActiveBushes)
        {
            if (TerminatingOrDeleted(bush) ||
                !HasComp<DutySVOBushConcealmentComponent>(bush) ||
                Transform(bush).MapUid != mobMap)
            {
                _bushBuffer.Add(bush);
            }
        }

        foreach (var invalid in _bushBuffer)
        {
            state.ActiveBushes.Remove(invalid);
        }

        if (_bushBuffer.Count > 0 && state.ActiveBushes.Count > 0)
        {
            RefreshEffectiveParameters(state);
            Dirty(mob, state);
        }
    }

    private void RefreshEffectiveParameters(DutySVOBushConcealedComponent state)
    {
        var bestVis = 1f;
        var revealDist = 0f;
        var hideDist = 0f;
        var found = false;

        foreach (var bush in state.ActiveBushes)
        {
            if (!TryComp<DutySVOBushConcealmentComponent>(bush, out var bushComp))
                continue;

            if (!found)
            {
                bestVis = bushComp.ConcealedVisibility;
                revealDist = bushComp.ProximityRevealDistance;
                hideDist = bushComp.ProximityHideDistance;
                found = true;
            }
            else
            {
                bestVis = MathF.Min(bestVis, bushComp.ConcealedVisibility);
                revealDist = MathF.Min(revealDist, bushComp.ProximityRevealDistance);
                hideDist = MathF.Max(hideDist, bushComp.ProximityHideDistance);
            }
        }

        if (!found)
            return;

        state.ConcealedVisibility = Math.Clamp(bestVis, -1f, 1f);
        state.ProximityRevealDistance = MathF.Max(0.1f, revealDist);
        state.ProximityHideDistance = MathF.Max(state.ProximityRevealDistance + 0.1f, hideDist);
    }

    private void GetEffectiveThresholds(DutySVOBushConcealedComponent state, out float moveSpeedThreshold, out float concealDelay)
    {
        moveSpeedThreshold = 0.25f;
        concealDelay = 0.35f;
        var found = false;

        foreach (var bush in state.ActiveBushes)
        {
            if (!TryComp<DutySVOBushConcealmentComponent>(bush, out var bushComp))
                continue;

            if (!found)
            {
                moveSpeedThreshold = bushComp.MoveSpeedThreshold;
                concealDelay = bushComp.ConcealDelay;
                found = true;
            }
            else
            {
                moveSpeedThreshold = MathF.Max(moveSpeedThreshold, bushComp.MoveSpeedThreshold);
                concealDelay = MathF.Min(concealDelay, bushComp.ConcealDelay);
            }
        }
    }

    private float GetMaxShotRevealDuration(DutySVOBushConcealedComponent state)
    {
        var maxDuration = 3.5f;
        var found = false;

        foreach (var bush in state.ActiveBushes)
        {
            if (!TryComp<DutySVOBushConcealmentComponent>(bush, out var bushComp))
                continue;

            if (!found)
            {
                maxDuration = bushComp.ShotRevealDuration;
                found = true;
            }
            else
            {
                maxDuration = MathF.Max(maxDuration, bushComp.ShotRevealDuration);
            }
        }

        return maxDuration;
    }

    private bool HasActiveLight(EntityUid mob)
    {
        if (IsLightActive(mob))
            return true;

        if (TryComp<HandsComponent>(mob, out var hands))
        {
            foreach (var held in _hands.EnumerateHeld((mob, hands)))
            {
                if (IsLightActive(held))
                    return true;
            }
        }

        var slots = _inventory.GetSlotEnumerator(mob);
        while (slots.NextItem(out var worn))
        {
            if (IsLightActive(worn))
                return true;
        }

        return false;
    }

    private bool IsLightActive(EntityUid ent)
    {
        if (TryComp<HandheldLightComponent>(ent, out var hl) && hl.Activated)
            return true;

        if (TryComp<PointLightComponent>(ent, out var pl) &&
            pl.Enabled &&
            pl.Energy > 0f &&
            pl.Radius > MinimumLightRadius)
        {
            return true;
        }

        return false;
    }

    private void SnapshotPreExistingStealth(EntityUid mob, DutySVOBushConcealedComponent state)
    {
        if (!TryComp<StealthComponent>(mob, out var existing))
        {
            state.HadPreExistingStealth = false;
            state.ManagedStealth = false;
            return;
        }

        state.HadPreExistingStealth = true;
        state.ManagedStealth = false;
        state.PrevEnabled = existing.Enabled;
        state.PrevEnabledOnDeath = existing.EnabledOnDeath;
        state.PrevLastVisibility = _stealth.GetVisibility(mob, existing);
        state.PrevMinVisibility = existing.MinVisibility;
        state.PrevMaxVisibility = existing.MaxVisibility;
        state.PrevExamineThreshold = existing.ExamineThreshold;
        state.PrevShimmerFrequency = existing.ShimmerFrequency;
        state.PrevExaminedDesc = existing.ExaminedDesc;
    }

    private void SetConcealed(EntityUid mob, DutySVOBushConcealedComponent state, bool concealed)
    {
        if (state.Concealed == concealed)
            return;

        state.Concealed = concealed;
        Dirty(mob, state);

        if (concealed)
        {
            if (!TryComp<StealthComponent>(mob, out var stealth))
            {
                stealth = AddComp<StealthComponent>(mob);
                state.ManagedStealth = true;
            }

            stealth.MinVisibility = MathF.Min(stealth.MinVisibility, state.ConcealedVisibility);
            stealth.MaxVisibility = MathF.Max(stealth.MaxVisibility, 1f);
            stealth.ExamineThreshold = 0.5f;
            stealth.ShimmerFrequency = ConcealedShimmerFrequency;
            stealth.EnabledOnDeath = true;
            stealth.ExaminedDesc = BushExamineDesc;

            _stealth.SetEnabled(mob, true, stealth);
            _stealth.SetVisibility(mob, state.ConcealedVisibility, stealth);
            Dirty(mob, stealth);
            return;
        }

        if (state.ManagedStealth)
        {
            if (TryComp<StealthComponent>(mob, out var stealth))
            {
                _stealth.SetVisibility(mob, 1f, stealth);
                _stealth.SetEnabled(mob, false, stealth);
            }
        }
        else if (state.HadPreExistingStealth)
        {
            RestoreStealthState(mob, state);
        }
    }

    private void CleanupOccupant(EntityUid mob, DutySVOBushConcealedComponent state, bool removeComponent)
    {
        _occupants.Remove(mob);
        state.ActiveBushes.Clear();
        state.Concealed = false;
        state.StationarySince = null;

        if (!state.CleanedUp && !TerminatingOrDeleted(mob))
        {
            RestoreStealthState(mob, state);
            state.CleanedUp = true;
        }

        if (removeComponent && !TerminatingOrDeleted(mob))
            RemCompDeferred<DutySVOBushConcealedComponent>(mob);
    }

    private void RestoreStealthState(EntityUid mob, DutySVOBushConcealedComponent state)
    {
        if (state.ManagedStealth)
        {
            state.ManagedStealth = false;
            if (HasComp<StealthComponent>(mob))
                RemCompDeferred<StealthComponent>(mob);
            return;
        }

        if (!state.HadPreExistingStealth || !TryComp<StealthComponent>(mob, out var stealth))
            return;

        stealth.MinVisibility = state.PrevMinVisibility;
        stealth.MaxVisibility = state.PrevMaxVisibility;
        stealth.ExamineThreshold = state.PrevExamineThreshold;
        stealth.ShimmerFrequency = state.PrevShimmerFrequency;
        stealth.EnabledOnDeath = state.PrevEnabledOnDeath;
        stealth.ExaminedDesc = state.PrevExaminedDesc;
        _stealth.SetVisibility(mob, state.PrevLastVisibility, stealth);
        _stealth.SetEnabled(mob, state.PrevEnabled, stealth);
        Dirty(mob, stealth);
    }
}
