// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Duty.Artillery;

/// <summary>
/// Описывает прямоугольную защищённую зону артиллерии в мировых координатах.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class DutyArtilleryZoneRule
{
    [DataField]
    public string Name = string.Empty;

    [DataField]
    public string Faction = string.Empty;

    [DataField]
    public float MinX;

    [DataField]
    public float MinY;

    [DataField]
    public float MaxX;

    [DataField]
    public float MaxY;

    [DataField]
    public bool Enabled = true;

    [DataField]
    public bool IsCustom;

    public DutyArtilleryZoneRule()
    {
    }

    public DutyArtilleryZoneRule(string name, string faction, float minX, float minY, float maxX, float maxY, bool enabled = true, bool isCustom = false)
    {
        Name = name;
        Faction = faction;
        MinX = MathF.Min(minX, maxX);
        MinY = MathF.Min(minY, maxY);
        MaxX = MathF.Max(minX, maxX);
        MaxY = MathF.Max(minY, maxY);
        Enabled = enabled;
        IsCustom = isCustom;
    }

    /// <summary>
    /// Проверяет, пересекает ли окружность (центр + радиус) данный прямоугольник.
    /// </summary>
    public bool IntersectsCircle(Vector2 center, float radius)
    {
        if (!Enabled)
            return false;

        var r = MathF.Max(0f, radius);
        var minX = MathF.Min(MinX, MaxX);
        var maxX = MathF.Max(MinX, MaxX);
        var minY = MathF.Min(MinY, MaxY);
        var maxY = MathF.Max(MinY, MaxY);

        var closestX = Math.Clamp(center.X, minX, maxX);
        var closestY = Math.Clamp(center.Y, minY, maxY);

        var dx = center.X - closestX;
        var dy = center.Y - closestY;
        return dx * dx + dy * dy <= r * r;
    }
}

/// <summary>
/// Игровые границы карты, за пределами которых удары артиллерии запрещены.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class DutyArtilleryBounds
{
    [DataField]
    public float MinX;

    [DataField]
    public float MinY;

    [DataField]
    public float MaxX;

    [DataField]
    public float MaxY;

    public DutyArtilleryBounds()
    {
    }

    public DutyArtilleryBounds(float minX, float minY, float maxX, float maxY)
    {
        MinX = MathF.Min(minX, maxX);
        MinY = MathF.Min(minY, maxY);
        MaxX = MathF.Max(minX, maxX);
        MaxY = MathF.Max(minY, maxY);
    }

    public bool Contains(Vector2 point)
    {
        var minX = MathF.Min(MinX, MaxX);
        var maxX = MathF.Max(MinX, MaxX);
        var minY = MathF.Min(MinY, MaxY);
        var maxY = MathF.Max(MinY, MaxY);

        return point.X >= minX && point.X <= maxX && point.Y >= minY && point.Y <= maxY;
    }
}

/// <summary>
/// Компонент на сущности карты, хранящий защищённые зоны и игровые границы артиллерии.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyArtilleryZoneComponent : Component
{
    [DataField, AutoNetworkedField]
    public List<DutyArtilleryZoneRule> Zones = new();

    [DataField, AutoNetworkedField]
    public DutyArtilleryBounds? PlayableBounds;

    /// <summary>
    /// Буфер безопасности вокруг заборов стандартных баз SVOPMC/SVOPMCV2.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float DefaultBaseBuffer = 16f;

    [DataField, AutoNetworkedField]
    public bool DefaultsInitialized;
}

/// <summary>
/// Редактируемый маркер защищённой зоны для мапперов и организаторов.
/// Если задан HalfExtents, используется прямоугольник; иначе окружность радиуса Radius.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DutyArtilleryProtectedZoneComponent : Component
{
    [DataField, AutoNetworkedField]
    public string ZoneName = "Защищённая зона";

    [DataField, AutoNetworkedField]
    public string Faction = string.Empty;

    [DataField, AutoNetworkedField]
    public float Radius = 12f;

    [DataField, AutoNetworkedField]
    public Vector2? HalfExtents;

    [DataField, AutoNetworkedField]
    public bool Enabled = true;
}

/// <summary>
/// Результат проверки координат выстрела артиллерии.
/// Используется как в UI расчёта, так и в серверной валидации перед пуском.
/// </summary>
[Serializable, NetSerializable]
public sealed class DutyArtilleryValidationResult
{
    public bool Allowed;
    public DutyArtilleryValidationError Error;
    public string ErrorKey = string.Empty;
    public string ZoneName = string.Empty;
    public float Distance;
    public float MinRange;
    public float MaxRange;
    public float EffectiveTargetX;
    public float EffectiveTargetY;
    public bool IsRooved;

    public static DutyArtilleryValidationResult Ok(float distance, float minRange, float maxRange, Vector2 target, bool isRooved)
    {
        return new DutyArtilleryValidationResult
        {
            Allowed = true,
            Error = DutyArtilleryValidationError.None,
            ErrorKey = string.Empty,
            Distance = distance,
            MinRange = minRange,
            MaxRange = maxRange,
            EffectiveTargetX = target.X,
            EffectiveTargetY = target.Y,
            IsRooved = isRooved,
        };
    }

    public static DutyArtilleryValidationResult Fail(
        DutyArtilleryValidationError error,
        string errorKey,
        float distance,
        float minRange,
        float maxRange,
        Vector2 target,
        string zoneName = "",
        bool isRooved = false)
    {
        return new DutyArtilleryValidationResult
        {
            Allowed = false,
            Error = error,
            ErrorKey = errorKey,
            ZoneName = zoneName,
            Distance = distance,
            MinRange = minRange,
            MaxRange = maxRange,
            EffectiveTargetX = target.X,
            EffectiveTargetY = target.Y,
            IsRooved = isRooved,
        };
    }
}
