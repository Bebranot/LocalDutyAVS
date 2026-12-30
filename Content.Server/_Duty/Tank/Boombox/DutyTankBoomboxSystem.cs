// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Boombox;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Audio.Jukebox;
using Content.Shared.GameTicking;
using Robust.Shared.Audio.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Duty.Tank.Boombox;

/// <summary>
/// Переносит состояние бумбокса из интерьера на сам танк (<see cref="DutyTankBoomboxStateComponent"/>).
/// Подписок на джукбокс нет — его события уже заняты ADT; раз в 0.25 с опрашиваем, это дёшево: бумбоксов единицы.
/// </summary>
public sealed partial class DutyTankBoomboxSystem : EntitySystem
{
    private const float Interval = 0.25f;

    /// <summary>
    /// Старт берётся из серверного AudioComponent.AudioStart и стоит на месте, пока трек не перемотали, —
    /// порог только отсекает погрешность округления, а не реальные сдвиги.
    /// </summary>
    private const double ResyncSeconds = 0.02;

    private readonly record struct SelectedBoombox(
        EntityUid Boombox,
        ProtoId<JukeboxPrototype> Track,
        TimeSpan StartTime,
        float Volume);

    private float _accumulator;
    private readonly Dictionary<EntityUid, SelectedBoombox> _selected = new();
    private readonly List<EntityUid> _stale = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _accumulator = 0f;
        _selected.Clear();
        _stale.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < Interval)
            return;
        _accumulator = 0f;

        _selected.Clear();

        var query = EntityQueryEnumerator<DutyTankBoomboxComponent, JukeboxComponent, TransformComponent>();
        while (query.MoveNext(out var boombox, out _, out var jukebox, out var xform))
        {
            if (TerminatingOrDeleted(boombox) ||
                xform.MapUid is not { } map ||
                !TryComp(map, out VehicleInteriorLinkComponent? link) ||
                link.Vehicle == EntityUid.Invalid ||
                TerminatingOrDeleted(link.Vehicle))
            {
                continue;
            }

            if (jukebox.SelectedSongId is not { } track ||
                jukebox.PlaybackStartTime == null ||
                jukebox.AudioStream is not { } stream ||
                TerminatingOrDeleted(stream) ||
                !TryComp(stream, out AudioComponent? audio) ||
                audio.State != AudioState.Playing ||
                audio.PauseTime != null)
            {
                continue;
            }

            var tank = link.Vehicle;
            var start = audio.AudioStart;
            var volume = SharedJukeboxSystem.MapToRange(
                jukebox.Volume,
                jukebox.MinSlider,
                jukebox.MaxSlider,
                jukebox.MinVolume,
                jukebox.MaxVolume);

            // Если в танке два играющих бумбокса, держимся за уже опубликованный, чтобы они не перебивали друг друга.
            if (_selected.ContainsKey(tank))
            {
                if (!TryComp(tank, out DutyTankBoomboxStateComponent? existing) || existing.Boombox != boombox)
                    continue;
            }

            _selected[tank] = new SelectedBoombox(boombox, track, start, volume);
        }

        foreach (var (tank, selected) in _selected)
        {
            var state = EnsureComp<DutyTankBoomboxStateComponent>(tank);
            if (state.Track == selected.Track &&
                state.Boombox == selected.Boombox &&
                Math.Abs((state.StartTime - selected.StartTime).TotalSeconds) < ResyncSeconds &&
                Math.Abs(state.Volume - selected.Volume) < 0.5f)
            {
                continue;
            }

            state.Track = selected.Track;
            state.StartTime = selected.StartTime;
            state.Volume = selected.Volume;
            state.Boombox = selected.Boombox;
            Dirty(tank, state);
        }

        // Музыка смолкла (пауза, стоп, бумбокс вынесли наружу) — снимаем состояние, клиенты гасят свои копии.
        _stale.Clear();
        var states = EntityQueryEnumerator<DutyTankBoomboxStateComponent>();
        while (states.MoveNext(out var uid, out _))
        {
            if (!_selected.ContainsKey(uid))
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            RemComp<DutyTankBoomboxStateComponent>(uid);
        }
    }
}
