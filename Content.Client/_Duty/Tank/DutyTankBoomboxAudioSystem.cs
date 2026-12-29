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
/// Все копии и сам поток бумбокса держатся на одном времени: позиция = CurTime − StartTime.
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

    /// <summary>Старт трека сдвинулся сильнее (перемотка) — перезапуск копии с нужного места.</summary>
    private const double RestartSeconds = 1.0;

    /// <summary>
    /// Мелкий рассинхрон подтягиваем перемоткой источника, а не перезапуском. Порог выше 0.1 с —
    /// иначе подтяжка спорит с собственной пересинхронизацией движка и трек «заикается».
    /// </summary>
    private const double DriftSeconds = 0.12;

    private static readonly TimeSpan DriftCheckInterval = TimeSpan.FromSeconds(0.5);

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

        /// <summary>Трек этой копии уже доигран: не пытаемся перезапускать каждый кадр, пока сервер не снимет состояние.</summary>
        public bool Finished;
    }

    private readonly Dictionary<EntityUid, Copy> _copies = new();
    private readonly List<EntityUid> _stale = new();
    private readonly Dictionary<(string Track, Mode Mode), string> _variants = new();

    /// <summary>Ползунок «Громкость эмбиент-музыки», как у обычного джукбокса ADT.</summary>
    private float _ambientMusic;

    /// <summary>Временное приглушение музыки во время голосовой реплики экипажа.</summary>
    private const float VoiceDuckDb = -6f;

    private TimeSpan _nextDriftCheck;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, CCVars.AmbientMusicVolume, v => _ambientMusic = SharedAudioSystem.GainToVolume(v), true);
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
    }

    private void ClearAllCopies()
    {
        foreach (var copy in _copies.Values)
        {
            Stop(copy);
        }

        _copies.Clear();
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

        var eyeMap = _eye.CurrentEye.Position.MapId;
        var playerMapId = player is { } pl ? Transform(pl).MapID : default;
        var now = _timing.CurTime;
        var checkDrift = now >= _nextDriftCheck;
        if (checkDrift)
            _nextDriftCheck = now + DriftCheckInterval;

        var query = EntityQueryEnumerator<DutyTankBoomboxStateComponent>();
        while (query.MoveNext(out var tank, out var state))
        {
            if (!_proto.TryIndex(state.Track, out var track))
                continue;

            var hatchOpen = TryComp(tank, out DutyTankHatchComponent? hatch) && hatch.Open;
            var outsideRange = hatchOpen ? OpenHatchRange : OutsideRange;

            var mode = Mode.None;
            if (tank == ownTank)
            {
                // Взгляд в салоне — там уже слышен сам бумбокс, копия дала бы эхо.
                if (eyeMap != playerMapId)
                    mode = Mode.Crew;
            }
            else if (player != null && InRange(tank, outsideRange))
            {
                mode = Mode.Outside;
            }

            // Сам поток бумбокса тоже держим на общем времени: его слышит экипаж в салоне,
            // и он не должен разойтись с копиями у тех, кто снаружи.
            if (checkDrift && state.Boombox is { } boombox)
                CorrectBoomboxStream(boombox, state.StartTime, now);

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
            if (mode == Mode.Crew && voiceActive)
                volume += VoiceDuckDb;
            if (mode == Mode.Outside)
                volume += hatchOpen ? OpenHatchVolume : OutsideVolume;

            var position = (now - state.StartTime).TotalSeconds;

            if (copy.Finished &&
                copy.Mode == mode &&
                copy.Path == path &&
                copy.StartTime == state.StartTime)
            {
                continue;
            }

            var restart = copy.Stream == null ||
                          !Exists(copy.Stream) ||
                          copy.Mode != mode ||
                          copy.Path != path ||
                          Math.Abs((copy.StartTime - state.StartTime).TotalSeconds) > RestartSeconds;

            if (!restart)
            {
                if (Math.Abs(copy.Volume - volume) > 0.1f)
                {
                    copy.Volume = volume;
                    _audio.SetVolume(copy.Stream, volume);
                }

                // Сервер чуть поправил старт — запоминаем, подтяжка догонит без перезапуска.
                copy.StartTime = state.StartTime;

                if (checkDrift && copy.Stream is { } stream)
                    CorrectDrift(stream, position, copy.Length);

                continue;
            }

            Stop(copy);

            copy.Mode = mode;
            copy.Path = path;
            copy.StartTime = state.StartTime;
            copy.Volume = volume;

            var length = _audio.GetAudioLength(new ResolvedPathSpecifier(path)).TotalSeconds;
            copy.Length = length;
            copy.Finished = position < 0 || position >= length - 0.1;
            if (copy.Finished)
                continue;

            var audioParams = AudioParams.Default
                .WithVolume(volume)
                .WithPlayOffset((float) position);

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

    /// <summary>
    /// Поток джукбокса движок пересинхронизирует, только когда приходит его состояние; между ними
    /// источник OpenAL идёт по своим часам и после фризов уплывает. Подтягиваем к тому же времени, что и копии.
    /// </summary>
    private void CorrectBoomboxStream(EntityUid boombox, TimeSpan startTime, TimeSpan now)
    {
        if (!TryComp(boombox, out JukeboxComponent? jukebox) ||
            jukebox.AudioStream is not { } stream ||
            !TryComp(stream, out AudioComponent? audio) ||
            audio.State != AudioState.Playing)
        {
            return;
        }

        var length = _audio.GetAudioLength(new ResolvedPathSpecifier(audio.FileName)).TotalSeconds;
        CorrectDrift(stream, (now - startTime).TotalSeconds, length, audio);
    }

    private void CorrectDrift(EntityUid stream, double target, double length, AudioComponent? audio = null)
    {
        if (!Resolve(stream, ref audio, false) || target < 0 || target >= length - 0.5)
            return;

        if (Math.Abs(audio.PlaybackPosition - target) <= DriftSeconds)
            return;

        // Источник ставим напрямую: SetPlaybackPosition сравнивает только расчётное время старта
        // и при совпадении ничего не делает, а уплыл именно реальный источник.
        audio.PlaybackPosition = (float) target;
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
        copy.Stream = _audio.Stop(copy.Stream);
    }
}
