// SPDX-FileCopyrightText: 2026 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Duty.Tank.Crew;
using Content.Server._Duty.Tank.Interior;
using Content.Server.Examine;
using Content.Shared._Duty.Tank.Crew;
using Content.Shared._Duty.Tank.Drive;
using Content.Shared._Duty.Tank.Engine;
using Content.Shared._Duty.Tank.Hatch;
using Content.Shared._Duty.Tank.Modules;
using Content.Shared._Duty.Tank.Turret;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank;

/// <summary>
/// Единственный голосовой канал экипажа на танк. Никогда не накладывает две реплики друг на друга:
/// новая реплика с достаточным приоритетом останавливает все активные потоки (внутренний и внешний)
/// и очищает очередь отложенных клипов. Управляет приглушением петель через <see cref="DutyTankInteriorStateSystem"/>.
/// </summary>
public sealed partial class DutyTankCrewVoiceSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ExamineSystem _examine = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private DutyTankCrewMembershipSystem _membership = default!;
    [Dependency] private DutyTankInteriorStateSystem _interiorState = default!;

    public const string CrewAudioPrefix = "/Audio/_Duty/T90M/Crew/";

    /// <summary>Дальность слышимости крика снаружи танка при закрытом и открытом люке.</summary>
    public const float ExteriorShoutRangeClosed = 4f;
    public const float ExteriorShoutRangeOpen = 8f;

    /// <summary>Усиление внутри салона (голос читается поверх приглушённых петель).</summary>
    private const float InteriorVolumeDb = 0.5f;

    /// <summary>Уровни внешнего приглушённого звука с корпуса при закрытом и открытом люке.</summary>
    private const float ExteriorVolumeClosedDb = -6f;
    private const float ExteriorVolumeOpenDb = -1.5f;

    /// <summary>Пауза между последовательными клипами одной реплики.</summary>
    private static readonly TimeSpan SequentialClipGap = TimeSpan.FromMilliseconds(40);

    /// <summary>Запас длительности, если длительность файла не определилась.</summary>
    private static readonly TimeSpan FallbackClipDuration = TimeSpan.FromSeconds(1.2);

    /// <summary>Независимые кулдауны автоматических докладов (не влияют на ручные 1.5с).</summary>
    private static readonly TimeSpan AutoAnyCooldown = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan AutoLineCooldown = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan EmergencyDebounce = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.25);

    /// <summary>Тронулись после такой стоянки — экипаж комментирует.</summary>
    private const float StandBeforeMove = 3f;

    /// <summary>Доля целостности корпуса, ниже которой «броня пробита» и «покинуть машину».</summary>
    private const float ArmorBreachedFraction = 0.5f;
    private const float BailOutFraction = 0.15f;
    private const float HullHysteresis = 0.1f;

    // Таблица клипов для докладов дальности по метке командира (подтверждено voice_manifest.json от voice-scout).
    private static readonly string[] MarkRangeRegularClips = { "mark_range_regular_100.ogg" };
    private static readonly string[] MarkRangeCombatClips = { "mark_range_combat_100.ogg" };
    private static readonly string[] MarkRangePanicClips = { "mark_range_panic_100.ogg" };

    // Таблица автоматических реплик: ключ -> варианты (все файлы подтверждены в voice_manifest.json).
    // Для engine_start / engine_stop / engine_repaired / fire_extinguished отдельных записей в GHPC TnkFx USSR_84 нет,
    // поэтому они намеренно отсутствуют, чтобы не проигрывать несуществующие файлы и не давать ложных докладов.
    private static readonly Dictionary<string, string[]> AutoLineClips = new(StringComparer.Ordinal)
    {
        ["engine_stalled"] = new[] { "auto_engine_down_01.ogg", "auto_engine_down_02.ogg", "auto_engine_down_panic_01.ogg" },
        ["move_forward"] = new[] { "auto_move_forward_01.ogg" },
        ["move_backward"] = new[] { "auto_move_backward_01.ogg" },
        ["move_stop"] = new[] { "auto_move_stop_01.ogg" },
        ["loading_ap"] = new[] { "auto_loading_ap_01.ogg", "auto_loading_ap_02.ogg" },
        ["loading_he"] = new[] { "auto_loading_he_01.ogg", "auto_loading_he_02.ogg" },
        ["loading_heat"] = new[] { "auto_loading_heat_01.ogg", "auto_loading_heat_02.ogg" },
        ["gunner_ready"] = new[] { "auto_gunner_ready_01.ogg", "auto_gunner_ready_02.ogg" },
        ["gunner_shot"] = new[] { "auto_gunner_shot_01.ogg", "auto_gunner_shot_02.ogg" },
        ["autoloader_empty"] = new[] { "auto_autoloader_empty_01.ogg", "auto_autoloader_empty_02.ogg" },
        ["autoloader_last_round"] = new[] { "auto_autoloader_last_round_01.ogg", "auto_autoloader_last_round_02.ogg" },
        ["track_lost"] = new[] { "auto_track_lost_01.ogg", "auto_track_lost_02.ogg", "auto_track_lost_panic_01.ogg" },
        ["stabilizer_damaged"] = new[] { "auto_fcs_down_01.ogg", "auto_fcs_down_02.ogg" },
        ["weve_been_hit"] = new[] { "auto_taking_fire_01.ogg", "auto_taking_fire_02.ogg", "auto_taking_fire_panic_01.ogg" },
        ["armor_breached"] = new[] { "auto_taking_fire_panic_01.ogg" },
        ["fire"] = new[] { "auto_on_fire_01.ogg", "auto_on_fire_02.ogg" },
        ["bail_out"] = new[] { "auto_bail_out_01.ogg" },
    };

    private readonly List<EntityUid> _staleStreams = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankEngineStateChangedEvent>(OnEngineState);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);
        SubscribeLocalEvent<DutyTankCannonLoadedEvent>(OnCannonLoaded);
        SubscribeLocalEvent<DutyTankCannonLoadingEvent>(OnCannonLoading);
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);

        SubscribeLocalEvent<DutyTankCrewVoiceComponent, ComponentShutdown>(OnVoiceShutdown);
        SubscribeLocalEvent<DutyTankCrewVoiceComponent, EntityTerminatingEvent>(OnVoiceTerminating);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    #region Публичный контракт

    /// <summary>
    /// Воспроизводит доклад дальности (100 м) по новой метке командира с указанным эмоциональным тоном.
    /// Работает с приоритетом <see cref="DutyTankVoicePriority.Interactive"/>: прерывает автодоклады и прошлую
    /// интерактивную реплику, но никогда не перебивает аварийный доклад.
    /// </summary>
    public bool TryPlayMarkRangeCallout(EntityUid tank, DutyTankMarkTone tone)
    {
        var clips = tone switch
        {
            DutyTankMarkTone.Panic => MarkRangePanicClips,
            DutyTankMarkTone.Combat => MarkRangeCombatClips,
            _ => MarkRangeRegularClips,
        };

        var paths = NormalizeClipPaths(clips);
        if (paths.Count == 0)
            return false;

        return TryStartUtterance(
            tank,
            $"mark_range_{tone}",
            paths,
            DutyTankVoicePriority.Interactive,
            isShout: false,
            isAuto: false);
    }

    /// <summary>
    /// Воспроизводит ручную быструю фразу члена экипажа на единственном голосовом канале танка.
    /// Если <paramref name="isShout"/> равен true, дополнительно проецирует приглушённый звук наружу с корпуса.
    /// </summary>
    public bool TryPlayManualPhrase(
        EntityUid speaker,
        EntityUid tank,
        string phraseId,
        string localizedText,
        IReadOnlyList<string> clipPaths,
        bool isShout,
        DutyTankCrewRole role,
        DutyTankVoicePriority priority = DutyTankVoicePriority.Interactive)
    {
        if (clipPaths.Count == 0 || TerminatingOrDeleted(tank))
            return false;

        var paths = NormalizeClipPaths(clipPaths);
        if (paths.Count == 0)
            return false;

        return TryStartUtterance(
            tank,
            $"phrase:{phraseId}",
            paths,
            priority,
            isShout,
            isAuto: false);
    }

    /// <summary>
    /// Немедленно останавливает текущую реплику танка (включая внешний поток с корпуса)
    /// и очищает очередь отложенных клипов.
    /// </summary>
    public void StopTankVoice(EntityUid tank)
    {
        if (!TryComp(tank, out DutyTankCrewVoiceComponent? voice))
            return;

        StopActiveUtterance(tank, voice, updateDuckingFlag: true);
    }

    #endregion

    #region Ядро единственного канала

    private bool TryStartUtterance(
        EntityUid tank,
        string lineKey,
        IReadOnlyList<string> clipPaths,
        DutyTankVoicePriority priority,
        bool isShout,
        bool isAuto)
    {
        if (TerminatingOrDeleted(tank) || clipPaths.Count == 0)
            return false;

        if (!TryGetEligibleCrewRecipients(tank, out var crewSet, out var interiorFilter))
            return false;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var now = _timing.CurTime;

        // Независимые кулдауны автоматических докладов и дебаунс аварийных событий.
        if (isAuto)
        {
            if (priority == DutyTankVoicePriority.AutoRoutine && now < voice.NextAutoAny)
                return false;

            if (voice.NextLine.TryGetValue(lineKey, out var nextLine) && now < nextLine)
                return false;
        }

        // Проверка приоритета относительно активной реплики.
        var isPlaying = IsUtteranceActive(voice, now);
        if (isPlaying)
        {
            switch (priority)
            {
                case DutyTankVoicePriority.AutoRoutine:
                    // Обычный автодоклад никогда не перебивает ничего.
                    return false;
                case DutyTankVoicePriority.Interactive:
                    // Интерактивная реплика перебивает автодоклад и старую интерактивную, но не аварию.
                    if (voice.ActivePriority == DutyTankVoicePriority.Emergency)
                        return false;
                    break;
                case DutyTankVoicePriority.Emergency:
                    // Авария перебивает всё (дебаунс одинакового типа уже проверен выше).
                    break;
            }
        }

        // Останавливаем прежние потоки и отменяем отложенные клипы, чтобы они никогда не наложились.
        StopActiveUtterance(tank, voice, updateDuckingFlag: false);

        var (exteriorMaxDist, exteriorVolDb) = GetExteriorShoutParams(tank);

        voice.UtteranceId++;
        voice.ActivePriority = priority;
        voice.ActiveLineKey = lineKey;
        voice.ActiveIsShout = isShout;
        voice.ActiveInteriorVolumeDb = InteriorVolumeDb;
        voice.ActiveExteriorVolumeDb = exteriorVolDb;
        voice.ActiveExteriorMaxDistance = exteriorMaxDist;

        // Проигрываем первый клип сразу, остальные ставим в очередь с точными смещениями.
        var cursor = now;
        for (var i = 0; i < clipPaths.Count; i++)
        {
            var path = clipPaths[i];
            var duration = GetClipDuration(path);

            if (i == 0)
            {
                PlayClipOnStreams(tank, voice, path, interiorFilter, crewSet, isShout, InteriorVolumeDb, exteriorVolDb, exteriorMaxDist);
            }
            else
            {
                voice.PendingClips.Enqueue((path, cursor));
            }

            cursor += duration;
            if (i + 1 < clipPaths.Count)
                cursor += SequentialClipGap;
        }

        voice.ActiveUntil = cursor;

        if (isAuto)
        {
            if (priority == DutyTankVoicePriority.AutoRoutine)
                voice.NextAutoAny = now + AutoAnyCooldown;

            voice.NextLine[lineKey] = now + (priority == DutyTankVoicePriority.Emergency ? EmergencyDebounce : AutoLineCooldown);
        }

        SetVoiceActiveFlag(tank, voice, true);
        return true;
    }

    private void StopActiveUtterance(EntityUid tank, DutyTankCrewVoiceComponent voice, bool updateDuckingFlag)
    {
        voice.UtteranceId++;

        for (var i = 0; i < voice.ActiveStreams.Count; i++)
        {
            var stream = voice.ActiveStreams[i];
            if (Exists(stream))
                _audio.Stop(stream);
        }

        voice.ActiveStreams.Clear();
        voice.PendingClips.Clear();
        voice.ActiveUntil = TimeSpan.Zero;
        voice.ActivePriority = DutyTankVoicePriority.AutoRoutine;
        voice.ActiveLineKey = null;
        voice.ActiveIsShout = false;

        if (updateDuckingFlag)
            SetVoiceActiveFlag(tank, voice, false);
    }

    private void PlayClipOnStreams(
        EntityUid tank,
        DutyTankCrewVoiceComponent voice,
        string path,
        Filter interiorFilter,
        HashSet<EntityUid> crewSet,
        bool isShout,
        float interiorVolDb,
        float exteriorVolDb,
        float exteriorMaxDist)
    {
        var specifier = new SoundPathSpecifier(path);

        var interiorStream = _audio.PlayGlobal(
            specifier,
            interiorFilter,
            recordReplay: false,
            AudioParams.Default.WithVolume(interiorVolDb));

        if (interiorStream is { } intVal)
            voice.ActiveStreams.Add(intVal.Entity);

        if (!isShout)
            return;

        var exteriorFilter = BuildExteriorShoutFilter(tank, exteriorMaxDist, crewSet);
        if (exteriorFilter.Count == 0)
            return;

        var exteriorParams = AudioParams.Default
            .WithVolume(exteriorVolDb)
            .WithMaxDistance(exteriorMaxDist);

        var exteriorStream = _audio.PlayEntity(
            specifier,
            exteriorFilter,
            tank,
            recordReplay: false,
            exteriorParams);

        if (exteriorStream is { } extVal)
            voice.ActiveStreams.Add(extVal.Entity);
    }

    private bool TryGetEligibleCrewRecipients(EntityUid tank, out HashSet<EntityUid> crewSet, out Filter filter)
    {
        crewSet = _membership.GetCrewMembers(tank);
        filter = Filter.Empty();

        if (crewSet.Count == 0)
            return false;

        var any = false;
        foreach (var member in crewSet)
        {
            if (TerminatingOrDeleted(member) || !_mobState.IsAlive(member))
                continue;

            if (!TryComp(member, out ActorComponent? actor))
                continue;

            filter.AddPlayer(actor.PlayerSession);
            any = true;
        }

        return any;
    }

    /// <summary>
    /// Внешние получатели крика с корпуса: только на карте танка, в пределах дальности,
    /// без членов экипажа этого танка (они уже слышат чистый глобальный поток).
    /// </summary>
    private Filter BuildExteriorShoutFilter(EntityUid tank, float maxDistance, HashSet<EntityUid> excludeCrew)
    {
        var filter = Filter.Empty();
        var tankXform = Transform(tank);
        var tankMap = tankXform.MapID;
        var tankPos = _transform.GetWorldPosition(tankXform);

        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { Valid: true } entity)
                continue;

            if (excludeCrew.Contains(entity) || TerminatingOrDeleted(entity))
                continue;

            if (!HasComp<GhostHearingComponent>(entity) && !_mobState.IsAlive(entity))
                continue;

            var xform = Transform(entity);
            if (xform.MapID != tankMap)
                continue;

            var dist = (_transform.GetWorldPosition(xform) - tankPos).Length();
            if (dist <= maxDistance && _examine.InRangeUnOccluded(tank, entity, maxDistance))
                filter.AddPlayer(session);
        }

        return filter;
    }

    private (float MaxDistance, float VolumeDb) GetExteriorShoutParams(EntityUid tank)
    {
        var open = TryComp(tank, out DutyTankHatchComponent? hatch) && hatch.Open;
        return open
            ? (ExteriorShoutRangeOpen, ExteriorVolumeOpenDb)
            : (ExteriorShoutRangeClosed, ExteriorVolumeClosedDb);
    }

    private TimeSpan GetClipDuration(string path)
    {
        try
        {
            var len = _audio.GetAudioLength(new ResolvedPathSpecifier(path));
            if (len > TimeSpan.Zero)
                return len;
        }
        catch (Exception)
        {
            // Файл ещё не загружен или отсутствует — используем запасное значение.
        }

        return FallbackClipDuration;
    }

    private static bool IsUtteranceActive(DutyTankCrewVoiceComponent voice, TimeSpan now)
    {
        return voice.PendingClips.Count > 0 || voice.ActiveStreams.Count > 0 || now < voice.ActiveUntil;
    }

    private void SetVoiceActiveFlag(EntityUid tank, DutyTankCrewVoiceComponent voice, bool active)
    {
        if (voice.VoiceActiveFlag == active)
            return;

        voice.VoiceActiveFlag = active;
        _interiorState.SetCrewVoiceActive(tank, active);
    }

    private static List<string> NormalizeClipPaths(IReadOnlyList<string> raw)
    {
        var list = new List<string>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var entry = raw[i];
            if (string.IsNullOrWhiteSpace(entry))
                continue;

            if (entry.StartsWith('/'))
                list.Add(entry);
            else
                list.Add(CrewAudioPrefix + entry);
        }

        return list;
    }

    #endregion

    #region Автоматические доклады

    private void OnCannonLoaded(ref DutyTankCannonLoadedEvent ev)
    {
        var voice = EnsureComp<DutyTankCrewVoiceComponent>(ev.Tank);
        if (!AutoLineClips.TryGetValue("gunner_ready", out var variants) || variants.Length == 0)
            return;

        var chosen = variants[voice.VariantCounter % variants.Length];
        if (SayAuto(ev.Tank, "gunner_ready", chosen, DutyTankVoicePriority.AutoRoutine))
            voice.VariantCounter++;
    }

    private void OnCannonLoading(ref DutyTankCannonLoadingEvent ev)
    {
        var id = MetaData(ev.Cannon).EntityPrototype?.ID;
        if (id == null)
            return;

        var line = id.Contains("APFSDS", StringComparison.Ordinal) ? "loading_ap"
            : id.Contains("HEFrag", StringComparison.Ordinal) ? "loading_he"
            : id.Contains("HEAT", StringComparison.Ordinal) ? "loading_heat"
            : null;

        if (line != null)
            SayAutoKey(ev.Tank, line, DutyTankVoicePriority.AutoRoutine);
    }

    private void OnCannonFired(ref DutyTankCannonFiredEvent ev)
    {
        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(ev.Cannon, ref ammo);
        if (ammo.Capacity > 0)
        {
            if (ammo.Count == 0)
            {
                SayAutoKey(ev.Tank, "autoloader_empty", DutyTankVoicePriority.AutoRoutine);
                return;
            }

            if (ammo.Count == 1)
            {
                SayAutoKey(ev.Tank, "autoloader_last_round", DutyTankVoicePriority.AutoRoutine);
                return;
            }
        }

        SayAutoKey(ev.Tank, "gunner_shot", DutyTankVoicePriority.AutoRoutine);
    }

    private void OnEngineState(ref DutyTankEngineStateChangedEvent ev)
    {
        if (ev.New == DutyTankEngineState.Running && ev.Old == DutyTankEngineState.Cranking)
        {
            SayAutoKey(ev.Tank, "engine_start", DutyTankVoicePriority.AutoRoutine);
            return;
        }

        if (ev.New != DutyTankEngineState.Off || ev.Old != DutyTankEngineState.Running)
            return;

        if (ev.Reason == DutyTankEngineChangeReason.Normal)
            SayAutoKey(ev.Tank, "engine_stop", DutyTankVoicePriority.AutoRoutine);
        else
            SayAutoKey(ev.Tank, "engine_stalled", DutyTankVoicePriority.Emergency);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        if (ev.Module == DutyTankModule.Engine && ev.Old <= 0f && ev.New > 0f)
        {
            SayAutoKey(ev.Tank, "engine_repaired", DutyTankVoicePriority.AutoRoutine);
            return;
        }

        var broke = ev.Old > 0f && ev.New <= 0f;
        var line = broke
            ? ev.Module switch
            {
                DutyTankModule.LeftTrack or DutyTankModule.RightTrack => "track_lost",
                DutyTankModule.Engine => "engine_stalled",
                DutyTankModule.Autoloader => "autoloader_damaged",
                DutyTankModule.TurretDrive => "stabilizer_damaged",
                DutyTankModule.Transmission => "driver_damaged",
                _ => null,
            }
            : null;

        // Конкретная поломка важнее общего «попали».
        if (line != null && SayAutoKey(ev.Tank, line, DutyTankVoicePriority.Emergency))
            return;

        if (ev.Old - ev.New >= 10f)
            SayAutoKey(ev.Tank, "weve_been_hit", DutyTankVoicePriority.Emergency);
    }

    private void OnFireChanged(ref DutyTankFireChangedEvent ev)
    {
        if (ev.OnFire)
            SayAutoKey(ev.Tank, "fire", DutyTankVoicePriority.Emergency);
        else
            SayAutoKey(ev.Tank, "fire_extinguished", DutyTankVoicePriority.AutoRoutine);
    }

    private bool SayAutoKey(EntityUid tank, string key, DutyTankVoicePriority priority)
    {
        if (!AutoLineClips.TryGetValue(key, out var clips) || clips.Length == 0)
            return false;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var chosen = clips.Length == 1 ? clips[0] : clips[voice.VariantCounter % clips.Length];
        var ok = SayAuto(tank, key, chosen, priority);
        if (ok && clips.Length > 1)
            voice.VariantCounter++;

        return ok;
    }

    private bool SayAuto(EntityUid tank, string key, string clipFile, DutyTankVoicePriority priority)
    {
        var paths = NormalizeClipPaths(new[] { clipFile });
        return TryStartUtterance(tank, key, paths, priority, isShout: false, isAuto: true);
    }

    #endregion

    #region Обновление очереди и опрос состояния

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        // 1. Обрабатываем отложенные клипы и завершение активных реплик на всех танках.
        var voiceQuery = EntityQueryEnumerator<DutyTankCrewVoiceComponent>();
        while (voiceQuery.MoveNext(out var uid, out var voice))
        {
            PruneFinishedStreams(voice);

            if (voice.PendingClips.Count > 0)
            {
                while (voice.PendingClips.Count > 0 && voice.PendingClips.Peek().PlayAt <= now)
                {
                    var (path, _) = voice.PendingClips.Dequeue();
                    if (TryGetEligibleCrewRecipients(uid, out var crewSet, out var interiorFilter))
                    {
                        PlayClipOnStreams(
                            uid,
                            voice,
                            path,
                            interiorFilter,
                            crewSet,
                            voice.ActiveIsShout,
                            voice.ActiveInteriorVolumeDb,
                            voice.ActiveExteriorVolumeDb,
                            voice.ActiveExteriorMaxDistance);
                    }
                    else
                    {
                        // Некому слушать — прерываем остаток реплики.
                        StopActiveUtterance(uid, voice, updateDuckingFlag: true);
                        break;
                    }
                }
            }

            if (voice.VoiceActiveFlag && voice.PendingClips.Count == 0 && voice.ActiveStreams.Count == 0)
            {
                voice.ActivePriority = DutyTankVoicePriority.AutoRoutine;
                voice.ActiveLineKey = null;
                voice.ActiveIsShout = false;
                voice.ActiveUntil = TimeSpan.Zero;
                SetVoiceActiveFlag(uid, voice, false);
            }
        }

        // 2. Опрос движения и корпуса для автоматических докладов.
        var driveQuery = EntityQueryEnumerator<DutyTankDriveComponent, GridVehicleMoverComponent, VehicleInteriorComponent>();
        while (driveQuery.MoveNext(out var uid, out _, out var mover, out var interior))
        {
            if (interior.Passengers.Count == 0 && _membership.GetCrewMembers(uid).Count == 0)
                continue;

            if (!TryComp(uid, out DutyTankCrewVoiceComponent? voice))
                voice = EnsureComp<DutyTankCrewVoiceComponent>(uid);

            if (now < voice.NextPoll)
                continue;

            voice.NextPoll = now + PollInterval;
            var dt = (float) PollInterval.TotalSeconds;
            var speed = mover.CurrentSpeed;
            var abs = MathF.Abs(speed);

            if (abs > 1f)
                voice.WasMoving = true;

            if (abs < 0.1f)
            {
                if (voice.WasMoving)
                {
                    voice.WasMoving = false;
                    SayAutoKey(uid, "move_stop", DutyTankVoicePriority.AutoRoutine);
                }

                voice.StandTime += dt;
            }
            else
            {
                if (abs > 0.3f && voice.StandTime >= StandBeforeMove)
                    SayAutoKey(uid, speed > 0f ? "move_forward" : "move_backward", DutyTankVoicePriority.AutoRoutine);

                voice.StandTime = 0f;
            }

            voice.LastSpeed = abs;

            CheckHull(uid, voice);
        }
    }

    private void PruneFinishedStreams(DutyTankCrewVoiceComponent voice)
    {
        if (voice.ActiveStreams.Count == 0)
            return;

        _staleStreams.Clear();
        for (var i = 0; i < voice.ActiveStreams.Count; i++)
        {
            var stream = voice.ActiveStreams[i];
            if (!Exists(stream) || (TryComp<AudioComponent>(stream, out var audio) && audio.State == AudioState.Stopped))
                _staleStreams.Add(stream);
        }

        for (var i = 0; i < _staleStreams.Count; i++)
            voice.ActiveStreams.Remove(_staleStreams[i]);
    }

    /// <summary>Реплики по целостности корпуса: пробитие брони и приказ покинуть машину.</summary>
    private void CheckHull(EntityUid tank, DutyTankCrewVoiceComponent voice)
    {
        if (!TryComp(tank, out HardpointIntegrityComponent? hull) || hull.MaxIntegrity <= 0f)
            return;

        var fraction = hull.Integrity / hull.MaxIntegrity;

        if (fraction < BailOutFraction)
        {
            if (!voice.BailOutSaid && SayAutoKey(tank, "bail_out", DutyTankVoicePriority.Emergency))
                voice.BailOutSaid = true;
        }
        else if (fraction > BailOutFraction + HullHysteresis)
        {
            voice.BailOutSaid = false;
        }

        if (fraction < ArmorBreachedFraction)
        {
            if (!voice.ArmorBreachedSaid && SayAutoKey(tank, "armor_breached", DutyTankVoicePriority.Emergency))
                voice.ArmorBreachedSaid = true;
        }
        else if (fraction > ArmorBreachedFraction + HullHysteresis)
        {
            voice.ArmorBreachedSaid = false;
        }
    }

    #endregion

    #region Очистка жизненного цикла

    private void OnVoiceShutdown(Entity<DutyTankCrewVoiceComponent> ent, ref ComponentShutdown args)
    {
        StopActiveUtterance(ent.Owner, ent.Comp, updateDuckingFlag: true);
    }

    private void OnVoiceTerminating(Entity<DutyTankCrewVoiceComponent> ent, ref EntityTerminatingEvent args)
    {
        StopActiveUtterance(ent.Owner, ent.Comp, updateDuckingFlag: true);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        var query = EntityQueryEnumerator<DutyTankCrewVoiceComponent>();
        while (query.MoveNext(out var uid, out var voice))
            StopActiveUtterance(uid, voice, updateDuckingFlag: true);
    }

    #endregion
}
