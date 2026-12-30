// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared.CCVar;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Maps;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Общая система проверки защищённых зон и игровых границ для полевой артиллерии.
/// Автоматически задаёт зоны баз для карт SVOPMC и SVOPMCV2, а также учитывает
/// редактируемые маркеры <see cref="DutyArtilleryProtectedZoneComponent"/>.
/// </summary>
public sealed class DutyArtilleryZoneSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedRoofSystem _roof = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;

    // Симметричные периметры заборов SVOPMC (V1) из аудита карты (мировые координаты).
    private const float WestFenceMinX = -151.5f;
    private const float WestFenceMaxX = -107.5f;
    private const float WestFenceMinY = -33.5f;
    private const float WestFenceMaxY = 34.5f;

    private const float EastFenceMinX = 108.5f;
    private const float EastFenceMaxX = 152.5f;
    private const float EastFenceMinY = -33.5f;
    private const float EastFenceMaxY = 34.5f;

    public const float DefaultPlayableMinX = -156.5f;
    public const float DefaultPlayableMaxX = 157.5f;
    public const float DefaultPlayableMinY = -116.5f;
    public const float DefaultPlayableMaxY = 117.5f;

    // Фактические периметры баз SVOPMCV2 (grid pos 0,0, ambient #3E495CFF, граница ±317.5 x ±237.5).
    private const float V2WestBaseMinX = -277.5f;
    private const float V2WestBaseMaxX = -239.5f;
    private const float V2WestBaseMinY = -10.5f;
    private const float V2WestBaseMaxY = 12.5f;

    private const float V2EastBaseMinX = 239.5f;
    private const float V2EastBaseMaxX = 275.5f;
    private const float V2EastBaseMinY = -12.5f;
    private const float V2EastBaseMaxY = 11.5f;

    public const float V2PlayableMinX = -317.5f;
    public const float V2PlayableMaxX = 317.5f;
    public const float V2PlayableMinY = -237.5f;
    public const float V2PlayableMaxY = 237.5f;

    public bool IsArtilleryEnabled()
    {
        return _cfg.GetCVar(DutyCCVars.SvopmcArtilleryEnabled);
    }

    public static bool IsSvopmcMapName(string? mapName)
    {
        if (string.IsNullOrWhiteSpace(mapName))
            return false;

        return string.Equals(mapName, "SVOPMC", StringComparison.OrdinalIgnoreCase)
               || string.Equals(mapName, "SVOPMCV2", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Заполняет стандартные защищённые зоны и игровые границы для карт SVOPMC/SVOPMCV2,
    /// если на сущности карты ещё нет кастомных правил.
    /// </summary>
    public bool EnsureDefaultZones(EntityUid mapUid)
    {
        if (!Exists(mapUid))
            return false;

        if (!TryComp<MetaDataComponent>(mapUid, out var meta))
            return false;

        if (!IsSvopmcMapName(meta.EntityName))
            return false;

        var comp = EnsureComp<DutyArtilleryZoneComponent>(mapUid);
        if (comp.DefaultsInitialized)
            return false;

        var buffer = MathF.Max(0f, comp.DefaultBaseBuffer);
        var isV2 = string.Equals(meta.EntityName, "SVOPMCV2", StringComparison.OrdinalIgnoreCase);

        if (comp.Zones.Count == 0)
        {
            var westMinX = isV2 ? V2WestBaseMinX : WestFenceMinX;
            var westMinY = isV2 ? V2WestBaseMinY : WestFenceMinY;
            var westMaxX = isV2 ? V2WestBaseMaxX : WestFenceMaxX;
            var westMaxY = isV2 ? V2WestBaseMaxY : WestFenceMaxY;

            var eastMinX = isV2 ? V2EastBaseMinX : EastFenceMinX;
            var eastMinY = isV2 ? V2EastBaseMinY : EastFenceMinY;
            var eastMaxX = isV2 ? V2EastBaseMaxX : EastFenceMaxX;
            var eastMaxY = isV2 ? V2EastBaseMaxY : EastFenceMaxY;

            comp.Zones.Add(new DutyArtilleryZoneRule(
                "Молотоглавы (Запад)",
                "Молотоглавы",
                westMinX - buffer,
                westMinY - buffer,
                westMaxX + buffer,
                westMaxY + buffer,
                enabled: true,
                isCustom: false));

            comp.Zones.Add(new DutyArtilleryZoneRule(
                "Солнцепёк (Восток)",
                "Солнцепёк",
                eastMinX - buffer,
                eastMinY - buffer,
                eastMaxX + buffer,
                eastMaxY + buffer,
                enabled: true,
                isCustom: false));
        }

        comp.PlayableBounds ??= isV2
            ? new DutyArtilleryBounds(V2PlayableMinX, V2PlayableMinY, V2PlayableMaxX, V2PlayableMaxY)
            : new DutyArtilleryBounds(DefaultPlayableMinX, DefaultPlayableMinY, DefaultPlayableMaxX, DefaultPlayableMaxY);

        comp.DefaultsInitialized = true;
        Dirty(mapUid, comp);
        return true;
    }

    /// <summary>
    /// Возвращает все активные прямоугольные зоны на карте (включая маркеры).
    /// </summary>
    public List<DutyArtilleryZoneRule> GetAllZones(EntityUid mapUid)
    {
        var result = new List<DutyArtilleryZoneRule>();
        if (!Exists(mapUid))
            return result;

        if (TryComp<DutyArtilleryZoneComponent>(mapUid, out var mapZones))
        {
            foreach (var zone in mapZones.Zones)
            {
                result.Add(zone);
            }
        }

        var markerQuery = EntityQueryEnumerator<DutyArtilleryProtectedZoneComponent, TransformComponent>();
        while (markerQuery.MoveNext(out var uid, out var marker, out var xform))
        {
            if (xform.MapUid != mapUid)
                continue;

            var pos = _transform.GetWorldPosition(uid);
            var hx = marker.HalfExtents?.X ?? MathF.Max(0f, marker.Radius);
            var hy = marker.HalfExtents?.Y ?? MathF.Max(0f, marker.Radius);

            result.Add(new DutyArtilleryZoneRule(
                marker.ZoneName,
                marker.Faction,
                pos.X - hx,
                pos.Y - hy,
                pos.X + hx,
                pos.Y + hy,
                marker.Enabled,
                isCustom: true));
        }

        return result;
    }

    /// <summary>
    /// Проверяет, пересекает ли окружность (центр + буфер) любую активную защищённую зону карты.
    /// </summary>
    public bool IsPointInProtectedZone(EntityUid mapUid, Vector2 worldPos, float buffer, out string zoneName)
    {
        zoneName = string.Empty;
        if (!Exists(mapUid))
            return false;

        var r = MathF.Max(0f, buffer);

        if (TryComp<DutyArtilleryZoneComponent>(mapUid, out var mapZones))
        {
            foreach (var zone in mapZones.Zones)
            {
                if (!zone.Enabled)
                    continue;

                if (zone.IntersectsCircle(worldPos, r))
                {
                    zoneName = zone.Name;
                    return true;
                }
            }
        }

        var markerQuery = EntityQueryEnumerator<DutyArtilleryProtectedZoneComponent, TransformComponent>();
        while (markerQuery.MoveNext(out var uid, out var marker, out var xform))
        {
            if (!marker.Enabled || xform.MapUid != mapUid)
                continue;

            var pos = _transform.GetWorldPosition(uid);
            if (marker.HalfExtents is { } half)
            {
                var minX = pos.X - MathF.Abs(half.X);
                var maxX = pos.X + MathF.Abs(half.X);
                var minY = pos.Y - MathF.Abs(half.Y);
                var maxY = pos.Y + MathF.Abs(half.Y);
                var closestX = Math.Clamp(worldPos.X, minX, maxX);
                var closestY = Math.Clamp(worldPos.Y, minY, maxY);
                var dx = worldPos.X - closestX;
                var dy = worldPos.Y - closestY;
                if (dx * dx + dy * dy <= r * r)
                {
                    zoneName = marker.ZoneName;
                    return true;
                }
            }
            else
            {
                var totalRadius = MathF.Max(0f, marker.Radius) + r;
                if ((worldPos - pos).LengthSquared() <= totalRadius * totalRadius)
                {
                    zoneName = marker.ZoneName;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Безопасно проверяет, перекрыта ли точка крышей.
    /// Если у сетки нет RoofComponent или пустая битовая маска, возвращает false.
    /// </summary>
    public bool IsPositionRooved(MapCoordinates mapCoords)
    {
        if (mapCoords.MapId == MapId.Nullspace)
            return false;

        if (!_map.TryFindGridAt(mapCoords, out var gridUid, out var grid))
            return false;

        if (!TryComp<RoofComponent>(gridUid, out var roof))
            return false;

        var tileIdx = _map.CoordinatesToTile(gridUid, grid, _transform.ToCoordinates(gridUid, mapCoords));
        return _roof.IsRooved((gridUid, grid, roof), tileIdx);
    }

    /// <summary>
    /// Проверяет, что под точкой на сетке есть непустой тайл (не космос).
    /// </summary>
    public bool IsValidGroundTile(MapCoordinates mapCoords)
    {
        if (mapCoords.MapId == MapId.Nullspace)
            return false;

        if (!_map.TryFindGridAt(mapCoords, out var gridUid, out var grid))
            return false;

        var coords = _transform.ToCoordinates(gridUid, mapCoords);
        if (!_map.TryGetTileRef(gridUid, grid, coords, out var tileRef))
            return false;

        if (tileRef.Tile.IsEmpty)
            return false;

        var def = _tileDef[tileRef.Tile.TypeId];
        return def.ID != ContentTileDefinition.SpaceID;
    }

    /// <summary>
    /// Полная проверка допустимости удара артиллерии по заданным координатам.
    /// </summary>
    public DutyArtilleryValidationResult ValidateShot(
        EntityUid? mapUid,
        MapCoordinates shooterCoords,
        MapCoordinates targetCoords,
        float minRange,
        float maxRange,
        float safetyRadius,
        float maxDispersion)
    {
        var targetPos = targetCoords.Position;
        var finiteTarget = float.IsFinite(targetPos.X) && float.IsFinite(targetPos.Y);
        var finiteShooter = float.IsFinite(shooterCoords.Position.X) && float.IsFinite(shooterCoords.Position.Y);
        var distance = finiteTarget && finiteShooter ? (targetPos - shooterCoords.Position).Length() : 0f;

        if (!IsArtilleryEnabled())
        {
            return DutyArtilleryValidationResult.Fail(
                DutyArtilleryValidationError.Disabled,
                "duty-artillery-err-disabled",
                distance, minRange, maxRange, targetPos);
        }

        if (!finiteTarget || !finiteShooter || targetCoords.MapId == MapId.Nullspace || shooterCoords.MapId == MapId.Nullspace)
        {
            return DutyArtilleryValidationResult.Fail(
                DutyArtilleryValidationError.InvalidCoordinates,
                "duty-artillery-err-invalid-coords",
                distance, minRange, maxRange, targetPos);
        }

        if (targetCoords.MapId != shooterCoords.MapId)
        {
            return DutyArtilleryValidationResult.Fail(
                DutyArtilleryValidationError.DifferentMap,
                "duty-artillery-err-different-map",
                distance, minRange, maxRange, targetPos);
        }

        var isRooved = IsPositionRooved(targetCoords);

        if (mapUid is { } validMapUid && Exists(validMapUid))
        {
            if (TryComp<DutyArtilleryZoneComponent>(validMapUid, out var zoneComp) &&
                zoneComp.PlayableBounds is { } bounds &&
                !bounds.Contains(targetPos))
            {
                return DutyArtilleryValidationResult.Fail(
                    DutyArtilleryValidationError.OutOfBounds,
                    "duty-artillery-err-out-of-bounds",
                    distance, minRange, maxRange, targetPos, isRooved: isRooved);
            }
        }

        if (distance < minRange)
        {
            return DutyArtilleryValidationResult.Fail(
                DutyArtilleryValidationError.TooClose,
                "duty-artillery-err-too-close",
                distance, minRange, maxRange, targetPos, isRooved: isRooved);
        }

        if (distance > maxRange)
        {
            return DutyArtilleryValidationResult.Fail(
                DutyArtilleryValidationError.TooFar,
                "duty-artillery-err-too-far",
                distance, minRange, maxRange, targetPos, isRooved: isRooved);
        }

        if (!IsValidGroundTile(targetCoords))
        {
            return DutyArtilleryValidationResult.Fail(
                DutyArtilleryValidationError.InvalidTile,
                "duty-artillery-err-invalid-tile",
                distance, minRange, maxRange, targetPos, isRooved: isRooved);
        }

        if (mapUid is { } checkMapUid && Exists(checkMapUid))
        {
            var effectiveBuffer = MathF.Max(0f, safetyRadius) + MathF.Max(0f, maxDispersion);
            if (IsPointInProtectedZone(checkMapUid, targetPos, effectiveBuffer, out var zoneName))
            {
                return DutyArtilleryValidationResult.Fail(
                    DutyArtilleryValidationError.ProtectedZone,
                    "duty-artillery-err-protected-zone",
                    distance, minRange, maxRange, targetPos, zoneName, isRooved);
            }
        }

        return DutyArtilleryValidationResult.Ok(distance, minRange, maxRange, targetPos, isRooved);
    }

    public bool AddCustomZone(EntityUid mapUid, string name, float minX, float minY, float maxX, float maxY, string faction = "")
    {
        if (!Exists(mapUid))
            return false;

        if (!float.IsFinite(minX) || !float.IsFinite(minY) || !float.IsFinite(maxX) || !float.IsFinite(maxY))
            return false;

        var comp = EnsureComp<DutyArtilleryZoneComponent>(mapUid);
        comp.Zones.Add(new DutyArtilleryZoneRule(name, faction, minX, minY, maxX, maxY, enabled: true, isCustom: true));
        Dirty(mapUid, comp);
        return true;
    }

    public int ClearCustomZones(EntityUid mapUid)
    {
        var removed = 0;

        if (Exists(mapUid) && TryComp<DutyArtilleryZoneComponent>(mapUid, out var comp))
        {
            removed += comp.Zones.RemoveAll(z => z.IsCustom);
            if (removed > 0)
                Dirty(mapUid, comp);
        }

        return removed;
    }
}
