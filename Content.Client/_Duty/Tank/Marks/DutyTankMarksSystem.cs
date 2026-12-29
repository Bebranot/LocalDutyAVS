// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Marks;
using Content.Shared.Input;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;

namespace Content.Client._Duty.Tank.Marks;

/// <summary>
/// Клиент меток командира: СКМ на месте командира отправляет запрос, полученные от сервера метки рисует оверлей.
/// Метки приходят только экипажу, но пока событие о выходе не пришло, прячем их и сами — по общему членству в экипаже.
/// </summary>
public sealed class DutyTankMarksSystem : SharedDutyTankMarksSystem
{
    [Dependency] private SharedDutyTankCrewSystem _crew = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly Dictionary<NetEntity, List<DutyTankMarkData>> _marks = new();
    private readonly List<NetEntity> _stale = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<DutyTankMarksUpdateEvent>(OnMarksUpdate);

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
    }

    private void OnMarksUpdate(DutyTankMarksUpdateEvent ev)
    {
        _marks[ev.Tank] = ev.Marks;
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
        if (_marks.Count == 0)
            return;

        // Вышел из танка — метки этого танка больше не наши; иначе при повторном входе мелькнули бы снятые.
        var inside = CurrentTankNet();
        _stale.Clear();
        foreach (var tank in _marks.Keys)
        {
            if (tank != inside)
                _stale.Add(tank);
        }

        foreach (var tank in _stale)
            _marks.Remove(tank);
    }

    /// <summary>Танк, в котором физически находится локальный игрок (по общему членству в экипаже).</summary>
    private NetEntity? CurrentTankNet()
    {
        if (_player.LocalEntity is not { } local ||
            !_crew.TryGetCrewTank(local, out var vehicle))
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
}
