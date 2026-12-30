// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Audio;
using Content.Server._Duty.Tank.CombatFeedback;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Optics;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Emp;
using Content.Shared.Explosion.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Damage;

/// <summary>
/// Порог стрелкового оружия (35 исходного урона пули) и рикошет, направленная броня и посекторная ДЗ «Реликт»,
/// попадания по узлам, пожар МТО и ППО, отсчёт возгорания БК (cook-off), сброс гусениц, дым ТДА.
/// Ремонт, зарядка и осмотр — в соседнем файле (DutyTankDamageSystem.Verbs.cs).
/// </summary>
public sealed partial class DutyTankDamageSystem : EntitySystem
{
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private DutyTankCombatAudioSystem _combatAudio = default!;
    [Dependency] private DutyTankCombatFeedbackSystem _combatFeedback = default!;
    [Dependency] private HardpointSystem _hardpoints = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private SmokeSystem _smoke = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan FireInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FrameDamageInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AutoExtinguishDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CookOffWarnInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan TdaInterval = TimeSpan.FromSeconds(1.5); // реже и меньше облаков: ТДА держат часами, а дым — это сущности
    private static readonly TimeSpan ImpactMatchWindow = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan DirectHitMatchWindow = TimeSpan.FromSeconds(0.15);

    private static readonly ProtoId<DamageTypePrototype> HeatType = "Heat";
    private static readonly ProtoId<DamageTypePrototype> PiercingType = "Piercing";
    private static readonly ProtoId<DamageTypePrototype> BluntType = "Blunt";

    /// <summary>Слот брони в раме танка: там стоит «Реликт».</summary>
    private const string ArmorSlotId = "armor";

    private const string PrimarySlotId = "primary";
    private const string SecondarySlotId = "secondary";
    private const string WheelSlotId = "wheel-1";

    private static readonly DutyTankModule[] AllModules = Enum.GetValues<DutyTankModule>();
    private static readonly DutyTankArmorSector[] ReliktSectors =
    {
        DutyTankArmorSector.Front,
        DutyTankArmorSector.Left,
        DutyTankArmorSector.Right,
    };

    private EntityQuery<DutyTankDriveComponent> _driveQuery;
    private EntityQuery<GridVehicleMoverComponent> _moverQuery;
    private EntityQuery<DutyTankEngineComponent> _engineQuery;
    private EntityQuery<VehicleInteriorComponent> _interiorQuery;
    private EntityQuery<DamageableComponent> _damageableQuery;
    private EntityQuery<BuckleComponent> _buckleQuery;

    private TimeSpan _nextUpdate;

    // Переиспользуемые буферы, чтобы не аллоцировать на каждое попадание.
    private readonly List<(DutyTankModule Module, float Weight)> _weights = new();
    private readonly List<EntityUid> _passengerBuffer = new();
    private readonly List<(EntityUid Passenger, float Weight)> _crewWeights = new();

    public override void Initialize()
    {
        _driveQuery = GetEntityQuery<DutyTankDriveComponent>();
        _moverQuery = GetEntityQuery<GridVehicleMoverComponent>();
        _engineQuery = GetEntityQuery<DutyTankEngineComponent>();
        _interiorQuery = GetEntityQuery<VehicleInteriorComponent>();
        _damageableQuery = GetEntityQuery<DamageableComponent>();
        _buckleQuery = GetEntityQuery<BuckleComponent>();

        SubscribeLocalEvent<DutyTankDamageComponent, ProjectileReflectAttemptEvent>(OnProjectileReflectAttempt);
        SubscribeLocalEvent<DutyTankDamageComponent, VehicleHardpointDamageRouteEvent>(OnHardpointDamageRoute);
        SubscribeLocalEvent<DutyTankDamageComponent, DamageModifyEvent>(
            OnDamageModify,
            after: new[] { typeof(HardpointSystem) });
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankCrashedEvent>(OnCrashed);
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankExtinguishRequestEvent>(OnExtinguishRequest);
        SubscribeLocalEvent<DutyTankDamageComponent, EmpPulseEvent>(OnEmpPulse);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);

        InitializeVerbs();
    }

    #region Порог стрелкового оружия и запись геометрии попадания

    private void OnProjectileReflectAttempt(Entity<DutyTankDamageComponent> ent, ref ProjectileReflectAttemptEvent args)
    {
        if (args.Cancelled || TerminatingOrDeleted(args.ProjUid))
            return;

        var projUid = args.ProjUid;
        var projComp = args.Component;
        var originalDamage = projComp.Damage.GetTotal().Float();
        var isSmallArms = IsSmallArmsBullet(projUid);

        // Порог 35 исходного урона одной пули (сумма всех типов урона до модификаторов брони).
        // Взрывные/кумулятивные/ЭМИ-снаряды (РПГ, гранаты, 125-мм ОФС/КС) сюда не попадают,
        // даже если их прямой контактный урон меньше 35.
        if (isSmallArms && originalDamage < ent.Comp.SmallArmsDamageThreshold)
        {
            RicochetSmallArmsBullet(ent, projUid, projComp, originalDamage);
            args.Cancelled = true;
            return;
        }

        // Для тяжёлых пуль (>= 35) и всех взрывных/кумулятивных снарядов фиксируем точную геометрию контакта:
        // взрыв SS14 приходит без Origin, поэтому сектор, угол и зона башни берутся отсюда.
        RecordIncomingProjectile(ent, projUid, projComp, !isSmallArms);
    }

    /// <summary>
    /// Считается ли снаряд обычной пулей без взрывчатки, триггера подрыва или ЭМИ.
    /// </summary>
    private bool IsSmallArmsBullet(EntityUid projUid)
    {
        return !HasComp<ExplosiveComponent>(projUid)
               && !HasComp<ExplodeOnTriggerComponent>(projUid)
               && !HasComp<EmpOnTriggerComponent>(projUid);
    }

    private void RicochetSmallArmsBullet(
        Entity<DutyTankDamageComponent> ent,
        EntityUid projUid,
        ProjectileComponent projComp,
        float originalDamage)
    {
        var projXform = Transform(projUid);
        RaiseNetworkEvent(
            new ImpactEffectEvent(ent.Comp.RicochetImpactEffect, GetNetCoordinates(projXform.Coordinates)),
            Filter.Pvs(projXform.Coordinates, entityMan: EntityManager));

        _combatAudio.PlayRicochet(ent.Owner, projXform.Coordinates, originalDamage);
        var localPos = GetTankLocalPoint(Transform(ent.Owner), projXform);
        var sector = ClassifyLocalPointSector(ent.Owner, localPos);
        _combatFeedback.EmitRicochet(ent.Owner, localPos, sector, originalDamage);

        // Если повторный рикошет небезопасен (нет физики, почти нулевая скорость, уже был отскок) —
        // чисто гасим пулю с нулевым уроном.
        if (!TryComp(projUid, out PhysicsComponent? projPhysics))
        {
            StopBulletCleanly(projUid, projComp, null);
            return;
        }

        if (TryComp(projUid, out DutyTankRicochetedComponent? existingRicochet) && existingRicochet.BouncesRemaining <= 0)
        {
            StopBulletCleanly(projUid, projComp, projPhysics);
            return;
        }

        var worldVel = _physics.GetMapLinearVelocity(projUid, component: projPhysics);
        if (worldVel.LengthSquared() < 1f)
        {
            StopBulletCleanly(projUid, projComp, projPhysics);
            return;
        }

        var normal = GetImpactSurfaceNormal(ent.Owner, projXform);
        var velDir = Vector2.Normalize(worldVel);
        if (Vector2.Dot(velDir, normal) >= 0f)
        {
            StopBulletCleanly(projUid, projComp, projPhysics);
            return;
        }

        var reflected = worldVel - 2f * Vector2.Dot(worldVel, normal) * normal;
        var scatter = Angle.FromDegrees(_random.NextFloat(-ent.Comp.RicochetScatterDegrees, ent.Comp.RicochetScatterDegrees));
        var newWorldVel = scatter.RotateVec(reflected) * ent.Comp.RicochetSpeedMultiplier;

        var delta = newWorldVel - worldVel;
        _physics.SetLinearVelocity(projUid, projPhysics.LinearVelocity + delta, body: projPhysics);
        _xform.SetWorldRotation(projUid, newWorldVel.ToWorldAngle());

        var ricochet = EnsureComp<DutyTankRicochetedComponent>(projUid);
        ricochet.IgnoredTank = ent.Owner;
        ricochet.BouncesRemaining = 0;
        Dirty(projUid, ricochet);

        var despawn = EnsureComp<TimedDespawnComponent>(projUid);
        despawn.Lifetime = MathF.Min(despawn.Lifetime > 0f ? despawn.Lifetime : ent.Comp.RicochetMaxLifetime, ent.Comp.RicochetMaxLifetime);
    }

    private void StopBulletCleanly(EntityUid projUid, ProjectileComponent projComp, PhysicsComponent? physics)
    {
        if (physics != null)
            _physics.SetLinearVelocity(projUid, Vector2.Zero, body: physics);

        projComp.ProjectileSpent = true;
        Dirty(projUid, projComp);
        QueueDel(projUid);
    }

    private void RecordIncomingProjectile(
        Entity<DutyTankDamageComponent> ent,
        EntityUid projUid,
        ProjectileComponent projComp,
        bool isExplosiveProjectile)
    {
        var comp = ent.Comp;
        var tankXform = Transform(ent.Owner);
        var projXform = Transform(projUid);
        if (tankXform.MapID != projXform.MapID)
            return;

        var localPos = GetTankLocalPoint(tankXform, projXform);
        var sector = ClassifyLocalPointSector(ent.Owner, localPos);
        var normal = GetLocalSurfaceNormal(ent.Owner, localPos);

        var angleFactor = 1f;
        if (TryComp(projUid, out PhysicsComponent? projPhysics))
        {
            var vel = _physics.GetMapLinearVelocity(projUid, component: projPhysics);
            if (vel.LengthSquared() > 1f)
            {
                var tankRot = _xform.GetWorldRotation(tankXform);
                var localDir = (-tankRot).RotateVec(Vector2.Normalize(vel));
                var cosIncidence = MathF.Abs(Vector2.Dot(localDir, normal));
                if (cosIncidence < comp.ObliqueCosThreshold)
                {
                    var t = Math.Clamp(cosIncidence / MathF.Max(comp.ObliqueCosThreshold, 0.01f), 0f, 1f);
                    angleFactor = MathHelper.Lerp(comp.MinObliqueFactor, 1f, t);
                }
            }
        }

        // Башня Т-90М расположена в центральной/средней части корпуса.
        var (halfX, halfY) = GetHullHalfExtents(ent.Owner);
        var isTurretZone = MathF.Abs(localPos.Y) <= halfY * 0.52f && MathF.Abs(localPos.X) <= halfX * 0.85f;

        comp.LastImpactSector = sector;
        comp.LastImpactAngleFactor = angleFactor;
        comp.LastImpactIsTurretZone = isTurretZone;
        comp.LastImpactIsExplosiveProjectile = isExplosiveProjectile;
        comp.LastImpactProjectile = projUid;
        comp.LastImpactShooter = projComp.Shooter;
        comp.LastImpactLocalPos = localPos;
        comp.LastImpactTime = _timing.CurTime;
        comp.LastImpactTick = _timing.CurTick;
        comp.LastImpactModuleProcessed = false;
    }

    private (float HalfX, float HalfY) GetHullHalfExtents(EntityUid tank)
    {
        if (TryComp(tank, out FixturesComponent? fixtures)
            && fixtures.Fixtures.TryGetValue("world", out var fixture)
            && fixture.Shape is Robust.Shared.Physics.Collision.Shapes.PhysShapeAabb aabb)
        {
            var size = aabb.LocalBounds.Size * 0.5f;
            if (size.X > 0.1f && size.Y > 0.1f)
                return (size.X, size.Y);
        }

        return (1.1f, 1.7f);
    }

    private Vector2 GetTankLocalPoint(TransformComponent tankXform, TransformComponent projXform)
    {
        var delta = _xform.GetWorldPosition(projXform) - _xform.GetWorldPosition(tankXform);
        return (-_xform.GetWorldRotation(tankXform)).RotateVec(delta);
    }

    private Vector2 GetLocalSurfaceNormal(EntityUid tank, Vector2 localPos)
    {
        var (halfX, halfY) = GetHullHalfExtents(tank);
        var nx = localPos.X / MathF.Max(halfX, 0.1f);
        var ny = localPos.Y / MathF.Max(halfY, 0.1f);

        if (MathF.Abs(nx) >= MathF.Abs(ny))
            return nx >= 0f ? Vector2.UnitX : -Vector2.UnitX;

        return ny >= 0f ? Vector2.UnitY : -Vector2.UnitY;
    }

    private Vector2 GetImpactSurfaceNormal(EntityUid tank, TransformComponent projXform)
    {
        var tankXform = Transform(tank);
        var localPos = GetTankLocalPoint(tankXform, projXform);
        var localNormal = GetLocalSurfaceNormal(tank, localPos);
        return _xform.GetWorldRotation(tankXform).RotateVec(localNormal);
    }

    /// <summary>
    /// При нулевом повороте корпус смотрит на юг (-Y): forward = (0, -1), left = (1, 0).
    /// </summary>
    private DutyTankArmorSector ClassifyLocalPointSector(EntityUid tank, Vector2 localPos)
    {
        if (localPos.LengthSquared() <= 0.01f)
            return DutyTankArmorSector.Unknown;

        var (halfX, halfY) = GetHullHalfExtents(tank);
        var nx = localPos.X / MathF.Max(halfX, 0.1f);
        var ny = localPos.Y / MathF.Max(halfY, 0.1f);

        if (MathF.Abs(ny) >= MathF.Abs(nx))
            return ny < 0f ? DutyTankArmorSector.Front : DutyTankArmorSector.Rear;

        return nx > 0f ? DutyTankArmorSector.Left : DutyTankArmorSector.Right;
    }

    #endregion

    #region Маршрутизация урона и пробитие

    private void OnHardpointDamageRoute(Entity<DutyTankDamageComponent> ent, ref VehicleHardpointDamageRouteEvent args)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;
        var tick = _timing.CurTick;

        if (tick != comp.LastProcessedTick)
        {
            comp.LastProcessedTick = tick;
            comp.ProcessedOriginsThisTick.Clear();
            comp.ProcessedNullOriginThisTick = false;
        }

        var total = args.OriginalDamage.GetTotal().Float();
        var isExplosive = IsExplosive(args.OriginalDamage, total);

        ResolveImpactContext(
            ent,
            args.Origin,
            now,
            tick,
            out var sector,
            out var angleFactor,
            out var isTurretZone,
            out var isDuplicateModuleHit);

        var eraCharge = GetReliktSectorCharge(comp, sector);
        var eraChargeRatio = HasActiveRelikt(ent.Owner) ? eraCharge / DutyTankDamageComponent.MaxReliktSectorCharge : 0f;
        var eraActive = sector is DutyTankArmorSector.Front or DutyTankArmorSector.Left or DutyTankArmorSector.Right && eraChargeRatio > 0f;

        // Глобальный бафф ДЗ «Реликт» не должен защищать неприкрытую корму или выбитый сектор —
        // всегда считаем корпус и навесные хардпоинты от исходного урона с единым явным коэффициентом.
        args.UseOriginalDamageForFrame = true;
        args.UseOriginalDamageForHardpoints = true;

        var hullEraScale = eraActive
            ? MathHelper.Lerp(1f, isExplosive ? comp.ReliktHullMitigation : 0.85f, eraChargeRatio)
            : 1f;
        var sectorFrameScale = sector switch
        {
            DutyTankArmorSector.Front => 0.72f,
            DutyTankArmorSector.Left or DutyTankArmorSector.Right => 0.92f,
            DutyTankArmorSector.Rear => 1.15f,
            _ => 0.85f,
        };
        args.FrameDamageScale = hullEraScale * sectorFrameScale * MathHelper.Lerp(0.75f, 1f, angleFactor);

        args.SlotMultipliers = sector switch
        {
            DutyTankArmorSector.Front => new Dictionary<string, float>
            {
                [ArmorSlotId] = eraActive ? 1.0f : 0.0f,
                [PrimarySlotId] = 0.75f * hullEraScale,
                [SecondarySlotId] = 0.45f * hullEraScale,
                [WheelSlotId] = 0.25f * hullEraScale,
            },
            DutyTankArmorSector.Left or DutyTankArmorSector.Right => new Dictionary<string, float>
            {
                [ArmorSlotId] = eraActive ? 1.0f : 0.0f,
                [WheelSlotId] = 0.9f * hullEraScale,
                [PrimarySlotId] = 0.45f * hullEraScale,
                [SecondarySlotId] = 0.25f * hullEraScale,
            },
            DutyTankArmorSector.Rear => new Dictionary<string, float>
            {
                // Корма не прикрыта ДЗ «Реликт».
                [ArmorSlotId] = 0.0f,
                [WheelSlotId] = 0.45f,
                [PrimarySlotId] = 0.4f,
                [SecondarySlotId] = 0.2f,
            },
            _ => new Dictionary<string, float>
            {
                [ArmorSlotId] = eraActive ? 0.65f : 0.0f,
                [WheelSlotId] = 0.7f * hullEraScale,
                [PrimarySlotId] = 0.35f * hullEraScale,
                [SecondarySlotId] = 0.35f * hullEraScale,
            },
        };

        args.ChildDamageScale = isTurretZone ? 0.25f : 0.05f;

        var eraPenMult = eraActive
            ? MathHelper.Lerp(1f, isExplosive ? comp.ReliktShapedChargeMultiplier : comp.ReliktOtherMultiplier, eraChargeRatio)
            : 1f;

        comp.HasPendingRouteContext = true;
        comp.PendingSector = sector;
        comp.PendingAngleFactor = angleFactor;
        comp.PendingEraFactor = eraPenMult;
        comp.PendingEraChargeRatio = eraChargeRatio;
        comp.PendingIsExplosive = isExplosive;
        comp.PendingDuplicateModuleHit = isDuplicateModuleHit;
        comp.PendingIsTurretZone = isTurretZone;
        comp.PendingOrigin = args.Origin ?? comp.LastImpactShooter;
    }

    private void ResolveImpactContext(
        Entity<DutyTankDamageComponent> ent,
        EntityUid? origin,
        TimeSpan now,
        GameTick tick,
        out DutyTankArmorSector sector,
        out float angleFactor,
        out bool isTurretZone,
        out bool isDuplicateModuleHit)
    {
        var comp = ent.Comp;
        isDuplicateModuleHit = false;
        angleFactor = 1f;
        isTurretZone = false;

        if (origin is { } src)
        {
            if (comp.LastImpactProjectile != null
                && comp.LastImpactShooter == src
                && now - comp.LastImpactTime <= DirectHitMatchWindow)
            {
                sector = comp.LastImpactSector;
                angleFactor = comp.LastImpactAngleFactor;
                isTurretZone = comp.LastImpactIsTurretZone;
                if (comp.LastImpactIsExplosiveProjectile && comp.LastImpactModuleProcessed)
                    isDuplicateModuleHit = true;
                else if (comp.LastImpactIsExplosiveProjectile)
                    comp.LastImpactModuleProcessed = true;
            }
            else
            {
                sector = GetHitSector(ent.Owner, src);
                if (!comp.ProcessedOriginsThisTick.Add(src))
                    isDuplicateModuleHit = true;
            }

            return;
        }

        // Взрыв SS14 приходит с Origin == null: сопоставляем с последним прямым контактом снаряда.
        if (comp.LastImpactProjectile != null && now - comp.LastImpactTime <= ImpactMatchWindow)
        {
            sector = comp.LastImpactSector;
            angleFactor = comp.LastImpactAngleFactor;
            isTurretZone = comp.LastImpactIsTurretZone;
            if (comp.LastImpactIsExplosiveProjectile && comp.LastImpactModuleProcessed)
                isDuplicateModuleHit = true;
            else
                comp.LastImpactModuleProcessed = true;
            return;
        }

        // Косвенный взрыв рядом (граната на земле, фугас, детонация): не чаще одного броска узлов за тик.
        sector = DutyTankArmorSector.Unknown;
        if (comp.ProcessedNullOriginThisTick)
            isDuplicateModuleHit = true;
        else
            comp.ProcessedNullOriginThisTick = true;
    }

    private void OnDamageModify(Entity<DutyTankDamageComponent> ent, ref DamageModifyEvent args)
    {
        var comp = ent.Comp;
        var hasRoute = comp.HasPendingRouteContext;
        comp.HasPendingRouteContext = false;

        var total = args.OriginalDamage.GetTotal().Float();
        if (total <= 0f || !TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        if (hasRoute && comp.PendingDuplicateModuleHit)
            return;

        DutyTankArmorSector sector;
        float angleFactor;
        float eraPenMult;
        bool explosive;
        bool isTurretZone;
        EntityUid? origin;

        if (hasRoute)
        {
            sector = comp.PendingSector;
            angleFactor = comp.PendingAngleFactor;
            eraPenMult = comp.PendingEraFactor;
            explosive = comp.PendingIsExplosive;
            isTurretZone = comp.PendingIsTurretZone;
            origin = comp.PendingOrigin;
        }
        else
        {
            ResolveImpactContext(
                ent,
                args.Origin,
                _timing.CurTime,
                _timing.CurTick,
                out sector,
                out angleFactor,
                out isTurretZone,
                out var dup);
            if (dup)
                return;

            explosive = IsExplosive(args.OriginalDamage, total);
            var chargeRatio = HasActiveRelikt(ent.Owner) ? GetReliktSectorCharge(comp, sector) / DutyTankDamageComponent.MaxReliktSectorCharge : 0f;
            eraPenMult = sector is DutyTankArmorSector.Front or DutyTankArmorSector.Left or DutyTankArmorSector.Right && chargeRatio > 0f
                ? MathHelper.Lerp(1f, explosive ? comp.ReliktShapedChargeMultiplier : comp.ReliktOtherMultiplier, chargeRatio)
                : 1f;
            origin = args.Origin ?? comp.LastImpactShooter;
        }

        // Огонь, кулаки и давка (Heat/Blunt без Piercing/Structural) узлы не бросают: пожар и столкновения у танка свои.
        var penetrating = GetPenetratingDamage(args.OriginalDamage);

        // Посекторный расход блоков ДЗ «Реликт» при реальном попадании.
        if (penetrating >= comp.SmallArmsDamageThreshold
            && sector is DutyTankArmorSector.Front or DutyTankArmorSector.Left or DutyTankArmorSector.Right
            && HasActiveRelikt(ent.Owner))
        {
            DepleteReliktSector(ent, sector, penetrating, explosive);
        }

        var sectorMult = GetSectorArmorMultiplier(comp, sector);
        var effectivePen = penetrating * sectorMult * angleFactor * eraPenMult;

        var penetrated = false;
        if (effectivePen >= comp.HitThreshold)
        {
            var chance = Math.Clamp(effectivePen / comp.PenetrationChanceScale, comp.MinPenetrationChance, comp.MaxPenetrationChance);
            penetrated = _random.Prob(chance);
        }

        _combatAudio.PlayHit(ent.Owner, total, penetrated, explosive);

        var localDir = comp.LastImpactProjectile != null && _timing.CurTime - comp.LastImpactTime <= ImpactMatchWindow
            ? comp.LastImpactLocalPos
            : SectorToLocalDirection(sector);

        if (!penetrated)
        {
            if (total >= comp.SmallArmsDamageThreshold || penetrating >= comp.SmallArmsDamageThreshold)
            {
                _combatFeedback.EmitImpact(
                    ent.Owner,
                    total,
                    effectivePen,
                    penetrated: false,
                    explosive,
                    hasShrapnel: false,
                    isTurretZone,
                    sector,
                    localDir,
                    eraPenMult);
            }

            return;
        }

        BuildWeights(sector, isTurretZone, explosive);

        var ammoRackKilled = false;
        var hits = effectivePen >= comp.DoubleHitThreshold ? 2 : 1;
        var cap = effectivePen >= comp.OvermatchThreshold ? comp.MaxOvermatchModuleDamage : comp.MaxModuleDamagePerHit;
        var penT = Math.Clamp((effectivePen - comp.HitThreshold) / MathF.Max(comp.OvermatchThreshold - comp.HitThreshold, 1f), 0f, 1f);
        var dmgMin = MathHelper.Lerp(comp.ModuleDamageMin, comp.ModuleDamageMax * 0.9f, penT);
        var dmgMax = MathHelper.Lerp(comp.ModuleDamageMax, cap, penT);

        for (var i = 0; i < hits && _weights.Count > 0; i++)
        {
            var module = PickWeighted();
            var amount = MathF.Min(cap, _random.NextFloat(dmgMin, dmgMax));
            var before = _modules.GetHealth(ent, module, modules);
            HitModule(ent, modules, module, amount);

            if (module == DutyTankModule.AmmoRack && before > 0f && _modules.GetHealth(ent, module, modules) <= 0f)
                ammoRackKilled = true;
        }

        // Механический отказ автомата заряжания (Autoloader) НЕ ведёт к взрыву БК —
        // угрозу детонации создаёт именно пробитая боеукладка (AmmoRack).
        if (ammoRackKilled && GetAmmoFraction(ent) > 0f)
        {
            if ((modules.OnFire || effectivePen >= comp.AmmoDetonationMinHit)
                && _random.Prob(comp.AmmoDetonationChance * GetAmmoFraction(ent)))
            {
                DetonateAmmo(ent, modules, origin);
                return;
            }

            StartCookOff(ent, modules);
        }

        var shrapnelDealt = false;
        if (_random.Prob(comp.ShrapnelChance))
            shrapnelDealt = Shrapnel(ent, sector, isTurretZone, explosive, hits, origin);

        _combatFeedback.EmitImpact(
            ent.Owner,
            total,
            effectivePen,
            penetrated: true,
            explosive,
            hasShrapnel: shrapnelDealt,
            isTurretZone,
            sector,
            localDir,
            eraPenMult);
    }

    private static Vector2 SectorToLocalDirection(DutyTankArmorSector sector)
    {
        return sector switch
        {
            DutyTankArmorSector.Front => -Vector2.UnitY,
            DutyTankArmorSector.Rear => Vector2.UnitY,
            DutyTankArmorSector.Left => Vector2.UnitX,
            DutyTankArmorSector.Right => -Vector2.UnitX,
            _ => Vector2.Zero,
        };
    }

    private float GetSectorArmorMultiplier(DutyTankDamageComponent comp, DutyTankArmorSector sector)
    {
        return sector switch
        {
            DutyTankArmorSector.Front => comp.FrontArmorMultiplier,
            DutyTankArmorSector.Left or DutyTankArmorSector.Right => comp.SideArmorMultiplier,
            DutyTankArmorSector.Rear => comp.RearArmorMultiplier,
            _ => comp.UnknownArmorMultiplier,
        };
    }

    /// <summary>Пробивающая часть урона: Piercing и Structural, а тепло — только если оно идёт вместе с ними (снаряд, а не огонь).</summary>
    private static float GetPenetratingDamage(DamageSpecifier damage)
    {
        var solid = 0f;
        if (damage.DamageDict.TryGetValue(PiercingType, out var piercing))
            solid += piercing.Float();
        if (damage.DamageDict.TryGetValue("Structural", out var structural))
            solid += structural.Float();

        if (solid <= 0f)
            return 0f;

        if (damage.DamageDict.TryGetValue(HeatType, out var heat))
            solid += heat.Float();

        return solid;
    }

    private bool HasActiveRelikt(EntityUid tank)
    {
        if (!_itemSlots.TryGetSlot((tank, null), ArmorSlotId, out var slot) || slot.Item is not { } armor)
            return false;

        if (!HasComp<VehicleArmorHardpointComponent>(armor))
            return false;

        // Разбитый блок (целостность 0) уже не защищает.
        return !TryComp(armor, out HardpointIntegrityComponent? integrity) || integrity.Integrity > 0f;
    }

    public float GetReliktSectorCharge(DutyTankDamageComponent comp, DutyTankArmorSector sector)
    {
        if (sector is not (DutyTankArmorSector.Front or DutyTankArmorSector.Left or DutyTankArmorSector.Right))
            return 0f;

        return comp.ReliktSectorCharge.TryGetValue(sector, out var charge)
            ? Math.Clamp(charge, 0f, DutyTankDamageComponent.MaxReliktSectorCharge)
            : DutyTankDamageComponent.MaxReliktSectorCharge;
    }

    public bool HasDepletedReliktSector(DutyTankDamageComponent comp)
    {
        foreach (var sector in ReliktSectors)
        {
            if (GetReliktSectorCharge(comp, sector) < DutyTankDamageComponent.MaxReliktSectorCharge - 0.1f)
                return true;
        }

        return false;
    }

    public void RestoreReliktSectors(DutyTankDamageComponent comp, float amount)
    {
        foreach (var sector in ReliktSectors)
        {
            var current = GetReliktSectorCharge(comp, sector);
            if (current < DutyTankDamageComponent.MaxReliktSectorCharge)
                comp.ReliktSectorCharge[sector] = MathF.Min(DutyTankDamageComponent.MaxReliktSectorCharge, current + amount);
        }
    }

    private void DepleteReliktSector(
        Entity<DutyTankDamageComponent> ent,
        DutyTankArmorSector sector,
        float penetrating,
        bool explosive)
    {
        var comp = ent.Comp;
        var current = GetReliktSectorCharge(comp, sector);
        if (current <= 0f)
            return;

        var baseDepletion = explosive ? comp.ReliktExplosiveDepletionBase : comp.ReliktKineticDepletionBase;
        var threatScale = Math.Clamp(penetrating / 220f, 0.5f, 1.8f);
        var depletion = MathF.Min(comp.ReliktMaxDepletionPerHit, baseDepletion * threatScale);
        var updated = MathF.Max(0f, current - depletion);
        comp.ReliktSectorCharge[sector] = updated;

        if (current > 0f && updated <= 0f)
            NotifyCrew(ent, Loc.GetString("duty-tank-damage-relikt-depleted", ("sector", SectorName(sector))), PopupType.MediumCaution);
    }

    private string SectorName(DutyTankArmorSector sector)
    {
        return Loc.GetString(sector switch
        {
            DutyTankArmorSector.Front => "duty-tank-damage-sector-front",
            DutyTankArmorSector.Left => "duty-tank-damage-sector-left",
            DutyTankArmorSector.Right => "duty-tank-damage-sector-right",
            DutyTankArmorSector.Rear => "duty-tank-damage-sector-rear",
            _ => "duty-tank-damage-sector-unknown",
        });
    }

    /// <summary>Доля заряженной карусели АЗ: сумма снарядов всех пушечных хардпоинтов башни, делённая на полную укладку.</summary>
    private float GetAmmoFraction(Entity<DutyTankDamageComponent> ent)
    {
        if (!TryComp(ent, out ItemSlotsComponent? tankSlots))
            return 0f;

        var rounds = 0;
        foreach (var tankSlot in tankSlots.Slots.Values)
        {
            if (tankSlot.Item is not { } turret
                || !HasComp<DutyTankAutoloaderComponent>(turret)
                || !TryComp(turret, out ItemSlotsComponent? turretSlots))
            {
                continue;
            }

            foreach (var turretSlot in turretSlots.Slots.Values)
            {
                if (turretSlot.Item is not { } cannon || !HasComp<DutyTankCannonComponent>(cannon))
                    continue;

                var ev = new GetAmmoCountEvent();
                RaiseLocalEvent(cannon, ref ev);
                rounds += ev.Count;
            }
        }

        return Math.Clamp(rounds / (float) Math.Max(ent.Comp.AmmoFullRounds, 1), 0f, 1f);
    }

    private void FillPassengers(EntityUid tank)
    {
        _passengerBuffer.Clear();
        if (_interiorQuery.TryComp(tank, out var interior))
            _passengerBuffer.AddRange(interior.Passengers);
    }

    /// <summary>Осколки брони: пробитие ранит членов экипажа с учётом направления удара и их места в машине.</summary>
    private bool Shrapnel(
        Entity<DutyTankDamageComponent> ent,
        DutyTankArmorSector sector,
        bool isTurretZone,
        bool explosive,
        int hits,
        EntityUid? origin)
    {
        FillPassengers(ent);
        var dealt = false;
        var victims = hits >= 2 ? 2 : 1;
        for (var i = 0; i < victims && _passengerBuffer.Count > 0; i++)
        {
            var victim = PickCrewByExposure(sector, isTurretZone);
            _passengerBuffer.Remove(victim);

            if (TerminatingOrDeleted(victim) || !_damageableQuery.HasComp(victim))
                continue;

            var damage = new DamageSpecifier(_proto.Index(PiercingType), FixedPoint2.New(_random.NextFloat(ent.Comp.ShrapnelMin, ent.Comp.ShrapnelMax)));
            if (explosive)
                damage.DamageDict[HeatType] = FixedPoint2.New(ent.Comp.ShrapnelHeat);

            // Урон может убить: попап раньше, пока сущность точно жива.
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-shrapnel"), victim, victim, PopupType.MediumCaution);
            _damage.TryChangeDamage(victim, damage, origin: origin);
            dealt = true;
        }

        _passengerBuffer.Clear();
        return dealt;
    }

    private EntityUid PickCrewByExposure(DutyTankArmorSector sector, bool isTurretZone)
    {
        _crewWeights.Clear();
        foreach (var passenger in _passengerBuffer)
        {
            var weight = 1f;
            if (_buckleQuery.TryComp(passenger, out var buckle) && buckle.BuckledTo is { } seat)
            {
                var isDriver = HasComp<DutyTankDriverSeatComponent>(seat);
                var isCommander = HasComp<DutyTankCommanderOpticsSeatComponent>(seat);
                var isGunner = !isCommander && HasComp<VehicleWeaponsSeatComponent>(seat);

                if (isTurretZone)
                {
                    if (isGunner || isCommander)
                        weight = 2.5f;
                    else if (isDriver)
                        weight = 0.7f;
                }
                else if (sector == DutyTankArmorSector.Front)
                {
                    if (isDriver)
                        weight = 2.2f;
                }
                else if (sector == DutyTankArmorSector.Rear)
                {
                    if (isDriver)
                        weight = 0.6f;
                    else
                        weight = 1.2f;
                }
            }

            _crewWeights.Add((passenger, weight));
        }

        var sum = 0f;
        foreach (var (_, w) in _crewWeights)
            sum += w;

        var roll = _random.NextFloat() * sum;
        for (var i = 0; i < _crewWeights.Count; i++)
        {
            roll -= _crewWeights[i].Weight;
            if (roll <= 0f || i == _crewWeights.Count - 1)
                return _crewWeights[i].Passenger;
        }

        return _passengerBuffer[0];
    }

    /// <summary>Управляемая эскалация: возгорание БК с отсчётом, чтобы экипаж мог сработать ППО или покинуть машину.</summary>
    private void StartCookOff(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules)
    {
        if (modules.CookOffActive || GetAmmoFraction(ent) <= 0f)
            return;

        var now = _timing.CurTime;
        modules.CookOffActive = true;
        modules.CookOffUntil = now + TimeSpan.FromSeconds(ent.Comp.CookOffDelay);
        ent.Comp.NextCookOffWarn = now;
        Dirty(ent, modules);

        if (!modules.OnFire)
            _modules.SetFire(ent, true, modules);

        var msg = Loc.GetString("duty-tank-damage-cookoff-started", ("seconds", (int) MathF.Ceiling(ent.Comp.CookOffDelay)));
        NotifyCrew(ent, msg, PopupType.LargeCaution);
        _popup.PopupEntity(msg, ent, PopupType.LargeCaution);
        _audio.PlayPvs(ent.Comp.CookOffWarningSound, ent);
    }

    private void CancelCookOff(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules)
    {
        if (!modules.CookOffActive)
            return;

        modules.CookOffActive = false;
        modules.CookOffUntil = TimeSpan.Zero;
        Dirty(ent, modules);

        // Даём минимальный запас живучести БК, чтобы потушенный пожар не перезапустил таймер мгновенно.
        if (_modules.GetHealth(ent, DutyTankModule.AmmoRack, modules) <= 0f)
            _modules.SetHealth(ent, DutyTankModule.AmmoRack, 15f, modules);

        NotifyCrew(ent, Loc.GetString("duty-tank-damage-cookoff-stopped"), PopupType.Medium);
    }

    /// <summary>Взрыв боекомплекта: экипаж в крит или смерть, башня/АЗ/казённик выбиты, корпус горит и разбит.</summary>
    private void DetonateAmmo(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules, EntityUid? origin)
    {
        var comp = ent.Comp;
        modules.CookOffActive = false;
        modules.CookOffUntil = TimeSpan.Zero;
        Dirty(ent, modules);

        NotifyCrew(ent, Loc.GetString("duty-tank-damage-ammo-detonation"), PopupType.LargeCaution);

        FillPassengers(ent);
        var damage = new DamageSpecifier();
        damage.DamageDict[HeatType] = FixedPoint2.New(comp.AmmoDetonationHeat);
        damage.DamageDict[BluntType] = FixedPoint2.New(comp.AmmoDetonationBlunt);
        foreach (var passenger in _passengerBuffer)
        {
            // Взрыв внутри корпуса: броня экипажа не спасает.
            if (!TerminatingOrDeleted(passenger) && _damageableQuery.HasComp(passenger))
                _damage.TryChangeDamage(passenger, damage, true, origin: origin);
        }
        _passengerBuffer.Clear();

        _modules.SetHealth(ent, DutyTankModule.TurretDrive, 0f, modules);
        _modules.SetHealth(ent, DutyTankModule.Autoloader, 0f, modules);
        _modules.SetHealth(ent, DutyTankModule.GunBreech, 0f, modules);
        _modules.SetHealth(ent, DutyTankModule.AmmoRack, 0f, modules);
        _modules.SetFire(ent, true, modules);
        _hardpoints.DamageHardpoint(ent, ent, comp.AmmoDetonationHullDamage);
        _combatAudio.PlayCookoffBang(ent.Owner);
        _combatFeedback.EmitDestroyed(ent.Owner, isAmmoDetonation: true);

        // Последним: взрыв идёт в очередь и сам попадёт по танку (DamageModifyEvent), а узлы уже выбиты.
        _explosion.QueueExplosion(
            ent,
            comp.AmmoDetonationExplosion,
            comp.AmmoDetonationIntensity,
            comp.AmmoDetonationSlope,
            comp.AmmoDetonationMaxTileIntensity,
            maxTileBreak: 0,
            canCreateVacuum: false,
            user: origin);
    }

    private void OnEmpPulse(Entity<DutyTankDamageComponent> ent, ref EmpPulseEvent args)
    {
        // Дизель, казённик и боеукладку ЭМИ не глушит: отказывает только электроника (DutyTankModulesSystem.EmpModules).
        var seconds = ent.Comp.EmpDuration;
        _modules.ApplyEmp(ent, TimeSpan.FromSeconds(seconds));
        args.Affected = true;

        NotifyCrew(ent, Loc.GetString("duty-tank-damage-emp", ("seconds", (int) seconds)), PopupType.LargeCaution);
    }

    /// <summary>Взрывчатка — это в основном структурный и тепловой урон.</summary>
    private static bool IsExplosive(DamageSpecifier damage, float total)
    {
        if (total <= 0f)
            return false;

        var blast = 0f;
        if (damage.DamageDict.TryGetValue("Structural", out var structural))
            blast += structural.Float();
        if (damage.DamageDict.TryGetValue("Heat", out var heat))
            blast += heat.Float();

        return blast / total >= 0.5f;
    }

    /// <summary>Сторона удара по положению источника; без источника или в упор — Unknown.</summary>
    private DutyTankArmorSector GetHitSector(EntityUid tank, EntityUid? origin)
    {
        if (origin is not { } source
            || TerminatingOrDeleted(source)
            || !TryComp(source, out TransformComponent? sourceXform))
        {
            return DutyTankArmorSector.Unknown;
        }

        var tankXform = Transform(tank);
        if (sourceXform.MapID != tankXform.MapID)
            return DutyTankArmorSector.Unknown;

        var dir = _xform.GetWorldPosition(sourceXform) - _xform.GetWorldPosition(tankXform);
        if (dir.LengthSquared() <= 0.01f)
            return DutyTankArmorSector.Unknown;

        dir = Vector2.Normalize(dir);
        var forward = _xform.GetWorldRotation(tankXform).ToWorldVec();
        var left = new Vector2(-forward.Y, forward.X);
        var along = Vector2.Dot(dir, forward);
        var side = Vector2.Dot(dir, left);

        if (MathF.Abs(along) >= MathF.Abs(side))
            return along > 0f ? DutyTankArmorSector.Front : DutyTankArmorSector.Rear;

        return side > 0f ? DutyTankArmorSector.Left : DutyTankArmorSector.Right;
    }

    private void BuildWeights(DutyTankArmorSector sector, bool isTurretZone, bool explosive)
    {
        _weights.Clear();

        switch (sector)
        {
            case DutyTankArmorSector.Front:
                _weights.Add((DutyTankModule.Optics, 3f));
                _weights.Add((DutyTankModule.TurretDrive, 2f));
                _weights.Add((DutyTankModule.GunBreech, isTurretZone ? 3f : 1.5f));
                _weights.Add((DutyTankModule.Autoloader, 1f));
                return;
            case DutyTankArmorSector.Rear:
                _weights.Add((DutyTankModule.Engine, 4f));
                _weights.Add((DutyTankModule.Transmission, 3f));
                _weights.Add((DutyTankModule.Fuel, 3f));
                _weights.Add((DutyTankModule.AmmoRack, 1f));
                return;
            case DutyTankArmorSector.Left:
            case DutyTankArmorSector.Right:
                var track = sector == DutyTankArmorSector.Left ? DutyTankModule.LeftTrack : DutyTankModule.RightTrack;
                _weights.Add((track, explosive ? 7f : 4f));
                _weights.Add((DutyTankModule.Fuel, 2f));
                _weights.Add((DutyTankModule.Battery, 1.5f));
                _weights.Add((DutyTankModule.AmmoRack, isTurretZone ? 2f : 1.2f));
                _weights.Add((DutyTankModule.Autoloader, isTurretZone ? 1.5f : 0.8f));
                if (isTurretZone)
                    _weights.Add((DutyTankModule.GunBreech, 1.5f));
                return;
        }

        // Источник неизвестен (косвенный взрыв) — в основном внешняя ходовая и оптика, меньше шанс в БК.
        foreach (var module in AllModules)
        {
            var weight = module switch
            {
                DutyTankModule.LeftTrack or DutyTankModule.RightTrack => 2.5f,
                DutyTankModule.Optics => 2f,
                DutyTankModule.AmmoRack => 0.4f,
                _ => 1f,
            };
            _weights.Add((module, weight));
        }
    }

    private DutyTankModule PickWeighted()
    {
        var sum = 0f;
        foreach (var (_, weight) in _weights)
        {
            sum += weight;
        }

        var roll = _random.NextFloat() * sum;
        for (var i = 0; i < _weights.Count; i++)
        {
            roll -= _weights[i].Weight;
            if (roll > 0f && i < _weights.Count - 1)
                continue;

            var module = _weights[i].Module;
            _weights.RemoveAt(i); // второй удар придётся в другой узел
            return module;
        }

        // Недостижимо при непустом списке.
        return _weights[0].Module;
    }

    private void HitModule(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules, DutyTankModule module, float amount)
    {
        _modules.Damage(ent, module, amount, modules);

        if (modules.OnFire || module is not (DutyTankModule.Fuel or DutyTankModule.Engine))
            return;

        // Пробитый бак или двигатель: сильный удар легко поджигает, пустой бак — почти наверняка.
        var chance = 0f;
        if (amount >= 20f)
            chance = 0.35f;
        if (module == DutyTankModule.Fuel && !_modules.IsWorking(ent, DutyTankModule.Fuel, modules))
            chance = 0.6f;

        if (chance > 0f && _random.Prob(chance))
            _modules.SetFire(ent, true, modules);
    }

    private void OnCrashed(Entity<DutyTankDamageComponent> ent, ref DutyTankCrashedEvent args)
    {
        var speed = MathF.Abs(args.Speed);
        if (speed < 3f)
            return;

        var track = _random.Prob(0.5f) ? DutyTankModule.LeftTrack : DutyTankModule.RightTrack;
        _modules.Damage(ent, track, (speed - 2f) * 12f);
        _modules.Damage(ent, DutyTankModule.Transmission, (speed - 2f) * 4f);

        if (speed >= 5f)
            _modules.Damage(ent, DutyTankModule.Optics, 10f);
    }

    #endregion

    #region Оповещения экипажа

    private void NotifyCrew(EntityUid tank, string message, PopupType type = PopupType.MediumCaution)
    {
        if (!_interiorQuery.TryComp(tank, out var interior))
            return;

        foreach (var passenger in interior.Passengers)
        {
            _popup.PopupEntity(message, passenger, passenger, type);
        }
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent args)
    {
        if (args.New > 0f || args.Old <= 0f || !HasComp<DutyTankDamageComponent>(args.Tank))
            return;

        var tank = args.Tank;
        switch (args.Module)
        {
            case DutyTankModule.LeftTrack:
                NotifyCrew(tank, Loc.GetString("duty-tank-damage-track-dropped-left"), PopupType.LargeCaution);
                PlayTrackDrop(tank);
                break;
            case DutyTankModule.RightTrack:
                NotifyCrew(tank, Loc.GetString("duty-tank-damage-track-dropped-right"), PopupType.LargeCaution);
                PlayTrackDrop(tank);
                break;
            case DutyTankModule.Optics:
                NotifyCrew(tank, Loc.GetString("duty-tank-fx-optics-damaged"), PopupType.LargeCaution);
                _combatAudio.PlayModuleSparks(tank);
                break;
            default:
                NotifyCrew(tank, Loc.GetString("duty-tank-damage-module-failed", ("module", ModuleName(args.Module))));
                if (args.Module is DutyTankModule.Battery or DutyTankModule.TurretDrive or DutyTankModule.Autoloader)
                    _combatAudio.PlayModuleSparks(tank);
                break;
        }
    }

    private void PlayTrackDrop(EntityUid tank)
    {
        if (!TryComp(tank, out DutyTankDamageComponent? comp))
            return;

        _audio.PlayPvs(comp.TrackDropSound, tank);
        _audio.PlayPvs(comp.TrackScreechSound, tank);
    }

    private void OnFireChanged(ref DutyTankFireChangedEvent args)
    {
        if (!TryComp(args.Tank, out DutyTankDamageComponent? comp))
            return;

        var now = _timing.CurTime;
        if (args.OnFire)
        {
            comp.BurnStart = now;
            comp.FrameBurnAt = now + TimeSpan.FromSeconds(_random.NextFloat(60f, 90f));
            comp.NextFire = now + FireInterval;
            comp.NextFrameDamage = TimeSpan.Zero;
            comp.NextFx = now;
            comp.NextFireSound = now;

            var message = Loc.GetString("duty-tank-damage-fire-started");
            NotifyCrew(args.Tank, message, PopupType.LargeCaution);
            _popup.PopupEntity(message, args.Tank, PopupType.LargeCaution);
        }
        else
        {
            comp.BurnStart = TimeSpan.Zero;
            if (TryComp(args.Tank, out DutyTankModulesComponent? modules) && modules.CookOffActive)
                CancelCookOff((args.Tank, comp), modules);
        }
    }

    #endregion

    #region ППО

    private void OnExtinguishRequest(Entity<DutyTankDamageComponent> ent, ref DutyTankExtinguishRequestEvent args)
    {
        var user = args.User;
        if (!TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        if (!modules.OnFire && !modules.CookOffActive)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-ppo-no-fire"), user, user);
            return;
        }

        if (modules.ExtinguisherCharges <= 0)
        {
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-ppo-empty"), user, user, PopupType.MediumCaution);
            return;
        }

        FireSuppression(ent, modules);
    }

    /// <summary>Срабатывание ППО: баллон уходит, огонь гаснет, отсчёт возгорания БК сбивается.</summary>
    private void FireSuppression(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules)
    {
        modules.ExtinguisherCharges--;
        Dirty(ent, modules);

        _audio.PlayPvs(ent.Comp.ExtinguisherSound, ent);
        _modules.SetFire(ent, false, modules);
        CancelCookOff(ent, modules);

        var message = Loc.GetString("duty-tank-damage-ppo-fired", ("left", modules.ExtinguisherCharges));
        NotifyCrew(ent, message, PopupType.Medium);
        _popup.PopupEntity(message, ent);
    }

    #endregion

    #region Update

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;

        var query = EntityQueryEnumerator<DutyTankDamageComponent, DutyTankModulesComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var modules, out var xform))
        {
            var ent = new Entity<DutyTankDamageComponent>(uid, comp);

            UpdateTracks(ent, modules);

            if (modules.OnFire)
                UpdateFire(ent, modules, xform, now);

            if (modules.CookOffActive)
                UpdateCookOff(ent, modules, now);

            if (_engineQuery.TryComp(uid, out var engine) && engine.TdaActive && now >= comp.NextTda)
            {
                comp.NextTda = now + TdaInterval;
                SpawnTdaSmoke(comp, xform);
            }
        }
    }

    private void UpdateCookOff(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules, TimeSpan now)
    {
        if (GetAmmoFraction(ent) <= 0f)
        {
            CancelCookOff(ent, modules);
            return;
        }

        if (now >= modules.CookOffUntil)
        {
            DetonateAmmo(ent, modules, null);
            return;
        }

        if (now >= ent.Comp.NextCookOffWarn)
        {
            ent.Comp.NextCookOffWarn = now + CookOffWarnInterval;
            var left = Math.Max(1, (int) MathF.Ceiling((float) (modules.CookOffUntil - now).TotalSeconds));
            NotifyCrew(ent, Loc.GetString("duty-tank-damage-cookoff-tick", ("seconds", left)), PopupType.LargeCaution);
            _audio.PlayPvs(ent.Comp.CookOffWarningSound, ent);
        }
    }

    /// <summary>Резкий поворот на скорости срывает внешнюю гусеницу.</summary>
    private void UpdateTracks(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules)
    {
        if (!_driveQuery.TryComp(ent, out var drive) || !_moverQuery.TryComp(ent, out var mover))
            return;

        var speed = mover.CurrentSpeed;
        var lateral = MathF.Abs(speed * drive.YawRate);
        var excess = lateral - ent.Comp.TrackLateralLimit;
        if (excess <= 0f)
            return;

        // Скорость и поворот одного знака: центр дуги слева, внешняя гусеница правая; задним ходом наоборот.
        var outer = speed * drive.YawRate > 0f ? DutyTankModule.RightTrack : DutyTankModule.LeftTrack;
        if (!_modules.IsWorking(ent, outer, modules))
            return;

        if (!_random.Prob(Math.Min(0.04f * excess, 1f)))
            return;

        _modules.Damage(ent, outer, _random.NextFloat(8f, 20f), modules);
        _audio.PlayPvs(ent.Comp.TrackScreechSound, ent);
    }

    private void UpdateFire(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules, TransformComponent xform, TimeSpan now)
    {
        var comp = ent.Comp;

        // Огонь мог начаться до того, как система подписалась (загрузка карты): запускаем отсчёт сейчас.
        if (comp.BurnStart == TimeSpan.Zero)
        {
            comp.BurnStart = now;
            comp.FrameBurnAt = now + TimeSpan.FromSeconds(_random.NextFloat(60f, 90f));
            comp.NextFire = now + FireInterval;
        }

        // Автоматика ППО: нужна бортовая сеть и баллон.
        if (now - comp.BurnStart >= AutoExtinguishDelay
            && modules.ExtinguisherCharges > 0
            && _engineQuery.TryComp(ent, out var engine)
            && engine.Powered)
        {
            FireSuppression(ent, modules);
            return;
        }

        if (now >= comp.NextFx)
        {
            comp.NextFx = now + TimeSpan.FromSeconds(_random.NextFloat(2f, 3f));
            SpawnFireEffect(comp, xform);
        }

        if (now >= comp.NextFireSound)
        {
            comp.NextFireSound = now + TimeSpan.FromSeconds(4);
            _audio.PlayPvs(comp.FireSound, ent);
        }

        if (now >= comp.NextFire)
        {
            comp.NextFire = now + FireInterval;
            BurnTick(ent, modules);
        }

        if (now >= comp.FrameBurnAt && now >= comp.NextFrameDamage)
        {
            comp.NextFrameDamage = now + FrameDamageInterval;
            _hardpoints.DamageHardpoint(ent, ent, 15f);
        }
    }

    private void BurnTick(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules)
    {
        _modules.Damage(ent, DutyTankModule.Engine, 2f, modules);
        _modules.Damage(ent, DutyTankModule.Fuel, 1.5f, modules);
        _modules.Damage(ent, DutyTankModule.Battery, 0.5f, modules);

        // Пожар подогревает повреждённую боеукладку — если игнорировать огонь, начнётся cook-off.
        if (_modules.GetHealth(ent, DutyTankModule.AmmoRack, modules) < 60f)
        {
            _modules.Damage(ent, DutyTankModule.AmmoRack, 1.5f, modules);
            if (!_modules.IsWorking(ent, DutyTankModule.AmmoRack, modules) && !modules.CookOffActive)
                StartCookOff(ent, modules);
        }

        if (!_interiorQuery.TryComp(ent, out var interior))
            return;

        var heat = new DamageSpecifier(_proto.Index(HeatType), FixedPoint2.New(1));
        _passengerBuffer.Clear();
        _passengerBuffer.AddRange(interior.Passengers);
        foreach (var passenger in _passengerBuffer)
        {
            if (!TerminatingOrDeleted(passenger) && _damageableQuery.HasComp(passenger))
                _damage.TryChangeDamage(passenger, heat, true, false);
        }
        _passengerBuffer.Clear();
    }

    private void SpawnFireEffect(DutyTankDamageComponent comp, TransformComponent xform)
    {
        // МТО у Т-90 сзади.
        var forward = xform.LocalRotation.ToWorldVec();
        var jitter = new Vector2(_random.NextFloat(-0.4f, 0.4f), _random.NextFloat(-0.4f, 0.4f));
        var coords = xform.Coordinates.Offset(-forward * 1.2f + jitter);
        SpawnAttachedTo(comp.FireEffect, coords);
    }

    private void SpawnTdaSmoke(DutyTankDamageComponent comp, TransformComponent xform)
    {
        var forward = xform.LocalRotation.ToWorldVec();
        var coords = xform.Coordinates.Offset(-forward * 2.2f);

        var smoke = SpawnAttachedTo(comp.SmokeEffect, coords);
        _smoke.StartSmoke(smoke, new Solution(), 8f, _random.Next(3, 6));
    }

    #endregion
}
