// SPDX-FileCopyrightText: 2026 LocalDuty
//
// SPDX-License-Identifier: MIT

using System.Globalization;
using Content.Server.Administration;
using Content.Shared._Duty.Artillery;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.Map.Components;

namespace Content.Server._Duty.Artillery;

[AdminCommand(AdminFlags.Admin)]
public sealed class SvoArtilleryStatusCommand : IConsoleCommand
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEntityManager _ent = default!;

    public string Command => "svo_artillery_status";
    public string Description => "Показывает состояние артиллерии СВО, защищённые зоны и активные снаряды в полёте.";
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var enabled = _cfg.GetCVar(DutyCCVars.SvopmcArtilleryEnabled);
        var zonesSys = _ent.System<DutyArtilleryZoneSystem>();

        var activeShells = 0;
        var shellQuery = _ent.EntityQueryEnumerator<DutyActiveMortarShellComponent>();
        while (shellQuery.MoveNext(out _, out var active))
        {
            if (!active.IsCancelled)
                activeShells++;
        }

        shell.WriteLine($"Артиллерия СВО: {(enabled ? "ВКЛЮЧЕНА" : "ОТКЛЮЧЕНА")}");
        shell.WriteLine($"Снарядов в полёте: {activeShells}");

        var mapUid = DutyArtilleryCommandHelper.TryGetCallerMapUid(shell, _ent);
        if (mapUid is not { } validMap)
        {
            shell.WriteLine("Карта игрока не определена (выполните команду от сущности на карте).");
            return;
        }

        zonesSys.EnsureDefaultZones(validMap);
        var zones = zonesSys.GetAllZones(validMap);
        var mapName = _ent.GetComponent<MetaDataComponent>(validMap).EntityName;
        shell.WriteLine($"Карта: {mapName} ({validMap})");

        if (_ent.TryGetComponent<DutyArtilleryZoneComponent>(validMap, out var zoneComp) && zoneComp.PlayableBounds is { } b)
        {
            shell.WriteLine($"Игровые границы: X [{b.MinX:0.0}, {b.MaxX:0.0}], Y [{b.MinY:0.0}, {b.MaxY:0.0}]");
        }
        else
        {
            shell.WriteLine("Игровые границы: не заданы");
        }

        shell.WriteLine($"Защищённых зон: {zones.Count}");
        foreach (var z in zones)
        {
            var tag = z.IsCustom ? "кастом" : "база";
            var state = z.Enabled ? "активна" : "выкл";
            shell.WriteLine($"  - {z.Name} [{tag}, {state}]: X [{z.MinX:0.0}, {z.MaxX:0.0}], Y [{z.MinY:0.0}, {z.MaxY:0.0}]");
        }
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SvoArtilleryEnableCommand : IConsoleCommand
{
    [Dependency] private IConfigurationManager _cfg = default!;

    public string Command => "svo_artillery_enable";
    public string Description => "Включает или отключает полевую артиллерию СВО на время фазы ивента.";
    public string Help => $"Использование: {Command} <true|false>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1 || !bool.TryParse(args[0], out var enabled))
        {
            shell.WriteLine(Help);
            return;
        }

        _cfg.SetCVar(DutyCCVars.SvopmcArtilleryEnabled, enabled);
        shell.WriteLine($"Артиллерия СВО {(enabled ? "ВКЛЮЧЕНА" : "ОТКЛЮЧЕНА")}.");
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SvoArtilleryZonesCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _ent = default!;

    public string Command => "svo_artillery_zones";
    public string Description => "Выводит список всех защищённых зон артиллерии на текущей карте.";
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var mapUid = DutyArtilleryCommandHelper.TryGetCallerMapUid(shell, _ent);
        if (mapUid is not { } validMap)
        {
            shell.WriteLine("Карта игрока не определена.");
            return;
        }

        var zonesSys = _ent.System<DutyArtilleryZoneSystem>();
        zonesSys.EnsureDefaultZones(validMap);
        var zones = zonesSys.GetAllZones(validMap);

        if (_ent.TryGetComponent<DutyArtilleryZoneComponent>(validMap, out var zoneComp) && zoneComp.PlayableBounds is { } b)
        {
            shell.WriteLine($"Игровые границы: X [{b.MinX:0.0}, {b.MaxX:0.0}], Y [{b.MinY:0.0}, {b.MaxY:0.0}]");
        }

        if (zones.Count == 0)
        {
            shell.WriteLine("Защищённые зоны не заданы.");
            return;
        }

        foreach (var z in zones)
        {
            var tag = z.IsCustom ? "кастом" : "база";
            var state = z.Enabled ? "активна" : "выкл";
            shell.WriteLine($"- {z.Name} [{tag}, {state}]: X [{z.MinX:0.0}, {z.MaxX:0.0}], Y [{z.MinY:0.0}, {z.MaxY:0.0}]");
        }
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SvoArtilleryZoneAddCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _ent = default!;

    public string Command => "svo_artillery_zone_add";
    public string Description => "Добавляет кастомную защищённую зону артиллерии на текущей карте.";
    public string Help => $"Использование: {Command} <name> <minX> <minY> <maxX> <maxY>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 5)
        {
            shell.WriteLine(Help);
            return;
        }

        var mapUid = DutyArtilleryCommandHelper.TryGetCallerMapUid(shell, _ent);
        if (mapUid is not { } validMap)
        {
            shell.WriteLine("Карта игрока не определена.");
            return;
        }

        var name = args[0];
        if (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var minX) ||
            !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var minY) ||
            !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var maxX) ||
            !float.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var maxY))
        {
            shell.WriteLine("Ошибка: координаты должны быть числами (используйте точку как десятичный разделитель).");
            return;
        }

        var zonesSys = _ent.System<DutyArtilleryZoneSystem>();
        zonesSys.EnsureDefaultZones(validMap);
        if (!zonesSys.AddCustomZone(validMap, name, minX, minY, maxX, maxY))
        {
            shell.WriteLine("Не удалось добавить зону.");
            return;
        }

        shell.WriteLine($"Добавлена защищённая зона «{name}»: X [{MathF.Min(minX, maxX):0.0}, {MathF.Max(minX, maxX):0.0}], Y [{MathF.Min(minY, maxY):0.0}, {MathF.Max(minY, maxY):0.0}].");
    }
}

[AdminCommand(AdminFlags.Admin)]
public sealed class SvoArtilleryZoneClearCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _ent = default!;

    public string Command => "svo_artillery_zone_clear";
    public string Description => "Удаляет все кастомные защищённые зоны артиллерии на текущей карте (стандартные зоны баз сохраняются).";
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var mapUid = DutyArtilleryCommandHelper.TryGetCallerMapUid(shell, _ent);
        if (mapUid is not { } validMap)
        {
            shell.WriteLine("Карта игрока не определена.");
            return;
        }

        var zonesSys = _ent.System<DutyArtilleryZoneSystem>();
        var removed = zonesSys.ClearCustomZones(validMap);
        shell.WriteLine($"Удалено кастомных зон: {removed}.");
    }
}

internal static class DutyArtilleryCommandHelper
{
    public static EntityUid? TryGetCallerMapUid(IConsoleShell shell, IEntityManager ent)
    {
        if (shell.Player?.AttachedEntity is { } playerEnt &&
            ent.TryGetComponent<TransformComponent>(playerEnt, out var xform) &&
            xform.MapUid is { } mapUid)
        {
            return mapUid;
        }

        var query = ent.EntityQueryEnumerator<MapComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var meta))
        {
            if (DutyArtilleryZoneSystem.IsSvopmcMapName(meta.EntityName))
                return uid;
        }

        return null;
    }
}
