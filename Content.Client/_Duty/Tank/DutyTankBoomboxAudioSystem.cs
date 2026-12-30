// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Duty.Tank.Boombox;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Interior;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Audio.Jukebox;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Duty.Tank;

/// <summary>
/// Сведение бумбокса танка. Сам бумбокс играет моно-трек позиционно на карте интерьера — его слышит тот,
/// чей взгляд внутри. Остальным клиент играет локальную копию, синхронную с сервером:
/// экипажу, смотрящему наружу через приборы, — стерео-мастер без позиции (тесная кабина, звук со всех сторон);
/// тем, кто снаружи, — глухое моно на корпусе танка (НЧ-фильтр и резонанс брони запечены в файл),
/// а при открытом люке — чистый трек, громче и дальше.
/// В установившемся режиме источники OpenAL идут по собственным часам без периодических жёстких перемоток;
/// поток самого бумбокса клиент не перематывает, а лишь читает его живую позицию для бесшовной смены камеры.
/// </summary>
public sealed partial class DutyTankBoomboxAudioSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IResourceManager _res = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const string StereoSuffix = "_stereo";
    private const string OutsideSuffix = "_outside";

    /// <summary>Снаружи музыку слышно вблизи танка: дальше её глушит собственный мотор и броня.</summary>
    private const float OutsideRange = 14f;

    /// <summary>Снаружи чуть тише, чем в кабине: корпус гасит звук, но на фоне двигателя её должно быть слышно.</summary>
    private const float OutsideVolume = -2f;

    /// <summary>Открытый люк: звук идёт напрямую, без брони — чистый трек, громче и дальше.</summary>
    private const float OpenHatchRange = 20f;
    private const float OpenHatchVolume = 2f;

    /// <summary>Редкая проверка только на сильный рассинхрон после долгих фризов.</summary>
    private static readonly TimeSpan DriftCheckInterval = TimeSpan.FromSeconds(1.0);

    private enum Mode : byte
    {
        None,
        Crew,
        Outside,
    }

    private sealed class Copy
    {
        public EntityUid? Stream;
        public Mode Mode;
        public string Path = string.Empty;
        public TimeSpan StartTime;
        public float Volume;
        public bool Seen;
        public double Length;
        public int DriftStrikes;

        /// <summary>Трек этой копии уже доигран: не пытаемся перезапускать каждый кадр, пока сервер не снимет состояние.</summary>
        public bool Finished;
    }

    private readonly Dictionary<EntityUid, Copy> _copies = new();
    private readonly List<EntityUid> _stale = new();
    private readonly Dictionary<(string Track, Mode Mode), string> _variants = new();
    private readonly Dictionary<string, double> _lengths = new();

    /// <summary>Ползунок «Громкость эмбиент-музыки», как у обычного джукбокса ADT.</summary>
    private float _ambientMusic;

    /// <summary>Плавное приглушение музыки во время голосовой реплики экипажа.</summary>
    private const float VoiceDuckDb = -6f;
    private const float DuckAttackRate = 8.5f;
    private const float DuckReleaseRate = 2.8f;
    private float _duckAmount;

    private TimeSpan _nextDriftCheck;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, CCVars.AmbientMusicVolume, v => _ambientMusic = SharedAudioSystem.GainToVolume(v), true);
        SubscribeLocalEvent<DutyTankBoomboxStateComponent, ComponentRemove>(OnStateRemoved);
        SubscribeLocalEvent<DutyTankBoomboxStateComponent, EntityTerminatingEvent>(OnStateTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        ClearAllCopies();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        ClearAllCopies();
        _variants.Clear();
    }

    private void OnStateRemoved(Entity<DutyTankBoomboxStateComponent> ent, ref ComponentRemove args)
    {
        RemoveCopy(ent.Owner);
    }

    private void OnStateTerminating(Entity<DutyTankBoomboxStateComponent> ent, ref EntityTerminatingEvent args)
    {
        RemoveCopy(ent.Owner);
    }

    private void RemoveCopy(EntityUid tank)
    {
        if (!_copies.Remove(tank, out var copy))
            return;

        Stop(copy);
    }

    private void ClearAllCopies()
    {
        foreach (var copy in _copies.Values)
        {
            Stop(copy);
        }

        _copies.Clear();
        _stale.Clear();
        _lengths.Clear();
        _nextDriftCheck = TimeSpan.Zero;
        _duckAmount = 0f;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        foreach (var copy in _copies.Values)
        {
            copy.Seen = false;
        }

        var player = _player.LocalEntity;
        var playerMap = player is { } p ? Transform(p).MapUid : null;
        EntityUid? ownTank = null;
        var voiceActive = false;
        if (playerMap is { } map && TryComp(map, out VehicleInteriorLinkComponent? link) && link.Vehicle != EntityUid.Invalid)
        {
            ownTank = link.Vehicle;
            if (TryComp(map, out DutyTankInteriorStateComponent? interiorState))
                voiceActive = interiorState.CrewVoiceActive;
        }

        UpdateDuckAmount(ownTank != null && voiceActive, frameTime);

        var eyeMap = _eye.CurrentEye.Position.MapId;
        var playerMapId = player is { } pl ? Transform(pl).MapID : MapId.Nullspace;
        var now = _timing.CurTime;
        var checkDrift = !_timing.Paused && now >= _nextDriftCheck;
        if (checkDrift)
            _nextDriftCheck = now + DriftCheckInterval;

        var query = EntityQueryEnumerator<DutyTankBoomboxStateComponent>();
        while (query.MoveNext(out var tank, out var state))
        {
            if (!_proto.TryIndex(state.Track, out var track))
            {
                RemoveCopy(tank);
                continue;
            }

            var hatchOpen = TryComp(tank, out DutyTankHatchComponent? hatch) && hatch.Open;
            var outsideRange = hatchOpen ? OpenHatchRange : OutsideRange;

            var mode = Mode.None;
            if (tank == ownTank)
            {
                // Взгляд в салоне или камера ещё не привязана — там играет сам бумбокс, копия дала бы эхо.
                if (eyeMap != MapId.Nullspace && playerMapId != MapId.Nullspace && eyeMap != playerMapId)
                    mode = Mode.Crew;
            }
            else if (player != null && eyeMap != MapId.Nullspace && InRange(tank, outsideRange))
            {
                mode = Mode.Outside;
            }

            if (!_copies.TryGetValue(tank, out var copy))
            {
                if (mode == Mode.None)
                    continue;

                copy = new Copy();
                _copies[tank] = copy;
            }

            copy.Seen = true;

            if (mode == Mode.None)
            {
                Stop(copy);
                continue;
            }

            // Через открытый люк броня не глушит — снаружи играет чистый трек.
            var path = mode == Mode.Outside && hatchOpen ? track.Path.Path.ToString() : GetVariant(track, mode);
            var volume = state.Volume + _ambientMusic;
            if (mode == Mode.Crew && _duckAmount > 0f)
                volume += VoiceDuckDb * _duckAmount;
            if (mode == Mode.Outside)
                volume += hatchOpen ? OpenHatchVolume : OutsideVolume;

            var serverStartShifted = DutyTankBoomboxSync.ShouldRestartForStartShift(copy.StartTime, state.StartTime);

            if (copy.Finished &&
                copy.Mode == mode &&
                copy.Path == path &&
                !serverStartShifted)
            {
                continue;
            }

            AudioComponent? copyAudio = null;
            var hasLiveStream = copy.Stream is { } existingStream &&
                                Exists(existingStream) &&
                                TryComp(existingStream, out copyAudio);

            var restart = !hasLiveStream ||
                          copy.Mode != mode ||
                          copy.Path != path ||
                          serverStartShifted;

            if (!restart && checkDrift && copyAudio != null && copyAudio.Loaded && copyAudio.Started && copyAudio.Playing)
            {
                double referencePos;
                if (mode == Mode.Crew && TryGetLiveBoomboxPosition(state.Boombox, out var liveBoomboxPos))
                    referencePos = liveBoomboxPos;
                else
                    referencePos = (now - state.StartTime).TotalSeconds;

                if (DutyTankBoomboxSync.UpdateSevereDrift(copyAudio.PlaybackPosition, referencePos, copy.Length, ref copy.DriftStrikes))
                    restart = true;
            }

            if (!restart)
            {
                if (copyAudio != null && Math.Abs(copy.Volume - volume) > 0.1f)
                {
                    copy.Volume = volume;
                    _audio.SetVolume(copy.Stream, volume, copyAudio);
                }

                // Мелкие уточнения времени от сервера запоминаем без перезапуска и без жёсткой перемотки.
                copy.StartTime = state.StartTime;
                continue;
            }

            var length = GetCachedLength(path);
            if (length <= DutyTankBoomboxSync.EndMarginSeconds)
            {
                Stop(copy);
                continue;
            }

            // При смене варианта снаружи (открытие/закрытие люка) сохраняем живую позицию текущего потока.
            double? preferredPosition = null;
            if (hasLiveStream &&
                copyAudio != null &&
                copyAudio.Playing &&
                copy.Mode == Mode.Outside &&
                mode == Mode.Outside &&
                !serverStartShifted)
            {
                preferredPosition = copyAudio.PlaybackPosition;
            }
            else if (mode == Mode.Crew &&
                     !serverStartShifted &&
                     TryGetLiveBoomboxPosition(state.Boombox, out var liveBoomboxPos))
            {
                preferredPosition = liveBoomboxPos;
            }

            var fallbackPosition = (now - state.StartTime).TotalSeconds;
            var position = DutyTankBoomboxSync.ResolveInitialOffset(preferredPosition, fallbackPosition, length);

            Stop(copy);

            copy.Mode = mode;
            copy.Path = path;
            copy.StartTime = state.StartTime;
            copy.Volume = volume;
            copy.Length = length;
            copy.DriftStrikes = 0;

            copy.Finished = !DutyTankBoomboxSync.TryValidateOffset(
                position,
                length,
                DutyTankBoomboxSync.EndMarginSeconds,
                out var startOffset);
            if (copy.Finished)
                continue;

            var audioParams = AudioParams.Default
                .WithVolume(volume)
                .WithPlayOffset((float) startOffset);

            if (mode == Mode.Crew)
            {
                copy.Stream = _audio.PlayGlobal(new SoundPathSpecifier(path), Filter.Local(), false, audioParams)?.Entity;
            }
            else
            {
                audioParams = audioParams.WithMaxDistance(outsideRange);
                copy.Stream = _audio.PlayEntity(new SoundPathSpecifier(path), Filter.Local(), tank, false, audioParams)?.Entity;
            }
        }

        // Состояние сняли (пауза, стоп) или танк ушёл из PVS — гасим копию.
        _stale.Clear();
        foreach (var (uid, copy) in _copies)
        {
            if (!copy.Seen)
                _stale.Add(uid);
        }

        foreach (var uid in _stale)
        {
            Stop(_copies[uid]);
            _copies.Remove(uid);
        }
    }

    private void UpdateDuckAmount(bool active, float frameTime)
    {
        var target = active ? 1f : 0f;
        var rate = active ? DuckAttackRate : DuckReleaseRate;
        var maxStep = rate * MathF.Max(frameTime, 0f);
        if (_duckAmount < target)
            _duckAmount = MathF.Min(target, _duckAmount + maxStep);
        else if (_duckAmount > target)
            _duckAmount = MathF.Max(target, _duckAmount - maxStep);
    }

    private bool TryGetLiveBoomboxPosition(EntityUid? boombox, out double position)
    {
        position = 0;
        if (boombox is not { } uid ||
            !TryComp(uid, out JukeboxComponent? jukebox) ||
            jukebox.AudioStream is not { } stream ||
            !TryComp(stream, out AudioComponent? audio) ||
            audio.State != AudioState.Playing ||
            !audio.Loaded ||
            !audio.Started ||
            !audio.Playing ||
            string.IsNullOrEmpty(audio.FileName))
        {
            return false;
        }

        var length = GetCachedLength(audio.FileName);
        return DutyTankBoomboxSync.TryValidateOffset(
            audio.PlaybackPosition,
            length,
            DutyTankBoomboxSync.EndMarginSeconds,
            out position);
    }

    private double GetCachedLength(string path)
    {
        if (_lengths.TryGetValue(path, out var cached))
            return cached;

        var length = _audio.GetAudioLength(new ResolvedPathSpecifier(path)).TotalSeconds;
        _lengths[path] = length;
        return length;
    }

    private bool InRange(EntityUid tank, float outsideRange)
    {
        var listener = _eye.CurrentEye.Position;
        var pos = _transform.GetMapCoordinates(tank);
        if (pos.MapId != listener.MapId)
            return false;

        var range = outsideRange + 2f;
        return (pos.Position - listener.Position).LengthSquared() <= range * range;
    }

    /// <summary>
    /// «a.ogg» → «a_stereo.ogg» / «a_outside.ogg». Нет такого файла (диск не из наших) — играем исходный трек:
    /// без фильтра, зато не тишина.
    /// </summary>
    private string GetVariant(JukeboxPrototype track, Mode mode)
    {
        if (_variants.TryGetValue((track.ID, mode), out var cached))
            return cached;

        var path = track.Path.Path.ToString();
        var result = path;
        if (path.EndsWith(".ogg", StringComparison.Ordinal))
        {
            var variant = path[..^4] + (mode == Mode.Crew ? StereoSuffix : OutsideSuffix) + ".ogg";
            if (_res.ContentFileExists(variant))
                result = variant;
        }

        _variants[(track.ID, mode)] = result;
        return result;
    }

    private void Stop(Copy copy)
    {
        if (copy.Stream is { } stream && TryComp(stream, out AudioComponent? audio) && audio.Loaded)
        {
            // Гасим источник OpenAL сразу, не дожидаясь конца тика и удаления через QueueDel.
            audio.Gain = 0f;
            audio.StopPlaying();
        }

        copy.Stream = _audio.Stop(copy.Stream);
        copy.DriftStrikes = 0;
    }
}
