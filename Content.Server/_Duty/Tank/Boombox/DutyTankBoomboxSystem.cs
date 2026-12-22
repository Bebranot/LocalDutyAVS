// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Boombox;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Audio.Jukebox;
using Robust.Shared.Audio.Components;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank.Boombox;

/// <summary>
/// Переносит состояние бумбокса из интерьера на сам танк (<see cref="DutyTankBoomboxStateComponent"/>).
/// Подписок на джукбокс нет — его события уже заняты ADT; раз в 0.25 с опрашиваем, это дёшево: бумбоксов единицы.
/// </summary>
public sealed partial class DutyTankBoomboxSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    private const float Interval = 0.25f;

    /// <summary>
    /// Старт считается из серверных полей джукбокса и стоит на месте, пока трек не перемотали, —
    /// порог только отсекает погрешность округления, а не реальные сдвиги.
    /// </summary>
    private const double ResyncSeconds = 0.02;

    private float _accumulator;
    private readonly HashSet<EntityUid> _playing = new();
    private readonly List<EntityUid> _stale = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < Interval)
            return;
        _accumulator = 0f;

        var now = _timing.CurTime;
        _playing.Clear();

        var query = EntityQueryEnumerator<DutyTankBoomboxComponent, JukeboxComponent, TransformComponent>();
        while (query.MoveNext(out var boombox, out _, out var jukebox, out var xform))
        {
            if (xform.MapUid is not { } map ||
                !TryComp(map, out VehicleInteriorLinkComponent? link) ||
                link.Vehicle == EntityUid.Invalid ||
                !Exists(link.Vehicle))
            {
                continue;
            }

            if (jukebox.SelectedSongId is not { } track ||
                jukebox.PlaybackStartTime is not { } started ||
                !TryComp(jukebox.AudioStream, out AudioComponent? audio) ||
                audio.State != AudioState.Playing)
            {
                continue;
            }

            var tank = link.Vehicle;

            // Второй бумбокс в том же танке не перебивает первый.
            if (!_playing.Add(tank))
                continue;

            var position = jukebox.CurrentPlaybackOffset + (now - started).TotalSeconds;
            var start = now - TimeSpan.FromSeconds(position);
            var volume = SharedJukeboxSystem.MapToRange(jukebox.Volume, jukebox.MinSlider, jukebox.MaxSlider, jukebox.MinVolume, jukebox.MaxVolume);

            var state = EnsureComp<DutyTankBoomboxStateComponent>(tank);
            if (state.Track == track &&
                state.Boombox == boombox &&
                Math.Abs((state.StartTime - start).TotalSeconds) < ResyncSeconds &&
                Math.Abs(state.Volume - volume) < 0.5f)
            {
                continue;
            }

            state.Track = track;
            state.StartTime = start;
            state.Volume = volume;
            state.Boombox = boombox;
            Dirty(tank, state);
        }

        // Музыка смолкла (пауза, стоп, бумбокс вынесли наружу) — снимаем состояние, клиенты гасят свои копии.
        _stale.Clear();
        var states = EntityQueryEnumerator<DutyTankBoomboxStateComponent>();
        while (states.MoveNext(out var uid, out _))
        {
            if (!_playing.Contains(uid))
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            RemComp<DutyTankBoomboxStateComponent>(uid);
        }
    }
}
