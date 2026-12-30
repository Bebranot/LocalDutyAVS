// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Crew;
using Content.Shared._Duty.Concussion;
using Content.Shared._Duty.Tank.CombatFeedback;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.CombatFeedback;

/// <summary>
/// Серверный координатор боевой обратной связи Т-90М:
/// преобразует реальные события стрельбы, попаданий, пробитий, отказов узлов и разрушения
/// в единые сетевые события с дедупликацией и дозированными эффектами контузии/приглушения слуха/оглушения.
/// </summary>
public sealed class DutyTankCombatFeedbackSystem : EntitySystem
{
    [Dependency] private DutyTankCrewMembershipSystem _crew = default!;
    [Dependency] private SharedConcussionSystem _concussion = default!;
    [Dependency] private SharedStaminaSystem _stamina = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private VehicleTurretSystem _turret = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan CoaxCooldown = TimeSpan.FromSeconds(0.22);
    private static readonly TimeSpan CannonCooldown = TimeSpan.FromSeconds(0.15);
    private static readonly TimeSpan RicochetCooldown = TimeSpan.FromSeconds(0.15);
    private static readonly TimeSpan NonPenImpactCooldown = TimeSpan.FromSeconds(0.18);
    private static readonly TimeSpan PenetrationCooldown = TimeSpan.FromSeconds(0.08);
    private static readonly TimeSpan ShockPopupCooldown = TimeSpan.FromSeconds(3.0);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromSeconds(0.5);

    private const float SevereHullEnter = 0.35f;
    private const float SevereHullExit = 0.45f;
    private const float ExteriorCannonRange = 16f;
    private const float ExteriorImpactRange = 20f;
    private const float ExteriorDestroyRange = 26f;

    private sealed class TankFeedbackState
    {
        public uint NextSeq = 1;
        public TimeSpan NextCoax;
        public TimeSpan NextCannon;
        public TimeSpan NextRicochet;
        public TimeSpan NextNonPenImpact;
        public TimeSpan NextPenetration;
        public bool SevereDamageLatched;
        public bool DestroyedEmitted;
    }

    private sealed class CrewShockTracking
    {
        public TimeSpan StunCooldownUntil;
        public TimeSpan NextPopup;
    }

    private readonly Dictionary<EntityUid, TankFeedbackState> _tankStates = new();
    private readonly Dictionary<EntityUid, CrewShockTracking> _crewTracking = new();
    private readonly HashSet<EntityUid> _crewBuffer = new();
    private readonly List<EntityUid> _staleCrew = new();
    private TimeSpan _nextCleanup;

    private EntityQuery<ActorComponent> _actorQuery;
    private EntityQuery<BuckleComponent> _buckleQuery;
    private EntityQuery<ConcussionComponent> _concussionQuery;
    private EntityQuery<StaminaComponent> _staminaQuery;
    private EntityQuery<DutyTankHatchComponent> _hatchQuery;
    private EntityQuery<DutyTankDamageComponent> _damageQuery;
    private EntityQuery<HardpointIntegrityComponent> _integrityQuery;
    private EntityQuery<VehicleWeaponsSeatComponent> _weaponsSeatQuery;

    public override void Initialize()
    {
        _actorQuery = GetEntityQuery<ActorComponent>();
        _buckleQuery = GetEntityQuery<BuckleComponent>();
        _concussionQuery = GetEntityQuery<ConcussionComponent>();
        _staminaQuery = GetEntityQuery<StaminaComponent>();
        _hatchQuery = GetEntityQuery<DutyTankHatchComponent>();
        _damageQuery = GetEntityQuery<DutyTankDamageComponent>();
        _integrityQuery = GetEntityQuery<HardpointIntegrityComponent>();
        _weaponsSeatQuery = GetEntityQuery<VehicleWeaponsSeatComponent>();

        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);
        SubscribeLocalEvent<VehicleHardpointAmmoComponent, GunShotEvent>(OnWeaponGunShot);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);
        SubscribeLocalEvent<DutyTankDamageComponent, HardpointIntegrityChangedEvent>(OnHardpointIntegrityChanged);
        SubscribeLocalEvent<VehicleFrameIntegrityChangedEvent>(OnFrameIntegrityChanged);
        SubscribeLocalEvent<DutyTankDamageComponent, ComponentShutdown>(OnTankShutdown);
        SubscribeLocalEvent<DutyTankDamageComponent, EntityTerminatingEvent>(OnTankTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _tankStates.Clear();
        _crewTracking.Clear();
        _crewBuffer.Clear();
        _staleCrew.Clear();
    }

    private void OnTankShutdown(Entity<DutyTankDamageComponent> ent, ref ComponentShutdown args)
    {
        _tankStates.Remove(ent.Owner);
    }

    private void OnTankTerminating(Entity<DutyTankDamageComponent> ent, ref EntityTerminatingEvent args)
    {
        _tankStates.Remove(ent.Owner);
    }

    private TankFeedbackState GetState(EntityUid tank)
    {
        if (!_tankStates.TryGetValue(tank, out var state))
        {
            state = new TankFeedbackState();
            _tankStates[tank] = state;
        }

        return state;
    }

    #region Триггеры событий

    private void OnCannonFired(ref DutyTankCannonFiredEvent args)
    {
        if (TerminatingOrDeleted(args.Tank) || !_damageQuery.HasComp(args.Tank))
            return;

        var state = GetState(args.Tank);
        var now = _timing.CurTime;
        if (now < state.NextCannon)
            return;

        state.NextCannon = now + CannonCooldown;

        var recoilDir = Vector2.UnitY; // корпус смотрит на -Y, отдача вдоль +Y
        BroadcastFeedback(
            args.Tank,
            DutyTankFeedbackKind.CannonFire,
            severity: 0.72f,
            localDirection: recoilDir,
            sector: DutyTankArmorSector.Front,
            module: null,
            hasShrapnel: false,
            exteriorRange: ExteriorCannonRange);
    }

    private void OnWeaponGunShot(Entity<VehicleHardpointAmmoComponent> ent, ref GunShotEvent args)
    {
        // Основное 125-мм орудие обрабатывается отдельно через DutyTankCannonFiredEvent.
        if (HasComp<DutyTankCannonComponent>(ent.Owner))
            return;

        if (!_turret.TryGetVehicle(ent.Owner, out var tank) || TerminatingOrDeleted(tank) || !_damageQuery.HasComp(tank))
            return;

        var state = GetState(tank);
        var now = _timing.CurTime;
        if (now < state.NextCoax)
            return;

        state.NextCoax = now + CoaxCooldown;

        BroadcastFeedback(
            tank,
            DutyTankFeedbackKind.CoaxSustainedFire,
            severity: 0.25f,
            localDirection: Vector2.UnitY,
            sector: DutyTankArmorSector.Front,
            module: null,
            hasShrapnel: false,
            exteriorRange: 0f);
    }

    /// <summary>Рикошет стрелкового боеприпаса (&lt;35 урона) от брони.</summary>
    public void EmitRicochet(EntityUid tank, Vector2 localDirection, DutyTankArmorSector sector, float damage)
    {
        if (TerminatingOrDeleted(tank))
            return;

        var state = GetState(tank);
        var now = _timing.CurTime;
        if (now < state.NextRicochet)
            return;

        state.NextRicochet = now + RicochetCooldown;
        var severity = Math.Clamp(damage / 45f, 0.12f, 0.28f);

        BroadcastFeedback(
            tank,
            DutyTankFeedbackKind.LightRicochet,
            severity,
            NormalizeOrZero(localDirection),
            sector,
            module: null,
            hasShrapnel: false,
            exteriorRange: 0f);
    }

    /// <summary>Существенное попадание (тяжёлое непробитие, близкий взрыв, прямой РПГ или пробитие).</summary>
    public void EmitImpact(
        EntityUid tank,
        float totalDamage,
        float effectivePen,
        bool penetrated,
        bool explosive,
        bool hasShrapnel,
        bool isTurretZone,
        DutyTankArmorSector sector,
        Vector2 localDirection,
        float eraFactor)
    {
        if (TerminatingOrDeleted(tank))
            return;

        var state = GetState(tank);
        var now = _timing.CurTime;

        if (penetrated)
        {
            if (now < state.NextPenetration)
                return;

            state.NextPenetration = now + PenetrationCooldown;
            var severity = Math.Clamp(0.55f + (effectivePen / 320f) * 0.45f, 0.55f, 1f);

            BroadcastFeedback(
                tank,
                DutyTankFeedbackKind.Penetration,
                severity,
                NormalizeOrZero(localDirection),
                sector,
                module: null,
                hasShrapnel: hasShrapnel,
                exteriorRange: ExteriorImpactRange);

            ApplyCrewShockForImpact(
                tank,
                DutyTankFeedbackKind.Penetration,
                severity,
                sector,
                isTurretZone,
                hasShrapnel);
            return;
        }

        if (now < state.NextNonPenImpact)
            return;

        state.NextNonPenImpact = now + NonPenImpactCooldown;

        var kind = explosive
            ? (sector == DutyTankArmorSector.Unknown
                ? DutyTankFeedbackKind.NearbyExplosion
                : DutyTankFeedbackKind.DirectRpgOrHeavyHit)
            : DutyTankFeedbackKind.HeavyNonPenHit;

        // ДЗ «Реликт» заметно ослабляет силу ощущаемого удара при кумулятивном попадании.
        var eraDampen = kind == DutyTankFeedbackKind.DirectRpgOrHeavyHit
            ? Math.Clamp(0.55f + 0.45f * eraFactor, 0.55f, 1f)
            : 1f;
        var baseSeverity = Math.Clamp(totalDamage / 220f, 0.25f, 1f);
        var finalSeverity = Math.Clamp(baseSeverity * eraDampen, 0.2f, 1f);

        BroadcastFeedback(
            tank,
            kind,
            finalSeverity,
            NormalizeOrZero(localDirection),
            sector,
            module: null,
            hasShrapnel: false,
            exteriorRange: kind == DutyTankFeedbackKind.NearbyExplosion ? 0f : ExteriorImpactRange);

        ApplyCrewShockForImpact(tank, kind, finalSeverity, sector, isTurretZone, hasShrapnel: false);
    }

    /// <summary>Уничтожение танка или детонация БК (идемпотентно).</summary>
    public void EmitDestroyed(EntityUid tank, bool isAmmoDetonation)
    {
        if (TerminatingOrDeleted(tank))
            return;

        var state = GetState(tank);
        if (state.DestroyedEmitted)
            return;

        state.DestroyedEmitted = true;

        BroadcastFeedback(
            tank,
            DutyTankFeedbackKind.Destroyed,
            severity: 1f,
            localDirection: Vector2.Zero,
            sector: DutyTankArmorSector.Unknown,
            module: null,
            hasShrapnel: isAmmoDetonation,
            exteriorRange: ExteriorDestroyRange);

        ApplyCrewShockForImpact(
            tank,
            DutyTankFeedbackKind.Destroyed,
            severity: 1f,
            DutyTankArmorSector.Unknown,
            isTurretZone: true,
            hasShrapnel: isAmmoDetonation);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent args)
    {
        if (TerminatingOrDeleted(args.Tank) || !_damageQuery.HasComp(args.Tank))
            return;

        if (args.Old <= 0f || args.New > 0f)
            return;

        var isMobility = args.Module is DutyTankModule.LeftTrack
            or DutyTankModule.RightTrack
            or DutyTankModule.Engine
            or DutyTankModule.Transmission;

        var kind = isMobility
            ? DutyTankFeedbackKind.MobilityLoss
            : DutyTankFeedbackKind.ModuleDisabled;

        var severity = args.Module switch
        {
            DutyTankModule.Optics => 0.65f,
            DutyTankModule.AmmoRack => 0.9f,
            DutyTankModule.GunBreech => 0.75f,
            _ => 0.55f,
        };

        BroadcastFeedback(
            args.Tank,
            kind,
            severity,
            Vector2.Zero,
            DutyTankArmorSector.Unknown,
            args.Module,
            hasShrapnel: false,
            exteriorRange: 0f);
    }

    private void OnFireChanged(ref DutyTankFireChangedEvent args)
    {
        if (TerminatingOrDeleted(args.Tank) || !_damageQuery.HasComp(args.Tank) || !args.OnFire)
            return;

        BroadcastFeedback(
            args.Tank,
            DutyTankFeedbackKind.FireStart,
            severity: 0.7f,
            Vector2.UnitY,
            DutyTankArmorSector.Rear,
            module: DutyTankModule.Engine,
            hasShrapnel: false,
            exteriorRange: 0f);
    }

    private void OnHardpointIntegrityChanged(Entity<DutyTankDamageComponent> ent, ref HardpointIntegrityChangedEvent args)
    {
        if (!_integrityQuery.TryComp(ent.Owner, out var integrity) || integrity.MaxIntegrity <= 0f)
            return;

        var fraction = integrity.Integrity / integrity.MaxIntegrity;
        var state = GetState(ent.Owner);

        if (fraction <= 0f)
        {
            EmitDestroyed(ent.Owner, isAmmoDetonation: false);
            return;
        }

        if (fraction >= SevereHullExit)
        {
            state.SevereDamageLatched = false;
            return;
        }

        if (fraction < SevereHullEnter && !state.SevereDamageLatched)
        {
            state.SevereDamageLatched = true;
            BroadcastFeedback(
                ent.Owner,
                DutyTankFeedbackKind.SevereDamage,
                severity: 0.8f,
                Vector2.Zero,
                DutyTankArmorSector.Unknown,
                module: null,
                hasShrapnel: false,
                exteriorRange: 0f);

            ApplyCrewShockForImpact(
                ent.Owner,
                DutyTankFeedbackKind.SevereDamage,
                severity: 0.65f,
                DutyTankArmorSector.Unknown,
                isTurretZone: false,
                hasShrapnel: false);
        }
    }

    private void OnFrameIntegrityChanged(ref VehicleFrameIntegrityChangedEvent args)
    {
        if (args.Intact || !_damageQuery.HasComp(args.Vehicle))
            return;

        EmitDestroyed(args.Vehicle, isAmmoDetonation: false);
    }

    #endregion

    #region Рассылка и эффекты экипажа

    private void BroadcastFeedback(
        EntityUid tank,
        DutyTankFeedbackKind kind,
        float severity,
        Vector2 localDirection,
        DutyTankArmorSector sector,
        DutyTankModule? module,
        bool hasShrapnel,
        float exteriorRange)
    {
        var state = GetState(tank);
        var seq = state.NextSeq++;
        var filter = Filter.Empty();

        _crewBuffer.Clear();
        _crew.GetCrewMembers(tank, _crewBuffer);
        foreach (var member in _crewBuffer)
        {
            if (_actorQuery.TryComp(member, out var actor))
                filter.AddPlayer(actor.PlayerSession);
        }

        if (exteriorRange > 0f)
        {
            var tankPos = _xform.GetMapCoordinates(tank);
            var rangeSq = exteriorRange * exteriorRange;
            foreach (var session in _players.Sessions)
            {
                if (session.AttachedEntity is not { } listener || _crewBuffer.Contains(listener))
                    continue;

                var pos = _xform.GetMapCoordinates(listener);
                if (pos.MapId != tankPos.MapId)
                    continue;

                if ((pos.Position - tankPos.Position).LengthSquared() <= rangeSq)
                    filter.AddPlayer(session);
            }
        }

        _crewBuffer.Clear();
        if (filter.Count == 0)
            return;

        RaiseNetworkEvent(new DutyTankCombatFeedbackEvent(
            GetNetEntity(tank),
            kind,
            Math.Clamp(severity, 0f, 1f),
            localDirection,
            sector,
            module,
            hasShrapnel,
            seq), filter);
    }

    /// <summary>
    /// Серверно-авторитетная контузия, приглушение слуха, расход стамины и короткое оглушение
    /// ТОЛЬКО при серьёзных ударах, пробитиях, контузиях и разрушении.
    /// </summary>
    private void ApplyCrewShockForImpact(
        EntityUid tank,
        DutyTankFeedbackKind kind,
        float severity,
        DutyTankArmorSector sector,
        bool isTurretZone,
        bool hasShrapnel)
    {
        float baseConcussion;
        float baseSuppressionSeconds;
        float baseSuppressionStrength;
        float baseStamina;
        float baseJitterSeconds;
        float baseStunSeconds;
        bool allowStunWhenBuckled;

        switch (kind)
        {
            case DutyTankFeedbackKind.HeavyNonPenHit:
                if (severity < 0.6f)
                {
                    baseConcussion = 5f * severity;
                    baseSuppressionSeconds = 0f;
                    baseSuppressionStrength = 0f;
                    baseStamina = 5f * severity;
                    baseJitterSeconds = 0.5f;
                    baseStunSeconds = 0f;
                    allowStunWhenBuckled = false;
                }
                else
                {
                    baseConcussion = MathHelper.Lerp(8f, 16f, (severity - 0.6f) / 0.4f);
                    baseSuppressionSeconds = 1.5f;
                    baseSuppressionStrength = 0.25f;
                    baseStamina = MathHelper.Lerp(8f, 14f, (severity - 0.6f) / 0.4f);
                    baseJitterSeconds = 0.9f;
                    baseStunSeconds = 0f;
                    allowStunWhenBuckled = false;
                }
                break;

            case DutyTankFeedbackKind.NearbyExplosion:
                baseConcussion = MathHelper.Lerp(10f, 24f, severity);
                baseSuppressionSeconds = MathHelper.Lerp(2.0f, 3.5f, severity);
                baseSuppressionStrength = MathHelper.Lerp(0.25f, 0.45f, severity);
                baseStamina = MathHelper.Lerp(8f, 18f, severity);
                baseJitterSeconds = 1.1f;
                baseStunSeconds = severity >= 0.85f ? 0.7f : 0f;
                allowStunWhenBuckled = false;
                break;

            case DutyTankFeedbackKind.DirectRpgOrHeavyHit:
                baseConcussion = MathHelper.Lerp(16f, 34f, severity);
                baseSuppressionSeconds = MathHelper.Lerp(2.5f, 4.5f, severity);
                baseSuppressionStrength = MathHelper.Lerp(0.35f, 0.60f, severity);
                baseStamina = MathHelper.Lerp(12f, 26f, severity);
                baseJitterSeconds = 1.3f;
                baseStunSeconds = severity >= 0.75f ? 1.0f : 0f;
                allowStunWhenBuckled = false;
                break;

            case DutyTankFeedbackKind.Penetration:
                baseConcussion = hasShrapnel
                    ? MathHelper.Lerp(30f, 52f, severity)
                    : MathHelper.Lerp(24f, 44f, severity);
                baseSuppressionSeconds = hasShrapnel
                    ? MathHelper.Lerp(4.5f, 7.0f, severity)
                    : MathHelper.Lerp(3.5f, 6.0f, severity);
                baseSuppressionStrength = hasShrapnel ? 0.75f : 0.60f;
                baseStamina = hasShrapnel
                    ? MathHelper.Lerp(26f, 44f, severity)
                    : MathHelper.Lerp(20f, 36f, severity);
                baseJitterSeconds = hasShrapnel ? 1.8f : 1.4f;
                baseStunSeconds = hasShrapnel ? 1.6f : 1.2f;
                allowStunWhenBuckled = true;
                break;

            case DutyTankFeedbackKind.SevereDamage:
                baseConcussion = 18f;
                baseSuppressionSeconds = 3.0f;
                baseSuppressionStrength = 0.40f;
                baseStamina = 15f;
                baseJitterSeconds = 1.0f;
                baseStunSeconds = 0f;
                allowStunWhenBuckled = false;
                break;

            case DutyTankFeedbackKind.Destroyed:
                baseConcussion = 55f;
                baseSuppressionSeconds = DutyTankCrewShockComponent.MaxSuppressionSeconds;
                baseSuppressionStrength = 0.90f;
                baseStamina = 45f;
                baseJitterSeconds = 2.0f;
                baseStunSeconds = DutyTankCrewShockComponent.MaxStunSeconds;
                allowStunWhenBuckled = true;
                break;

            default:
                return;
        }

        var hatchOpen = _hatchQuery.TryComp(tank, out var hatch) && hatch.Open;
        var blastHatchScale = hatchOpen && kind is DutyTankFeedbackKind.NearbyExplosion or DutyTankFeedbackKind.DirectRpgOrHeavyHit
            ? 1.20f
            : 1.0f;

        var now = _timing.CurTime;
        _crewBuffer.Clear();
        _crew.GetCrewMembers(tank, _crewBuffer);

        foreach (var member in _crewBuffer)
        {
            if (TerminatingOrDeleted(member) || !_mobState.IsAlive(member))
                continue;

            var buckled = _buckleQuery.TryComp(member, out var buckle) && buckle.BuckledTo != null;
            var buckleScale = buckled ? 0.65f : 1.0f;
            var seatExposure = ComputeSeatExposure(member, sector, isTurretZone);
            var protection = _concussion.GetProtection(member);
            var hearingFactor = 1f - protection;
            var overallScale = buckleScale * seatExposure * blastHatchScale;

            // 1. Шкала контузии (существующая система _Duty.Concussion).
            var concGain = Math.Clamp(baseConcussion * overallScale * hearingFactor, 0f, 55f);
            if (concGain >= 1f && _concussionQuery.TryComp(member, out var concComp))
                _concussion.AddRaw(member, concGain, concComp);

            // 2. Приглушение механических шумов/лёгкий звон (с жёстким потолком длительности).
            var suppressSec = Math.Clamp(
                baseSuppressionSeconds * Math.Clamp(overallScale, 0.5f, 1.25f) * Math.Max(0.35f, hearingFactor),
                0f,
                DutyTankCrewShockComponent.MaxSuppressionSeconds);
            if (suppressSec >= 0.5f)
            {
                var shock = EnsureComp<DutyTankCrewShockComponent>(member);
                var newUntil = now + TimeSpan.FromSeconds(suppressSec);
                var capUntil = now + TimeSpan.FromSeconds(DutyTankCrewShockComponent.MaxSuppressionSeconds);
                if (newUntil > capUntil)
                    newUntil = capUntil;

                shock.Tank = tank;
                if (newUntil > shock.HearingSuppressionUntil)
                    shock.HearingSuppressionUntil = newUntil;

                var strength = Math.Clamp(baseSuppressionStrength * Math.Max(0.3f, hearingFactor), 0f, 1f);
                shock.SuppressionStrength = MathF.Max(shock.SuppressionStrength, strength);
                Dirty(member, shock);
            }

            // 3. Расход стамины.
            var stamDmg = baseStamina * overallScale;
            if (stamDmg >= 2f && _staminaQuery.TryComp(member, out var stamComp))
                _stamina.TakeStaminaDamage(member, stamDmg, stamComp, visual: false);

            // 4. Короткая дрожь.
            if (baseJitterSeconds > 0f && overallScale >= 0.6f)
            {
                var amp = Math.Clamp(8f * severity * overallScale, 3f, 14f);
                _jitter.DoJitter(member, TimeSpan.FromSeconds(baseJitterSeconds * Math.Min(overallScale, 1.2f)), refresh: true, amplitude: amp, frequency: 6f);
            }

            // 5. Короткое оглушение (stun) с жёстким потолком 2с и защитой от станлока (6с КД).
            if (!_crewTracking.TryGetValue(member, out var tracking))
            {
                tracking = new CrewShockTracking();
                _crewTracking[member] = tracking;
            }

            if (baseStunSeconds > 0f && (allowStunWhenBuckled || !buckled) && now >= tracking.StunCooldownUntil)
            {
                var stunSec = Math.Clamp(
                    baseStunSeconds * (buckled ? 0.65f : 1.0f) * seatExposure,
                    0f,
                    DutyTankCrewShockComponent.MaxStunSeconds);

                if (stunSec >= 0.4f)
                {
                    var stunDuration = TimeSpan.FromSeconds(stunSec);
                    if (_stun.TryAddStunDuration(member, stunDuration, visualized: false))
                        tracking.StunCooldownUntil = now + stunDuration + TimeSpan.FromSeconds(DutyTankCrewShockComponent.StunCooldownSeconds);
                }
            }

            // 6. Короткое diegetic-уведомление с анти-спам КД.
            if (now >= tracking.NextPopup)
            {
                string? msgKey = kind switch
                {
                    DutyTankFeedbackKind.Destroyed => "duty-tank-fx-destroyed",
                    DutyTankFeedbackKind.SevereDamage => "duty-tank-fx-severe-damage",
                    DutyTankFeedbackKind.Penetration => "duty-tank-fx-concussion-heavy",
                    DutyTankFeedbackKind.DirectRpgOrHeavyHit when concGain >= 14f => "duty-tank-fx-disoriented",
                    DutyTankFeedbackKind.NearbyExplosion when concGain >= 12f => "duty-tank-fx-concussion-mild",
                    DutyTankFeedbackKind.HeavyNonPenHit when concGain >= 10f => "duty-tank-fx-concussion-mild",
                    _ => null,
                };

                if (msgKey != null)
                {
                    tracking.NextPopup = now + ShockPopupCooldown;
                    _popup.PopupEntity(Loc.GetString(msgKey), member, member,
                        kind is DutyTankFeedbackKind.Destroyed or DutyTankFeedbackKind.Penetration
                            ? PopupType.LargeCaution
                            : PopupType.MediumCaution);
                }
            }
        }

        _crewBuffer.Clear();
    }

    private float ComputeSeatExposure(EntityUid member, DutyTankArmorSector sector, bool isTurretZone)
    {
        if (!_buckleQuery.TryComp(member, out var buckle) || buckle.BuckledTo is not { } seat)
            return 1.0f;

        var isDriver = HasComp<DutyTankDriverSeatComponent>(seat);
        var isTurretCrew = !isDriver && _weaponsSeatQuery.HasComp(seat);

        if (isTurretZone)
            return isTurretCrew ? 1.15f : 0.80f;

        return sector switch
        {
            DutyTankArmorSector.Front => isDriver ? 1.15f : 0.85f,
            DutyTankArmorSector.Rear => isDriver ? 0.75f : 1.05f,
            _ => 0.95f,
        };
    }

    private static Vector2 NormalizeOrZero(Vector2 v)
    {
        var lenSq = v.LengthSquared();
        return lenSq > 0.0001f ? v / MathF.Sqrt(lenSq) : Vector2.Zero;
    }

    #endregion

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextCleanup)
            return;

        _nextCleanup = now + CleanupInterval;

        var query = EntityQueryEnumerator<DutyTankCrewShockComponent>();
        while (query.MoveNext(out var uid, out var shock))
        {
            if (now >= shock.HearingSuppressionUntil || TerminatingOrDeleted(uid) || !_mobState.IsAlive(uid))
                RemCompDeferred<DutyTankCrewShockComponent>(uid);
        }

        _staleCrew.Clear();
        foreach (var (uid, track) in _crewTracking)
        {
            if (TerminatingOrDeleted(uid) || (now >= track.StunCooldownUntil && now >= track.NextPopup))
                _staleCrew.Add(uid);
        }

        foreach (var uid in _staleCrew)
            _crewTracking.Remove(uid);
    }
}
