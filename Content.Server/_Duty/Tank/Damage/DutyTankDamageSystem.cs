// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Duty.Tank.Audio;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._Duty.Tank.Damage;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Chemistry.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Emp;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Damage;

/// <summary>
/// Попадания по узлам, пожар МТО и ППО, сброс гусениц на крутых поворотах, дым ТДА.
/// Ремонт, зарядка и осмотр - в соседнем файле (DutyTankDamageSystem.Verbs.cs).
/// </summary>
public sealed partial class DutyTankDamageSystem : EntitySystem
{
    [Dependency] private DutyTankModulesSystem _modules = default!;
    [Dependency] private DutyTankCombatAudioSystem _combatAudio = default!;
    [Dependency] private HardpointSystem _hardpoints = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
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
    private static readonly TimeSpan TdaInterval = TimeSpan.FromSeconds(1.5); // реже и меньше облаков: ТДА держат часами, а дым — это сущности

    private static readonly ProtoId<DamageTypePrototype> HeatType = "Heat";
    private static readonly ProtoId<DamageTypePrototype> PiercingType = "Piercing";
    private static readonly ProtoId<DamageTypePrototype> BluntType = "Blunt";

    /// <summary>Слот брони в раме танка: там стоит «Реликт».</summary>
    private const string ArmorSlotId = "armor";

    /// <summary>Откуда пришёл удар относительно корпуса.</summary>
    private enum HitSector : byte
    {
        Unknown,
        Front,
        Rear,
        Left,
        Right,
    }

    private static readonly DutyTankModule[] AllModules = Enum.GetValues<DutyTankModule>();

    private EntityQuery<DutyTankDriveComponent> _driveQuery;
    private EntityQuery<GridVehicleMoverComponent> _moverQuery;
    private EntityQuery<DutyTankEngineComponent> _engineQuery;
    private EntityQuery<VehicleInteriorComponent> _interiorQuery;
    private EntityQuery<DamageableComponent> _damageableQuery;

    private TimeSpan _nextUpdate;

    // Переиспользуемый список весов, чтобы не аллоцировать на каждое попадание.
    private readonly List<(DutyTankModule Module, float Weight)> _weights = new();

    // Копия пассажиров: TryChangeDamage может убить моба и вытащить его из салона посреди обхода.
    private readonly List<EntityUid> _passengerBuffer = new();

    public override void Initialize()
    {
        _driveQuery = GetEntityQuery<DutyTankDriveComponent>();
        _moverQuery = GetEntityQuery<GridVehicleMoverComponent>();
        _engineQuery = GetEntityQuery<DutyTankEngineComponent>();
        _interiorQuery = GetEntityQuery<VehicleInteriorComponent>();
        _damageableQuery = GetEntityQuery<DamageableComponent>();

        // Пара (DutyTankDamageComponent, DamageModifyEvent) наша: хардпоинты RMC слушают его на своём компоненте.
        SubscribeLocalEvent<DutyTankDamageComponent, DamageModifyEvent>(OnDamageModify);
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankCrashedEvent>(OnCrashed);
        SubscribeLocalEvent<DutyTankDamageComponent, DutyTankExtinguishRequestEvent>(OnExtinguishRequest);
        // Пара (DutyTankDamageComponent, EmpPulseEvent) свободна: проверено grep по Content.*
        SubscribeLocalEvent<DutyTankDamageComponent, EmpPulseEvent>(OnEmpPulse);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);

        InitializeVerbs();
    }

    #region Попадания

    private void OnDamageModify(Entity<DutyTankDamageComponent> ent, ref DamageModifyEvent args)
    {
        // Берём исходный урон: рама и хардпоинты его уже режут и перераспределяют.
        var total = args.OriginalDamage.GetTotal().Float();
        if (total <= 0f || !TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        // Взрыв приходит в многотайловую раму несколько раз за один тик: один бросок по узлам на тик.
        // Окно по времени не годится — оно глотало бы честные попадания очереди пулемёта.
        // Урон корпусу это не затрагивает: событие мы не меняем.
        var tick = _timing.CurTick;
        if (tick == ent.Comp.LastModuleHitTick)
            return;

        ent.Comp.LastModuleHitTick = tick;

        // Огонь, кулаки и давка (Heat/Blunt без Piercing/Structural) узлы не бросают: пожар и столкновения у танка свои.
        var penetrating = GetPenetratingDamage(args.OriginalDamage);

        // Пробитие — это и есть попадание по узлу; остальное броня держит, и звучит это иначе.
        var explosive = IsExplosive(args.OriginalDamage, total);
        var sector = GetHitSector(ent.Owner, args.Origin);
        var penetrated = false;
        if (penetrating >= ent.Comp.HitThreshold)
        {
            var chance = Math.Clamp(penetrating / 150f, 0.1f, 0.75f);

            // Блок «Реликта» гасит удары спереди и с бортов; с кормы и с неизвестной стороны он не помогает.
            if (sector is HitSector.Front or HitSector.Left or HitSector.Right && HasActiveRelikt(ent.Owner))
                chance *= explosive ? ent.Comp.ReliktShapedChargeMultiplier : ent.Comp.ReliktOtherMultiplier;

            penetrated = _random.Prob(chance);
        }

        _combatAudio.PlayHit(ent.Owner, total, penetrated, explosive);

        if (!penetrated)
            return;

        BuildWeights(sector, explosive);

        var autoloaderKilled = false;
        var hits = penetrating >= ent.Comp.DoubleHitThreshold ? 2 : 1;
        for (var i = 0; i < hits && _weights.Count > 0; i++)
        {
            var module = PickWeighted();
            var amount = penetrating * _random.NextFloat(0.35f, 0.7f);
            var before = _modules.GetHealth(ent, module, modules);
            HitModule(ent, modules, module, amount);

            if (module == DutyTankModule.Autoloader && before > 0f && _modules.GetHealth(ent, module, modules) <= 0f)
                autoloaderKilled = true;
        }

        // Детонацию даёт только то попадание, что убило карусель: добитая карусель уже не рвётся второй раз
        // (иначе собственный взрыв танка по цепочке перебивал бы узел снова).
        if (autoloaderKilled
            && (modules.OnFire || penetrating >= ent.Comp.AmmoDetonationMinHit)
            && _random.Prob(ent.Comp.AmmoDetonationChance * GetAmmoFraction(ent)))
        {
            DetonateAmmo(ent, modules, args.Origin);
            return;
        }

        if (_random.Prob(ent.Comp.ShrapnelChance))
            Shrapnel(ent, explosive, hits, args.Origin);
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

    /// <summary>Осколки брони: пробитие ранит одного члена экипажа (при сильном попадании — двух).</summary>
    private void Shrapnel(Entity<DutyTankDamageComponent> ent, bool explosive, int hits, EntityUid? origin)
    {
        FillPassengers(ent);
        var victims = hits >= 2 ? 2 : 1;
        for (var i = 0; i < victims && _passengerBuffer.Count > 0; i++)
        {
            var index = _random.Next(_passengerBuffer.Count);
            var victim = _passengerBuffer[index];
            _passengerBuffer.RemoveAt(index);

            if (TerminatingOrDeleted(victim) || !_damageableQuery.HasComp(victim))
                continue;

            var damage = new DamageSpecifier(_proto.Index(PiercingType), FixedPoint2.New(_random.NextFloat(ent.Comp.ShrapnelMin, ent.Comp.ShrapnelMax)));
            if (explosive)
                damage.DamageDict[HeatType] = FixedPoint2.New(ent.Comp.ShrapnelHeat);

            // Урон может убить: попап раньше, пока сущность точно жива.
            _popup.PopupEntity(Loc.GetString("duty-tank-damage-shrapnel"), victim, victim, PopupType.MediumCaution);
            _damage.TryChangeDamage(victim, damage, origin: origin);
        }

        _passengerBuffer.Clear();
    }

    /// <summary>Взрыв боекомплекта: экипаж в крит или смерть, башня и АЗ выбиты, корпус горит и разбит.</summary>
    private void DetonateAmmo(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules, EntityUid? origin)
    {
        var comp = ent.Comp;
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
        _modules.SetFire(ent, true, modules);
        _hardpoints.DamageHardpoint(ent, ent, comp.AmmoDetonationHullDamage);
        _combatAudio.PlayCookoffBang(ent.Owner);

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
        // Дизель ЭМИ не глушит: отказывает только электроника (список узлов — DutyTankModulesSystem.EmpModules).
        var seconds = ent.Comp.EmpDuration;
        _modules.ApplyEmp(ent, TimeSpan.FromSeconds(seconds));
        args.Affected = true;

        NotifyCrew(ent, Loc.GetString("duty-tank-damage-emp", ("seconds", (int) seconds)), PopupType.LargeCaution);
    }

    /// <summary>Взрывчатка - это в основном структурный и тепловой урон.</summary>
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
    private HitSector GetHitSector(EntityUid tank, EntityUid? origin)
    {
        if (origin is not { } source
            || TerminatingOrDeleted(source)
            || !TryComp(source, out TransformComponent? sourceXform))
        {
            return HitSector.Unknown;
        }

        var tankXform = Transform(tank);
        if (sourceXform.MapID != tankXform.MapID)
            return HitSector.Unknown;

        var dir = _xform.GetWorldPosition(sourceXform) - _xform.GetWorldPosition(tankXform);
        if (dir.LengthSquared() <= 0.01f)
            return HitSector.Unknown;

        dir = Vector2.Normalize(dir);
        var forward = _xform.GetWorldRotation(tankXform).ToWorldVec();
        var left = new Vector2(-forward.Y, forward.X);
        var along = Vector2.Dot(dir, forward);
        var side = Vector2.Dot(dir, left);

        if (MathF.Abs(along) >= MathF.Abs(side))
            return along > 0f ? HitSector.Front : HitSector.Rear;

        return side > 0f ? HitSector.Left : HitSector.Right;
    }

    private void BuildWeights(HitSector sector, bool explosive)
    {
        _weights.Clear();

        switch (sector)
        {
            case HitSector.Front:
                _weights.Add((DutyTankModule.Optics, 3f));
                _weights.Add((DutyTankModule.TurretDrive, 2f));
                _weights.Add((DutyTankModule.Autoloader, 1f));
                return;
            case HitSector.Rear:
                _weights.Add((DutyTankModule.Engine, 4f));
                _weights.Add((DutyTankModule.Transmission, 3f));
                _weights.Add((DutyTankModule.Fuel, 3f));
                return;
            case HitSector.Left:
            case HitSector.Right:
                var track = sector == HitSector.Left ? DutyTankModule.LeftTrack : DutyTankModule.RightTrack;
                _weights.Add((track, explosive ? 8f : 4f));
                _weights.Add((DutyTankModule.Fuel, 2f));
                _weights.Add((DutyTankModule.Battery, 2f));
                return;
        }

        // Источник неизвестен - узлы равновероятны.
        foreach (var module in AllModules)
        {
            _weights.Add((module, 1f));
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

        // Пробитый бак или двигатель: сильный удар легко поджигает, пустой бак - почти наверняка.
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
            default:
                NotifyCrew(tank, Loc.GetString("duty-tank-damage-module-failed", ("module", ModuleName(args.Module))));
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
        }
    }

    #endregion

    #region ППО

    private void OnExtinguishRequest(Entity<DutyTankDamageComponent> ent, ref DutyTankExtinguishRequestEvent args)
    {
        var user = args.User;
        if (!TryComp(ent, out DutyTankModulesComponent? modules))
            return;

        if (!modules.OnFire)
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

    /// <summary>Срабатывание ППО: баллон уходит, огонь гаснет.</summary>
    private void FireSuppression(Entity<DutyTankDamageComponent> ent, DutyTankModulesComponent modules)
    {
        modules.ExtinguisherCharges--;
        Dirty(ent, modules);

        _audio.PlayPvs(ent.Comp.ExtinguisherSound, ent);
        _modules.SetFire(ent, false, modules);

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

            if (_engineQuery.TryComp(uid, out var engine) && engine.TdaActive && now >= comp.NextTda)
            {
                comp.NextTda = now + TdaInterval;
                SpawnTdaSmoke(comp, xform);
            }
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
