// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Numerics;
using Content.Server.Light.Components;
using Content.Server.Light.EntitySystems;
using Content.Shared._Duty.Artillery;
using Content.Shared.CCVar;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using Robust.UnitTesting.Server;

namespace Content.Tests._Duty.Artillery;

[TestFixture]
[TestOf(typeof(DutyArtilleryZoneSystem))]
[TestOf(typeof(DutyArtilleryZoneRule))]
[TestOf(typeof(DutyArtilleryBounds))]
public sealed class DutyArtilleryZoneTests
{
    private const float MinRange = 20f;
    private const float MaxRange = 160f;

    private const float FragSafetyRadius = 12f;
    private const float HeSafetyRadius = 10f;
    private const float SmokeSafetyRadius = 6f;
    private const float FlareSafetyRadius = 4f;

    private ISimulation _sim = default!;
    private IEntityManager _entMan = default!;
    private IConfigurationManager _cfg = default!;
    private SharedMapSystem _map = default!;
    private SharedTransformSystem _transform = default!;
    private MetaDataSystem _meta = default!;
    private DutyArtilleryZoneSystem _zones = default!;

    private EntityUid _mapUid;
    private MapId _mapId;
    private EntityUid _gridUid;
    private Tile _groundTile;

    [SetUp]
    public void SetUp()
    {
        _sim = RobustServerSimulation.NewSimulation()
            .RegisterComponents(factory =>
            {
                factory.RegisterClass<DutyArtilleryZoneComponent>();
                factory.RegisterClass<DutyArtilleryProtectedZoneComponent>();
                factory.RegisterClass<RoofComponent>();
                factory.RegisterClass<IsRoofComponent>();
                factory.RegisterClass<SetRoofComponent>();
            })
            .RegisterEntitySystems(sys =>
            {
                sys.LoadExtraSystemType<RoofSystem>();
                sys.LoadExtraSystemType<DutyArtilleryZoneSystem>();
            })
            .ChangeCVar(cfg =>
            {
                if (!cfg.IsCVarRegistered(DutyCCVars.SvopmcArtilleryEnabled.Name))
                    cfg.RegisterCVar(DutyCCVars.SvopmcArtilleryEnabled.Name, DutyCCVars.SvopmcArtilleryEnabled.DefaultValue, CVar.NONE);
            })
            .InitializeInstance();

        _entMan = _sim.Resolve<IEntityManager>();
        _cfg = _sim.Resolve<IConfigurationManager>();
        _map = _entMan.System<SharedMapSystem>();
        _transform = _entMan.System<SharedTransformSystem>();
        _meta = _entMan.System<MetaDataSystem>();
        _zones = _entMan.System<DutyArtilleryZoneSystem>();

        var tileDefMan = _sim.Resolve<ITileDefinitionManager>();
        tileDefMan.Register(new TestTileDefinition(ContentTileDefinition.SpaceID));
        var groundDef = new TestTileDefinition("DutyTestGround");
        tileDefMan.Register(groundDef);
        tileDefMan.Initialize();

        _groundTile = new Tile(groundDef.TileId);

        (_mapUid, _mapId) = _sim.CreateMap();
        _meta.SetEntityName(_mapUid, "SVOPMC");

        var gridEnt = _map.CreateGridEntity(_mapId);
        _gridUid = gridEnt.Owner;
        _transform.SetWorldPosition(_gridUid, Vector2.Zero);

        // Заполняем игровой полигон и окрестности твёрдым тайлом, чтобы проверка IsValidGroundTile проходила.
        var tiles = new List<(Vector2i, Tile)>();
        for (var x = -170; x <= 170; x++)
        {
            for (var y = -125; y <= 125; y++)
            {
                tiles.Add((new Vector2i(x, y), _groundTile));
            }
        }

        _map.SetTiles(_gridUid, gridEnt.Comp, tiles);
    }

    [TestCase("SVOPMC", true)]
    [TestCase("SVOPMCV2", true)]
    [TestCase("svopmc", true)]
    [TestCase("SvopmcV2", true)]
    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase(null, false)]
    [TestCase("Box", false)]
    public void IsSvopmcMapName_MatchesExpectedMaps(string? mapName, bool expected)
    {
        Assert.That(DutyArtilleryZoneSystem.IsSvopmcMapName(mapName), Is.EqualTo(expected));
    }

    [TestCase("SVOPMC", -167.5f, -91.5f, -49.5f, 50.5f, 92.5f, 168.5f, -49.5f, 50.5f, -156.5f, 157.5f, -116.5f, 117.5f)]
    [TestCase("SVOPMCV2", -293.5f, -223.5f, -26.5f, 28.5f, 223.5f, 291.5f, -28.5f, 27.5f, -317.5f, 317.5f, -237.5f, 237.5f)]
    public void EnsureDefaultZones_InitializesExpectedBaseGeometry(
        string mapName,
        float wMinX,
        float wMaxX,
        float wMinY,
        float wMaxY,
        float eMinX,
        float eMaxX,
        float eMinY,
        float eMaxY,
        float bMinX,
        float bMaxX,
        float bMinY,
        float bMaxY)
    {
        var (mapUid, _) = _sim.CreateMap();
        _meta.SetEntityName(mapUid, mapName);

        var initialized = _zones.EnsureDefaultZones(mapUid);
        Assert.That(initialized, Is.True);

        // Повторный вызов идемпотентен и ничего не пересоздаёт.
        Assert.That(_zones.EnsureDefaultZones(mapUid), Is.False);

        var comp = _entMan.GetComponent<DutyArtilleryZoneComponent>(mapUid);
        Assert.That(comp.DefaultsInitialized, Is.True);
        Assert.That(comp.Zones, Has.Count.EqualTo(2));

        var west = comp.Zones[0];
        Assert.That(west.Name, Is.EqualTo("Молотоглавы (Запад)"));
        Assert.That(west.Faction, Is.EqualTo("Молотоглавы"));
        Assert.That(west.MinX, Is.EqualTo(wMinX));
        Assert.That(west.MaxX, Is.EqualTo(wMaxX));
        Assert.That(west.MinY, Is.EqualTo(wMinY));
        Assert.That(west.MaxY, Is.EqualTo(wMaxY));
        Assert.That(west.Enabled, Is.True);
        Assert.That(west.IsCustom, Is.False);

        var east = comp.Zones[1];
        Assert.That(east.Name, Is.EqualTo("Солнцепёк (Восток)"));
        Assert.That(east.Faction, Is.EqualTo("Солнцепёк"));
        Assert.That(east.MinX, Is.EqualTo(eMinX));
        Assert.That(east.MaxX, Is.EqualTo(eMaxX));
        Assert.That(east.MinY, Is.EqualTo(eMinY));
        Assert.That(east.MaxY, Is.EqualTo(eMaxY));
        Assert.That(east.Enabled, Is.True);
        Assert.That(east.IsCustom, Is.False);

        Assert.That(comp.PlayableBounds, Is.Not.Null);
        Assert.That(comp.PlayableBounds!.MinX, Is.EqualTo(bMinX));
        Assert.That(comp.PlayableBounds.MaxX, Is.EqualTo(bMaxX));
        Assert.That(comp.PlayableBounds.MinY, Is.EqualTo(bMinY));
        Assert.That(comp.PlayableBounds.MaxY, Is.EqualTo(bMaxY));
    }

    [Test]
    public void EnsureDefaultZones_NonSvopmcMap_DoesNotInitialize()
    {
        var (otherMapUid, _) = _sim.CreateMap();
        _meta.SetEntityName(otherMapUid, "Box");

        Assert.That(_zones.EnsureDefaultZones(otherMapUid), Is.False);
        Assert.That(_entMan.HasComponent<DutyArtilleryZoneComponent>(otherMapUid), Is.False);
    }

    [Test]
    public void ValidateShot_InsideEitherCamp_IsRejectedAsProtectedZone()
    {
        _zones.EnsureDefaultZones(_mapUid);

        var westResult = _zones.ValidateShot(
            _mapUid,
            Coords(-70f, 0f),
            Coords(-129.5f, 0f),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            maxDispersion: 1f);

        Assert.That(westResult.Allowed, Is.False);
        Assert.That(westResult.Error, Is.EqualTo(DutyArtilleryValidationError.ProtectedZone));
        Assert.That(westResult.ZoneName, Is.EqualTo("Молотоглавы (Запад)"));

        var eastResult = _zones.ValidateShot(
            _mapUid,
            Coords(70f, 0f),
            Coords(130.5f, 0f),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            maxDispersion: 1f);

        Assert.That(eastResult.Allowed, Is.False);
        Assert.That(eastResult.Error, Is.EqualTo(DutyArtilleryValidationError.ProtectedZone));
        Assert.That(eastResult.ZoneName, Is.EqualTo("Солнцепёк (Восток)"));
    }

    // Граница западной зоны: maxX = -91.5. При maxDispersion = 1 эффективный буфер: Frag=13, HE=11, Smoke=7, Flare=5.
    [TestCase(-80f, FragSafetyRadius, 1f, false)]  // dist 11.5 <= 13 -> блок
    [TestCase(-80f, HeSafetyRadius, 1f, true)]     // dist 11.5 > 11  -> разрешено
    [TestCase(-80f, SmokeSafetyRadius, 1f, true)]  // dist 11.5 > 7   -> разрешено
    [TestCase(-80f, FlareSafetyRadius, 1f, true)]  // dist 11.5 > 5   -> разрешено
    [TestCase(-84f, FragSafetyRadius, 1f, false)]  // dist 7.5 <= 13  -> блок
    [TestCase(-84f, HeSafetyRadius, 1f, false)]    // dist 7.5 <= 11  -> блок
    [TestCase(-84f, SmokeSafetyRadius, 1f, true)]  // dist 7.5 > 7    -> разрешено
    [TestCase(-84f, FlareSafetyRadius, 1f, true)]  // dist 7.5 > 5    -> разрешено
    [TestCase(-86f, SmokeSafetyRadius, 1f, false)] // dist 5.5 <= 7   -> блок
    [TestCase(-86f, FlareSafetyRadius, 1f, true)]  // dist 5.5 > 5    -> разрешено
    [TestCase(-87f, FlareSafetyRadius, 1f, false)] // dist 4.5 <= 5   -> блок
    public void ValidateShot_BoundaryWithSafetyRadiusAndDispersion_DependsOnShellType(
        float targetX,
        float safetyRadius,
        float maxDispersion,
        bool expectedAllowed)
    {
        _zones.EnsureDefaultZones(_mapUid);

        var result = _zones.ValidateShot(
            _mapUid,
            Coords(-40f, 0f),
            Coords(targetX, 0f),
            MinRange,
            MaxRange,
            safetyRadius,
            maxDispersion);

        Assert.That(result.Allowed, Is.EqualTo(expectedAllowed));
        Assert.That(
            result.Error,
            Is.EqualTo(expectedAllowed ? DutyArtilleryValidationError.None : DutyArtilleryValidationError.ProtectedZone));
    }

    [Test]
    public void ValidateShot_DispersionCrossingZoneBorder_RejectsShot()
    {
        _zones.EnsureDefaultZones(_mapUid);

        // Точка на расстоянии 10.5 от западной границы (-91.5): при HE=10 без разброса разрешена, с разбросом 1 — запрещена.
        var noDispersion = _zones.ValidateShot(
            _mapUid,
            Coords(-40f, 0f),
            Coords(-81f, 0f),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            maxDispersion: 0f);

        var withDispersion = _zones.ValidateShot(
            _mapUid,
            Coords(-40f, 0f),
            Coords(-81f, 0f),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            maxDispersion: 1f);

        Assert.That(noDispersion.Allowed, Is.True);
        Assert.That(withDispersion.Allowed, Is.False);
        Assert.That(withDispersion.Error, Is.EqualTo(DutyArtilleryValidationError.ProtectedZone));
    }

    [TestCase("Липовка", -30f, -28f, -60f, -28f)]
    [TestCase("Заречный", 28f, -28f, 58f, -28f)]
    [TestCase("Первый контакт", 0f, -20f, 0f, -52f)]
    [TestCase("Березовка", 0f, 0f, 0f, 32f)]
    public void ValidateShot_PlayableCombatZones_AreAllowed(
        string landmark,
        float shooterX,
        float shooterY,
        float targetX,
        float targetY)
    {
        _zones.EnsureDefaultZones(_mapUid);

        var result = _zones.ValidateShot(
            _mapUid,
            Coords(shooterX, shooterY),
            Coords(targetX, targetY),
            MinRange,
            MaxRange,
            FragSafetyRadius,
            maxDispersion: 1f);

        Assert.That(result.Allowed, Is.True, $"Ожидалось, что район '{landmark}' разрешён.");
        Assert.That(result.Error, Is.EqualTo(DutyArtilleryValidationError.None));
    }

    [Test]
    public void ValidateShot_RangeBoundariesAndRelocation_UpdateResultDynamically()
    {
        _zones.EnsureDefaultZones(_mapUid);

        var target = Coords(0f, 32f);

        var tooClose = _zones.ValidateShot(_mapUid, Coords(0f, 12.5f), target, MinRange, MaxRange, HeSafetyRadius, 0f);
        Assert.That(tooClose.Allowed, Is.False);
        Assert.That(tooClose.Error, Is.EqualTo(DutyArtilleryValidationError.TooClose));

        var exactMin = _zones.ValidateShot(_mapUid, Coords(0f, 12f), target, MinRange, MaxRange, HeSafetyRadius, 0f);
        Assert.That(exactMin.Allowed, Is.True);

        var relocatedInRange = _zones.ValidateShot(_mapUid, Coords(0f, 0f), target, MinRange, MaxRange, HeSafetyRadius, 0f);
        Assert.That(relocatedInRange.Allowed, Is.True);

        var exactMax = _zones.ValidateShot(_mapUid, Coords(0f, -128f), target, MinRange, MaxRange, HeSafetyRadius, 0f);
        Assert.That(exactMax.Allowed, Is.True);

        var tooFar = _zones.ValidateShot(_mapUid, Coords(0f, -128.5f), target, MinRange, MaxRange, HeSafetyRadius, 0f);
        Assert.That(tooFar.Allowed, Is.False);
        Assert.That(tooFar.Error, Is.EqualTo(DutyArtilleryValidationError.TooFar));
    }

    [TestCase(0f, 120f)]
    [TestCase(0f, -120f)]
    [TestCase(-160f, 0f)]
    [TestCase(160f, 0f)]
    public void ValidateShot_OutsidePlayableBounds_ReturnsOutOfBounds(float targetX, float targetY)
    {
        _zones.EnsureDefaultZones(_mapUid);

        var result = _zones.ValidateShot(
            _mapUid,
            Coords(targetX > 0 ? 100f : targetX < 0 ? -100f : 0f, targetY > 0 ? 60f : targetY < 0 ? -60f : 0f),
            Coords(targetX, targetY),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            maxDispersion: 0f);

        Assert.That(result.Allowed, Is.False);
        Assert.That(result.Error, Is.EqualTo(DutyArtilleryValidationError.OutOfBounds));
    }

    [Test]
    public void ValidateShot_NonFiniteOrNullspaceCoordinates_ReturnInvalidCoordinates()
    {
        _zones.EnsureDefaultZones(_mapUid);

        var shooter = Coords(0f, 0f);
        var invalidTargets = new[]
        {
            new MapCoordinates(float.NaN, 32f, _mapId),
            new MapCoordinates(0f, float.PositiveInfinity, _mapId),
            new MapCoordinates(float.NegativeInfinity, 32f, _mapId),
            new MapCoordinates(0f, 32f, MapId.Nullspace),
        };

        foreach (var target in invalidTargets)
        {
            var res = _zones.ValidateShot(_mapUid, shooter, target, MinRange, MaxRange, HeSafetyRadius, 0f);
            Assert.That(res.Allowed, Is.False);
            Assert.That(res.Error, Is.EqualTo(DutyArtilleryValidationError.InvalidCoordinates));
        }

        var invalidShooterRes = _zones.ValidateShot(
            _mapUid,
            new MapCoordinates(float.NaN, 0f, _mapId),
            Coords(0f, 32f),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            0f);

        Assert.That(invalidShooterRes.Allowed, Is.False);
        Assert.That(invalidShooterRes.Error, Is.EqualTo(DutyArtilleryValidationError.InvalidCoordinates));
    }

    [Test]
    public void ValidateShot_DifferentMap_ReturnsDifferentMap()
    {
        _zones.EnsureDefaultZones(_mapUid);
        var (_, otherMapId) = _sim.CreateMap();

        var result = _zones.ValidateShot(
            _mapUid,
            Coords(0f, 0f),
            new MapCoordinates(0f, 32f, otherMapId),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            0f);

        Assert.That(result.Allowed, Is.False);
        Assert.That(result.Error, Is.EqualTo(DutyArtilleryValidationError.DifferentMap));
    }

    [Test]
    public void ValidateShot_WhenArtilleryDisabled_ReturnsDisabled()
    {
        _zones.EnsureDefaultZones(_mapUid);
        _cfg.SetCVar(DutyCCVars.SvopmcArtilleryEnabled, false);

        var result = _zones.ValidateShot(
            _mapUid,
            Coords(0f, 0f),
            Coords(0f, 32f),
            MinRange,
            MaxRange,
            HeSafetyRadius,
            0f);

        Assert.That(result.Allowed, Is.False);
        Assert.That(result.Error, Is.EqualTo(DutyArtilleryValidationError.Disabled));
    }

    [Test]
    public void CustomZoneRule_AddClearAndDisabledBehavior()
    {
        _zones.EnsureDefaultZones(_mapUid);

        // Неконечные границы отклоняются.
        Assert.That(_zones.AddCustomZone(_mapUid, "BadZone", float.NaN, 0f, 10f, 10f), Is.False);

        // Добавляем кастомную зону вокруг (0, 32).
        Assert.That(_zones.AddCustomZone(_mapUid, "Полевой штаб", -10f, 22f, 10f, 42f, "Нейтралы"), Is.True);

        var blocked = _zones.ValidateShot(_mapUid, Coords(0f, 0f), Coords(0f, 32f), MinRange, MaxRange, 0f, 0f);
        Assert.That(blocked.Allowed, Is.False);
        Assert.That(blocked.Error, Is.EqualTo(DutyArtilleryValidationError.ProtectedZone));
        Assert.That(blocked.ZoneName, Is.EqualTo("Полевой штаб"));

        // Отключение кастомного правила снимает блокировку.
        var comp = _entMan.GetComponent<DutyArtilleryZoneComponent>(_mapUid);
        var customRule = comp.Zones.Find(z => z.IsCustom)!;
        customRule.Enabled = false;

        var allowedWhileDisabled = _zones.ValidateShot(_mapUid, Coords(0f, 0f), Coords(0f, 32f), MinRange, MaxRange, 0f, 0f);
        Assert.That(allowedWhileDisabled.Allowed, Is.True);

        // ClearCustomZones удаляет только кастомные зоны, оставляя обе стандартные базы.
        var removed = _zones.ClearCustomZones(_mapUid);
        Assert.That(removed, Is.EqualTo(1));
        Assert.That(comp.Zones, Has.Count.EqualTo(2));
        Assert.That(comp.Zones.TrueForAll(z => !z.IsCustom), Is.True);
    }

    [Test]
    public void ProtectedZoneMarkers_CircleAndRectangleOverlapChecks()
    {
        var (otherMapUid, otherMapId) = _sim.CreateMap();

        // Круглый маркер в (0, 32) радиусом 10.
        var circleMarker = _entMan.SpawnEntity(null, new MapCoordinates(0f, 32f, _mapId));
        var circleComp = _entMan.AddComponent<DutyArtilleryProtectedZoneComponent>(circleMarker);
        circleComp.ZoneName = "Медпункт";
        circleComp.Radius = 10f;
        circleComp.HalfExtents = null;
        circleComp.Enabled = true;

        // Прямоугольный маркер в (40, -30) с halfExtents (8, 5) => X [32, 48], Y [-35, -25].
        var rectMarker = _entMan.SpawnEntity(null, new MapCoordinates(40f, -30f, _mapId));
        var rectComp = _entMan.AddComponent<DutyArtilleryProtectedZoneComponent>(rectMarker);
        rectComp.ZoneName = "Склад БК";
        rectComp.HalfExtents = new Vector2(8f, 5f);
        rectComp.Enabled = true;

        // Маркер на другой карте не должен влиять на текущую.
        var foreignMarker = _entMan.SpawnEntity(null, new MapCoordinates(0f, -52f, otherMapId));
        var foreignComp = _entMan.AddComponent<DutyArtilleryProtectedZoneComponent>(foreignMarker);
        foreignComp.ZoneName = "Чужая карта";
        foreignComp.Radius = 50f;
        foreignComp.Enabled = true;

        // Проверки круглого маркера.
        Assert.That(_zones.IsPointInProtectedZone(_mapUid, new Vector2(12f, 32f), buffer: 3f, out var hitZone), Is.True);
        Assert.That(hitZone, Is.EqualTo("Медпункт"));
        Assert.That(_zones.IsPointInProtectedZone(_mapUid, new Vector2(14f, 32f), buffer: 3f, out _), Is.False);

        // Проверки прямоугольного маркера (включая угол с буфером).
        Assert.That(_zones.IsPointInProtectedZone(_mapUid, new Vector2(50f, -23f), buffer: 3f, out hitZone), Is.True);
        Assert.That(hitZone, Is.EqualTo("Склад БК"));
        Assert.That(_zones.IsPointInProtectedZone(_mapUid, new Vector2(51f, -22f), buffer: 3f, out _), Is.False);

        // Маркер на другой карте игнорируется.
        Assert.That(_zones.IsPointInProtectedZone(_mapUid, new Vector2(0f, -52f), buffer: 0f, out _), Is.False);
        Assert.That(_zones.IsPointInProtectedZone(otherMapUid, new Vector2(0f, -52f), buffer: 0f, out hitZone), Is.True);
        Assert.That(hitZone, Is.EqualTo("Чужая карта"));

        // Отключение маркера исключает его из проверки.
        circleComp.Enabled = false;
        Assert.That(_zones.IsPointInProtectedZone(_mapUid, new Vector2(0f, 32f), buffer: 0f, out _), Is.False);
    }

    [Test]
    public void GeometryHelpers_ZoneRuleAndBounds_HandleReversedEdgesAndTangency()
    {
        var rule = new DutyArtilleryZoneRule("Test", "", 10f, 20f, -10f, -20f, enabled: true);
        Assert.That(rule.MinX, Is.EqualTo(-10f));
        Assert.That(rule.MaxX, Is.EqualTo(10f));
        Assert.That(rule.MinY, Is.EqualTo(-20f));
        Assert.That(rule.MaxY, Is.EqualTo(20f));

        // Касание границы с радиусом 5 (расстояние = 5).
        Assert.That(rule.IntersectsCircle(new Vector2(15f, 0f), 5f), Is.True);
        Assert.That(rule.IntersectsCircle(new Vector2(15.1f, 0f), 5f), Is.False);

        // Угол (10, 20): расстояние до (13, 24) ровно 5.
        Assert.That(rule.IntersectsCircle(new Vector2(13f, 24f), 5f), Is.True);
        Assert.That(rule.IntersectsCircle(new Vector2(13f, 24.1f), 5f), Is.False);

        rule.Enabled = false;
        Assert.That(rule.IntersectsCircle(Vector2.Zero, 100f), Is.False);

        var bounds = new DutyArtilleryBounds(50f, 40f, -50f, -40f);
        Assert.That(bounds.Contains(Vector2.Zero), Is.True);
        Assert.That(bounds.Contains(new Vector2(50f, -40f)), Is.True);
        Assert.That(bounds.Contains(new Vector2(50.1f, 0f)), Is.False);
    }

    private MapCoordinates Coords(float x, float y)
    {
        return new MapCoordinates(x, y, _mapId);
    }

    private sealed class TestTileDefinition : ITileDefinition
    {
        public string ID { get; }
        public ushort TileId { get; private set; }
        public string Name => ID;
        public ResPath? Sprite => null;
        public Dictionary<Direction, ResPath> EdgeSprites { get; } = new();
        public int EdgeSpritePriority => 0;
        public float Friction => 0.2f;
        public byte Variants => 1;

        public TestTileDefinition(string id)
        {
            ID = id;
        }

        public void AssignTileId(ushort id)
        {
            TileId = id;
        }
    }
}
