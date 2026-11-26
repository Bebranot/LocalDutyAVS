// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using Content.Shared._Duty.Tank;
using Content.Shared._RMC14.Stun;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking;
using Content.Shared.Projectiles;
using Content.Shared.Tag;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Vehicle;

// _Duty: в RMC здесь ксено-системы (укрепление, размеры).
// У нас ксеноморфов RMC нет — оставляем вызовы, но через пустые заглушки, чтобы не править логику столкновений.
public sealed partial class GridVehicleMoverSystem
{
    private readonly NoXenoFortify _fortify = new();
    private readonly NoXenoSize _size = new();

    [Dependency] private readonly TagSystem _dutyTag = default!;

    private static readonly ProtoId<TagPrototype> DutyAirlockTag = "Airlock";
    private static readonly ProtoId<TagPrototype> DutyWindowTag = "Window";

    [Dependency] private readonly IPrototypeManager _dutyProto = default!;

    /// <summary>
    /// Подстроки id, которые не ломаются никогда, независимо от настроек танка: служебные и магические стены
    /// (WallInvisible/WallForce/WallDebug) и мебель на стене. «Clock» сюда не входит — он задел бы ClockworkGrille.
    /// </summary>
    private static readonly string[] DutyAlwaysForbiddenIdParts = { "Invisible", "Force", "Debug", "Indestructible", "Closet", "Locker" };

    /// <summary>Решётки и каркасы — не WallComponent, опознаём по предку-прототипу.</summary>
    private static readonly string[] DutySmashableBaseIds = { "Grille", "GrilleBroken", "Girder" };

    /// <summary>
    /// Кэш «прототип — сносимая конструкция» без учёта настроек танка. Обход родителей и словаря компонентов
    /// дорог для пробы столкновения, которая идёт много раз за шаг.
    /// </summary>
    private readonly Dictionary<string, bool> _dutySmashableProtoCache = new();

    private readonly List<EntityUid> _dutyPruneBuffer = new();
    private TimeSpan _dutyNextMobCollisionPrune;
    private static readonly TimeSpan DutyMobCollisionPruneInterval = TimeSpan.FromSeconds(5);

    private void DutyInitialize()
    {
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(DutyOnPrototypesReloaded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(DutyOnRoundRestartCleanup);
    }

    private void DutyOnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            _dutySmashableProtoCache.Clear();
    }

    private void DutyOnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _lastMobCollision.Clear();
    }

    /// <summary>
    /// Кулдаун наезда пишется на каждого сбитого и раньше не удалялся никогда — словарь рос весь раунд.
    /// Запись нужна только пока идёт кулдаун, так что раз в несколько секунд выкидываем истёкшие и удалённых.
    /// </summary>
    private void DutyPruneMobCollisions()
    {
        if (_lastMobCollision.Count == 0)
            return;

        var now = _timing.CurTime;
        if (now < _dutyNextMobCollisionPrune)
            return;

        _dutyNextMobCollisionPrune = now + DutyMobCollisionPruneInterval;
        _dutyPruneBuffer.Clear();
        foreach (var (mob, last) in _lastMobCollision)
        {
            if (now >= last + MobCollisionCooldown || TerminatingOrDeleted(mob))
                _dutyPruneBuffer.Add(mob);
        }

        foreach (var mob in _dutyPruneBuffer)
        {
            _lastMobCollision.Remove(mob);
        }

        _dutyPruneBuffer.Clear();
    }

    /// <summary>
    /// Предохранитель сноса для танка (DutyTankSmasher). Если цель проходит проверку —
    /// навешиваем ей VehicleSmashable, дальше работает обычная логика сноса RMC.
    /// Только на сервере: проверка дешёвая, но добавлять сетевой компонент на клиенте нельзя.
    /// Клиент на один тик предскажет упор в стену — это допустимо.
    /// </summary>
    private void DutyTryMarkSmashable(EntityUid vehicle, EntityUid target)
    {
        if (_net.IsClient || HasComp<VehicleSmashableComponent>(target))
            return;

        if (!TryComp(vehicle, out DutyTankSmasherComponent? smasher))
            return;

        if (!DutyIsSmashableStructure(target, smasher))
            return;

        if (DutyNearSpace(target))
            return;

        var smashable = EnsureComp<VehicleSmashableComponent>(target);
        smashable.DeleteOnHit = true;
        smashable.DamageOnHit = smasher.DamageOnHit;
        smashable.SlowdownMultiplier = smasher.SlowdownMultiplier;
        smashable.SlowdownDuration = smasher.SlowdownDuration;
        // Поля заполнены после EnsureComp — без Dirty клиент получил бы значения по умолчанию.
        Dirty(target, smashable);
    }

    private bool DutyIsSmashableStructure(EntityUid target, DutyTankSmasherComponent smasher)
    {
        var proto = MetaData(target).EntityPrototype;
        if (proto == null)
            return false;

        var protoId = proto.ID;
        foreach (var part in smasher.ForbiddenIdParts)
        {
            if (protoId.Contains(part, StringComparison.Ordinal))
                return false;
        }

        if (!_dutySmashableProtoCache.TryGetValue(protoId, out var structure))
        {
            structure = DutyIsSmashableStructureProto(proto);
            _dutySmashableProtoCache[protoId] = structure;
        }

        if (structure)
            return true;

        foreach (var part in DutyAlwaysForbiddenIdParts)
        {
            if (protoId.Contains(part, StringComparison.Ordinal))
                return false;
        }

        if (HasComp<DoorComponent>(target) && _dutyTag.HasTag(target, DutyAirlockTag))
            return true;

        return _dutyTag.HasTag(target, DutyWindowTag);
    }

    /// <summary>
    /// Стена, решётка или каркас, которые можно разрушить. Раньше хватало префикса id «Wall/Grille/Girder»,
    /// и танк сносил WallInvisible, WallForce, WallDebug и прочее с похожим именем.
    /// Теперь нужен WallComponent (его дают BaseStructureWall и потомки) либо предок Grille/Girder,
    /// и обязательно Destructible: что не ломается само, не ломает и танк. Destructible — серверный компонент,
    /// поэтому проверяем по прототипу; вызывается только на сервере (см. DutyTryMarkSmashable).
    /// </summary>
    private bool DutyIsSmashableStructureProto(EntityPrototype proto)
    {
        foreach (var part in DutyAlwaysForbiddenIdParts)
        {
            if (proto.ID.Contains(part, StringComparison.Ordinal))
                return false;
        }

        if (!proto.Components.ContainsKey("Destructible"))
            return false;

        if (proto.Components.ContainsKey("Wall"))
            return true;

        // EnumerateAllParents, а не EnumerateParents: тот обрывается на абстрактном родителе.
        foreach (var (parentId, _) in _dutyProto.EnumerateAllParents<EntityPrototype>(proto.ID, includeSelf: true))
        {
            if (Array.IndexOf(DutySmashableBaseIds, parentId) >= 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Есть ли космос (пустой тайл) в квадрате 3×3 вокруг цели. Сущность вне грида считаем «у космоса».
    /// </summary>
    private bool DutyNearSpace(EntityUid target)
    {
        var xform = Transform(target);
        if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return true;

        var center = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                var indices = new Vector2i(center.X + dx, center.Y + dy);
                if (!_map.TryGetTileRef(gridUid, grid, indices, out var tile) || tile.Tile.IsEmpty)
                    return true;
            }
        }

        return false;
    }

    [Dependency] private readonly VehicleTopologySystem _dutyTopology = default!;

    private bool DutyIsOwnProjectile(EntityUid vehicle, EntityUid other)
    {
        if (!TryComp(other, out ProjectileComponent? projectile))
            return false;

        if (projectile.Weapon is not { } weapon)
            return false;

        if (weapon == vehicle)
            return true;

        return _dutyTopology.TryGetVehicle(weapon, out var weaponVehicle) && weaponVehicle == vehicle;
    }

    private sealed class NoXenoFortify
    {
        public bool IsFortified(EntityUid xeno) => false;

        public void TryRelocateFortified<T>(EntityUid xeno, T target)
        {
        }
    }

    private sealed class NoXenoSize
    {
        public bool TryGetSize(EntityUid uid, out RMCSizes size)
        {
            size = RMCSizes.Humanoid;
            return false;
        }
    }
}
