// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Marks;
using Content.Shared.GameTicking;
using Content.Shared.Input;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Containers;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank.Marks;

/// <summary>
/// Клиент меток командира и его временной указки (Shift+СКМ): СКМ на месте командира отправляет запрос метки,
/// полученные от сервера метки и указку рисует оверлей.
/// Данные приходят только экипажу, но пока событие о выходе не пришло, прячем их и сами — по общему членству в экипаже.
/// </summary>
public sealed class DutyTankMarksSystem : SharedDutyTankMarksSystem
{
    private const float MinVisibleStealth = 0.5f;

    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly Dictionary<NetEntity, List<DutyTankMarkData>> _marks = new();
    private readonly Dictionary<NetEntity, List<DutyTankPointerData>> _pointers = new();
    private readonly List<NetEntity> _stale = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<DutyTankMarksUpdateEvent>(OnMarksUpdate);
        SubscribeNetworkEvent<DutyTankPointerUpdateEvent>(OnPointerUpdate);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        // Обычная СКМ (ContentKeyFunctions.MouseMiddle) в контенте ни к чему не привязана, а «Указать» висит
        // на Shift+СКМ и перехватывает нажатие раньше: свою функцию заводить не нужно, указание не ломается.
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.MouseMiddle, new PointerInputCmdHandler(OnMiddleClick, outsidePrediction: true))
            .Register<DutyTankMarksSystem>();

        _overlays.AddOverlay(new DutyTankMarksOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        CommandBinds.Unregister<DutyTankMarksSystem>();
        _overlays.RemoveOverlay<DutyTankMarksOverlay>();
        _marks.Clear();
        _pointers.Clear();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _marks.Clear();
        _pointers.Clear();
    }

    private void OnMarksUpdate(DutyTankMarksUpdateEvent ev)
    {
        if (ev.Marks.Count == 0)
            _marks.Remove(ev.Tank);
        else
            _marks[ev.Tank] = ev.Marks;
    }

    private void OnPointerUpdate(DutyTankPointerUpdateEvent ev)
    {
        if (ev.Pointers.Count == 0)
            _pointers.Remove(ev.Tank);
        else
            _pointers[ev.Tank] = ev.Pointers;
    }

    /// <summary>
    /// Перехватываем СКМ только у командира и только кликом по внешней карте.
    /// Иначе возвращаем false — нажатие уходит дальше как обычно.
    /// </summary>
    private bool OnMiddleClick(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        if (args.State != BoundKeyState.Down ||
            args.Session?.AttachedEntity is not { } user ||
            !TryGetCommanderTank(user, out var tank))
        {
            return false;
        }

        var coords = args.Coordinates;
        if (!coords.IsValid(EntityManager))
            return false;

        // Командир может переключить обзор внутрь танка: клик по интерьеру метку не ставит.
        var mapId = _transform.GetMapId(coords);
        if (mapId == MapId.Nullspace || mapId != _transform.GetMapId(tank))
            return false;

        RaiseNetworkEvent(new RequestDutyTankMarkEvent(GetNetCoordinates(coords)));
        return true;
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_marks.Count == 0 && _pointers.Count == 0)
            return;

        // Вышел из танка — метки и указка этого танка больше не наши; иначе при повторном входе мелькнули бы старые.
        var inside = CurrentTankNet();
        var now = _timing.CurTime;

        _stale.Clear();
        foreach (var tank in _marks.Keys)
        {
            if (tank != inside)
                _stale.Add(tank);
        }

        foreach (var tank in _stale)
            _marks.Remove(tank);

        _stale.Clear();
        foreach (var (tank, list) in _pointers)
        {
            if (tank != inside)
            {
                _stale.Add(tank);
                continue;
            }

            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (now >= list[i].ExpiresAt)
                    list.RemoveAt(i);
            }

            if (list.Count == 0)
                _stale.Add(tank);
        }

        foreach (var tank in _stale)
            _pointers.Remove(tank);
    }

    /// <summary>Танк, в котором физически находится локальный игрок (по общему членству в экипаже).</summary>
    private NetEntity? CurrentTankNet()
    {
        if (_player.LocalEntity is not { } local ||
            !Crew.TryGetCrewTank(local, out var vehicle))
        {
            return null;
        }

        return GetNetEntity(vehicle);
    }

    /// <summary>Метки, которые сейчас видит локальный игрок, или null, если он не в танке с метками.</summary>
    public List<DutyTankMarkData>? GetVisibleMarks()
    {
        if (CurrentTankNet() is not { } tank)
            return null;

        return _marks.TryGetValue(tank, out var list) ? list : null;
    }

    /// <summary>Активные временные указки экипажа для текущего танка локального игрока.</summary>
    public List<DutyTankPointerData>? GetVisiblePointers()
    {
        if (CurrentTankNet() is not { } tank)
            return null;

        if (!_pointers.TryGetValue(tank, out var list))
            return null;

        var now = _timing.CurTime;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (now >= list[i].ExpiresAt)
                list.RemoveAt(i);
        }

        if (list.Count == 0)
        {
            _pointers.Remove(tank);
            return null;
        }

        return list;
    }

    /// <summary>
    /// Точка метки на карте. TryGetEntity, а не GetCoordinates: если внешняя карта клиенту неизвестна,
    /// не плодим заглушку сущности, а просто не рисуем.
    /// </summary>
    public bool TryGetMarkMapCoordinates(DutyTankMarkData mark, out MapCoordinates coords)
    {
        coords = MapCoordinates.Nullspace;
        if (!TryGetEntity(mark.Coordinates.NetEntity, out var parent))
            return false;

        coords = _transform.ToMapCoordinates(new EntityCoordinates(parent.Value, mark.Coordinates.Position));
        return coords.MapId != MapId.Nullspace;
    }

    /// <summary>
    /// Внешняя точка указки на карте. Если указана сущность, которая видна клиенту на той же карте,
    /// не в контейнере и не скрыта маскировкой — следуем за ней; иначе возвращаем исходную точку.
    /// </summary>
    public bool TryGetPointerMapCoordinates(DutyTankPointerData pointer, out MapCoordinates coords)
    {
        coords = MapCoordinates.Nullspace;
        if (!TryGetEntity(pointer.Coordinates.NetEntity, out var parent))
            return false;

        var fallback = _transform.ToMapCoordinates(new EntityCoordinates(parent.Value, pointer.Coordinates.Position));
        if (fallback.MapId == MapId.Nullspace)
            return false;

        if (pointer.TargetEntity is { } targetNet &&
            TryGetEntity(targetNet, out var targetEnt) &&
            targetEnt.Value.Valid &&
            !TerminatingOrDeleted(targetEnt.Value) &&
            !_container.IsEntityInContainer(targetEnt.Value))
        {
            var isVisible = !TryComp<StealthComponent>(targetEnt.Value, out var stealth) ||
                            _stealth.GetVisibility(targetEnt.Value, stealth) >= MinVisibleStealth;

            if (isVisible)
            {
                var targetCoords = _transform.GetMapCoordinates(targetEnt.Value);
                if (targetCoords.MapId == fallback.MapId)
                {
                    coords = targetCoords;
                    return true;
                }
            }
        }

        coords = fallback;
        return true;
    }
}
