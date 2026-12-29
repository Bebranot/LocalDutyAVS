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
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Duty.Tank;

/// <summary>
/// Единственный голосовой канал экипажа на танк. Никогда не накладывает две реплики друг на друга:
/// новая реплика с достаточным приоритетом останавливает все активные потоки (внутренний и внешний)
/// и очищает очередь отложенных клипов. Подбирает дубли по тональному состоянию танка из
/// <see cref="DutyTankCombatStateSystem"/> без смешивания состояний и без повтора одного дубля подряд.
/// </summary>
public sealed partial class DutyTankCrewVoiceSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ExamineSystem _examine = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedDutyTankCrewSystem _crew = default!;
    [Dependency] private DutyTankCrewMembershipSystem _membership = default!;
    [Dependency] private DutyTankCombatStateSystem _combatState = default!;
    [Dependency] private DutyTankInteriorStateSystem _interiorState = default!;

    public const string CrewAudioPrefix = "/Audio/_Duty/T90M/Crew/";

    /// <summary>Дальность слышимости крика снаружи танка при закрытом и открытом люке.</summary>
    public const float ExteriorShoutRangeClosed = 4f;
    public const float ExteriorShoutRangeOpen = 8f;

    /// <summary>Усиление внутри салона (голос читается поверх приглушённых петель и механики).</summary>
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
    private static readonly TimeSpan WoundedReportCooldown = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.25);

    /// <summary>Минимальный урон за событие, чтобы сообщить о ранении члена экипажа.</summary>
    private const float CrewWoundedDamageThreshold = 10f;

    /// <summary>Тронулись после такой стоянки — экипаж комментирует.</summary>
    private const float StandBeforeMove = 3f;

    /// <summary>Доля целостности корпуса, ниже которой «броня пробита» и «покинуть машину».</summary>
    private const float ArmorBreachedFraction = 0.5f;
    private const float BailOutFraction = 0.15f;
    private const float HullHysteresis = 0.1f;

    private static DutyTankToneClips TonePool(
        string[]? regular = null,
        string[]? combat = null,
        string[]? panic = null)
    {
        var pool = new DutyTankToneClips();
        if (regular != null)
        {
            foreach (var clip in regular)
                pool.Regular.Add(new DutyTankVoiceVariant(clip));
        }
        if (combat != null)
        {
            foreach (var clip in combat)
                pool.Combat.Add(new DutyTankVoiceVariant(clip));
        }
        if (panic != null)
        {
            foreach (var clip in panic)
                pool.Panic.Add(new DutyTankVoiceVariant(clip));
        }
        return pool;
    }

    // Пулы автоматических докладов: строго разделены по эмоциональному состоянию и голосу диктора (BTR, кроме
    // разделённых 200/300 раненый/убитый, где в GHPC есть только голос Yev).
    private static readonly Dictionary<string, DutyTankToneClips> AutoTonePools = new(StringComparer.Ordinal)
    {
        ["mark_range_100"] = TonePool(
            regular: new[] { "mark_range_regular_100.ogg" },
            combat: new[] { "mark_range_combat_100.ogg" },
            panic: new[] { "mark_range_panic_100.ogg" }),

        // Загрузка: на старте только «Заряжай!» (без преждевременного «Готово!»).
        ["load_start"] = TonePool(
            regular: new[] { "auto_load_start_regular_01.ogg", "auto_load_start_regular_02.ogg" },
            combat: new[] { "auto_load_start_combat_01.ogg", "auto_load_start_combat_02.ogg" },
            panic: new[] { "auto_load_start_panic_01.ogg", "auto_load_start_panic_02.ogg" }),

        // Завершение смены типа: «<снаряд>, готово!» (строго один раз по подтверждённому CycleId).
        ["loaded_ap"] = TonePool(
            regular: new[] { "auto_loaded_ap_regular_01.ogg", "auto_loaded_ap_regular_02.ogg", "auto_loaded_ap_regular_03.ogg" },
            combat: new[] { "auto_loaded_ap_combat_01.ogg", "auto_loaded_ap_combat_02.ogg", "auto_loaded_ap_combat_03.ogg" },
            panic: new[] { "auto_loaded_ap_panic_01.ogg", "auto_loaded_ap_panic_02.ogg", "auto_loaded_ap_panic_03.ogg" }),
        ["loaded_heat"] = TonePool(
            regular: new[] { "auto_loaded_heat_regular_01.ogg", "auto_loaded_heat_regular_02.ogg" },
            combat: new[] { "auto_loaded_heat_combat_01.ogg", "auto_loaded_heat_combat_02.ogg", "auto_loaded_heat_combat_03.ogg" },
            panic: new[] { "auto_loaded_heat_panic_01.ogg", "auto_loaded_heat_panic_02.ogg" }),
        ["loaded_he"] = TonePool(
            regular: new[] { "auto_loaded_he_regular_01.ogg", "auto_loaded_he_regular_02.ogg" },
            combat: new[] { "auto_loaded_he_combat_01.ogg", "auto_loaded_he_combat_02.ogg" },
            panic: new[] { "auto_loaded_he_panic_01.ogg", "auto_loaded_he_panic_02.ogg" }),
        ["loaded_hef"] = TonePool(
            regular: new[] { "auto_loaded_hef_regular_01.ogg", "auto_loaded_hef_regular_02.ogg" },
            combat: new[] { "auto_loaded_hef_combat_01.ogg", "auto_loaded_hef_combat_02.ogg" },
            panic: new[] { "auto_loaded_hef_panic_01.ogg", "auto_loaded_hef_panic_02.ogg" }),

        // Завершение досыла того же типа (отдельный пул от ручной реплики наводчика G_Ready_Up).
        ["loader_ready"] = TonePool(
            regular: new[] { "auto_loader_ready_regular_01.ogg", "auto_loader_ready_regular_02.ogg" },
            combat: new[] { "auto_loader_ready_combat_01.ogg", "auto_loader_ready_combat_02.ogg" },
            panic: new[] { "auto_loader_ready_panic_01.ogg", "auto_loader_ready_panic_02.ogg" }),

        ["gunner_shot"] = TonePool(
            regular: new[] { "auto_gunner_shot_regular_01.ogg", "auto_gunner_shot_regular_02.ogg" },
            combat: new[] { "auto_gunner_shot_01.ogg", "auto_gunner_shot_02.ogg" },
            panic: new[] { "auto_gunner_shot_panic_01.ogg", "auto_gunner_shot_panic_02.ogg" }),
        ["autoloader_empty"] = TonePool(
            regular: new[] { "auto_autoloader_empty_regular_01.ogg", "auto_autoloader_empty_regular_02.ogg" },
            combat: new[] { "auto_autoloader_empty_01.ogg", "auto_autoloader_empty_02.ogg" },
            panic: new[] { "auto_autoloader_empty_panic_01.ogg", "auto_autoloader_empty_panic_02.ogg" }),
        ["autoloader_last_round"] = TonePool(
            regular: new[] { "auto_autoloader_last_round_regular_01.ogg", "auto_autoloader_last_round_regular_02.ogg" },
            combat: new[] { "auto_autoloader_last_round_01.ogg", "auto_autoloader_last_round_02.ogg" },
            panic: new[] { "auto_autoloader_last_round_panic_01.ogg", "auto_autoloader_last_round_panic_02.ogg" }),

        ["engine_stalled"] = TonePool(
            combat: new[] { "auto_engine_down_01.ogg", "auto_engine_down_02.ogg", "auto_engine_down_combat_03.ogg", "auto_engine_down_combat_04.ogg" },
            panic: new[] { "auto_engine_down_panic_01.ogg", "auto_engine_down_panic_02.ogg", "auto_engine_down_panic_03.ogg" }),
        ["track_lost"] = TonePool(
            regular: new[] { "auto_track_lost_regular_01.ogg", "auto_track_lost_regular_02.ogg" },
            combat: new[] { "auto_track_lost_01.ogg", "auto_track_lost_02.ogg", "auto_track_lost_combat_03.ogg" },
            panic: new[] { "auto_track_lost_panic_01.ogg", "auto_track_lost_panic_02.ogg", "auto_track_lost_panic_03.ogg" }),
        ["stabilizer_damaged"] = TonePool(
            combat: new[] { "auto_fcs_down_01.ogg", "auto_fcs_down_02.ogg", "auto_fcs_down_03.ogg", "auto_fcs_down_04.ogg" }),
        ["weve_been_hit"] = TonePool(
            regular: new[] { "auto_taking_fire_regular_01.ogg", "auto_taking_fire_regular_02.ogg" },
            combat: new[] { "auto_taking_fire_01.ogg", "auto_taking_fire_02.ogg", "auto_taking_fire_combat_03.ogg" },
            panic: new[] { "auto_taking_fire_panic_01.ogg", "auto_taking_fire_panic_02.ogg" }),
        ["armor_breached"] = TonePool(
            panic: new[] { "auto_taking_fire_panic_01.ogg", "auto_taking_fire_panic_02.ogg" }),
        ["fire"] = TonePool(
            panic: new[] { "auto_on_fire_01.ogg" }),
        ["bail_out"] = TonePool(
            panic: new[] { "auto_bail_out_01.ogg" }),

        // Потери экипажа: точное разделение раненый (300) vs убитый (200) vs критическое состояние.
        ["crew_wounded"] = TonePool(
            combat: new[] { "auto_crew_wounded_yev_01.ogg" }),
        ["crew_killed"] = TonePool(
            panic: new[] { "auto_crew_killed_yev_01.ogg" }),
        ["crew_casualty_crit"] = TonePool(
            combat: new[] { "auto_crew_casualty_combat_01.ogg", "auto_crew_casualty_combat_02.ogg" },
            panic: new[] { "auto_crew_casualty_panic_01.ogg" }),

        // Движение: в спокойном состоянии Regular, в бою/панике — более резкие команды BTR.
        ["move_forward"] = TonePool(
            regular: new[] { "auto_move_forward_01.ogg" },
            combat: new[] { "cmd_move_forward_01.ogg", "cmd_move_forward_combat_02.ogg" },
            panic: new[] { "cmd_move_forward_panic_01.ogg" }),
        ["move_backward"] = TonePool(
            regular: new[] { "auto_move_backward_01.ogg" },
            combat: new[] { "cmd_move_reverse_01.ogg", "cmd_move_reverse_combat_02.ogg" },
            panic: new[] { "cmd_move_reverse_panic_01.ogg" }),
        ["move_stop"] = TonePool(
            regular: new[] { "auto_move_stop_01.ogg" },
            combat: new[] { "cmd_move_stop_01.ogg", "cmd_move_stop_combat_02.ogg" },
            panic: new[] { "cmd_move_stop_panic_01.ogg" }),
    };

    private readonly List<EntityUid> _staleStreams = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<DutyTankEngineStateChangedEvent>(OnEngineState);
        SubscribeLocalEvent<DutyTankModuleChangedEvent>(OnModuleChanged);
        SubscribeLocalEvent<DutyTankFireChangedEvent>(OnFireChanged);
        SubscribeLocalEvent<DutyTankCannonLoadingEvent>(OnCannonLoading);
        SubscribeLocalEvent<DutyTankCannonLoadedEvent>(OnCannonLoaded);
        SubscribeLocalEvent<DutyTankCannonLoadCancelledEvent>(OnCannonLoadCancelled);
        SubscribeLocalEvent<DutyTankCannonFiredEvent>(OnCannonFired);

        SubscribeLocalEvent<VehicleInteriorOccupantComponent, MobStateChangedEvent>(OnCrewMobStateChanged);
#pragma warning disable CS0618
        SubscribeLocalEvent<VehicleInteriorOccupantComponent, DamageChangedEvent>(OnCrewDamageChanged);
#pragma warning restore CS0618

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
        if (!AutoTonePools.TryGetValue("mark_range_100", out var pool))
            return false;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var variants = pool.TryGetVariants(tone, out var resolvedTone);
        if (variants == null || variants.Count == 0)
            return false;

        var variant = PickVariantNoRepeat(voice, $"auto:mark_range_100:{resolvedTone}", variants);
        var paths = NormalizeClipPaths(variant.Clips);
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
    /// Выбирает клипы для ручной фразы по текущему тону танка (с учётом <see cref="DutyTankPhrasePrototype.ForceMinTone"/>,
    /// детерминированного отката и исключения повтора одного дубля подряд).
    /// </summary>
    public IReadOnlyList<string> SelectPhraseClips(
        EntityUid tank,
        DutyTankPhrasePrototype proto,
        DutyTankMarkTone tankTone,
        out DutyTankMarkTone resolvedTone)
    {
        var variants = proto.GetVariantsForTone(tankTone, out resolvedTone);
        if (variants.Count == 0)
            return Array.Empty<string>();

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var poolKey = $"phrase:{proto.ID}:{resolvedTone}";
        var variant = PickVariantNoRepeat(voice, poolKey, variants);
        return variant.Clips;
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

    private DutyTankVoiceVariant PickVariantNoRepeat(
        DutyTankCrewVoiceComponent voice,
        string poolKey,
        IReadOnlyList<DutyTankVoiceVariant> variants)
    {
        if (variants.Count == 1)
            return variants[0];

        var index = _random.Next(variants.Count);
        if (voice.LastVariantByPool.TryGetValue(poolKey, out var lastIndex) && index == lastIndex)
            index = (index + 1 + _random.Next(variants.Count - 1)) % variants.Count;

        voice.LastVariantByPool[poolKey] = index;
        return variants[index];
    }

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
                    return false;
                case DutyTankVoicePriority.Interactive:
                    if (voice.ActivePriority == DutyTankVoicePriority.Emergency)
                        return false;
                    break;
                case DutyTankVoicePriority.Emergency:
                    break;
            }
        }

        StopActiveUtterance(tank, voice, updateDuckingFlag: false);

        var (exteriorMaxDist, exteriorVolDb) = GetExteriorShoutParams(tank);

        voice.UtteranceId++;
        voice.ActivePriority = priority;
        voice.ActiveLineKey = lineKey;
        voice.ActiveIsShout = isShout;
        voice.ActiveInteriorVolumeDb = InteriorVolumeDb;
        voice.ActiveExteriorVolumeDb = exteriorVolDb;
        voice.ActiveExteriorMaxDistance = exteriorMaxDist;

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

    private void OnCannonLoading(ref DutyTankCannonLoadingEvent ev)
    {
        if (TerminatingOrDeleted(ev.Tank))
            return;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(ev.Tank);
        voice.ActiveLoadCycleId = ev.CycleId;
        voice.ActiveLoadCannon = ev.Cannon;
        voice.ActiveLoadIsTypeChange = ev.IsTypeChange;
        voice.ActiveLoadAmmoKey = GetAmmoKey(ev.Cannon);

        // На старте смены типа звучит только «Заряжай!» без преждевременного «Готово!».
        if (ev.IsTypeChange)
            SayAutoKey(ev.Tank, "load_start", DutyTankVoicePriority.AutoRoutine);
    }

    private void OnCannonLoadCancelled(ref DutyTankCannonLoadCancelledEvent ev)
    {
        if (TerminatingOrDeleted(ev.Tank) || !TryComp(ev.Tank, out DutyTankCrewVoiceComponent? voice))
            return;

        if (ev.CycleId == 0 || ev.CycleId == voice.ActiveLoadCycleId)
        {
            voice.ActiveLoadCycleId = 0;
            voice.ActiveLoadCannon = null;
            voice.ActiveLoadIsTypeChange = false;
            voice.ActiveLoadAmmoKey = null;
        }
    }

    private void OnCannonLoaded(ref DutyTankCannonLoadedEvent ev)
    {
        if (TerminatingOrDeleted(ev.Tank) || TerminatingOrDeleted(ev.Cannon))
            return;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(ev.Tank);

        // Строгая защита от дубликатов и устаревших циклов автомата заряжания.
        if (ev.CycleId > 0)
        {
            if (ev.CycleId == voice.LastReadyCycleId)
                return;

            if (voice.ActiveLoadCycleId != 0 && ev.CycleId != voice.ActiveLoadCycleId)
                return;

            voice.LastReadyCycleId = ev.CycleId;
        }

        var isTypeChange = (ev.CycleId != 0 && voice.ActiveLoadCycleId == ev.CycleId)
            ? voice.ActiveLoadIsTypeChange
            : false;
        var ammoKey = (ev.CycleId != 0 && voice.ActiveLoadCycleId == ev.CycleId)
            ? voice.ActiveLoadAmmoKey
            : GetAmmoKey(ev.Cannon);

        voice.ActiveLoadCycleId = 0;
        voice.ActiveLoadCannon = null;
        voice.ActiveLoadIsTypeChange = false;
        voice.ActiveLoadAmmoKey = null;

        // Строго один доклад готовности: при смене типа — с названием снаряда («<снаряд>, готово!»),
        // при обычном досыле — «Готово!» (отдельный пул загрузчика).
        if (isTypeChange && ammoKey != null)
        {
            var specificKey = $"loaded_{ammoKey}";
            if (AutoTonePools.ContainsKey(specificKey))
            {
                SayAutoKey(ev.Tank, specificKey, DutyTankVoicePriority.AutoRoutine);
                return;
            }
        }

        SayAutoKey(ev.Tank, "loader_ready", DutyTankVoicePriority.AutoRoutine);
    }

    private string? GetAmmoKey(EntityUid cannon)
    {
        var id = MetaData(cannon).EntityPrototype?.ID;
        if (id == null)
            return null;

        if (id.Contains("APFSDS", StringComparison.OrdinalIgnoreCase))
            return "ap";
        if (id.Contains("HEAT", StringComparison.OrdinalIgnoreCase))
            return "heat";
        if (id.Contains("HEFrag", StringComparison.OrdinalIgnoreCase))
            return "hef";
        if (id.Contains("HE", StringComparison.OrdinalIgnoreCase))
            return "he";

        return null;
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
        if (ev.New != DutyTankEngineState.Off || ev.Old != DutyTankEngineState.Running)
            return;

        if (ev.Reason != DutyTankEngineChangeReason.Normal)
            SayAutoKey(ev.Tank, "engine_stalled", DutyTankVoicePriority.Emergency);
    }

    private void OnModuleChanged(ref DutyTankModuleChangedEvent ev)
    {
        var broke = ev.Old > 0f && ev.New <= 0f;
        var line = broke
            ? ev.Module switch
            {
                DutyTankModule.LeftTrack or DutyTankModule.RightTrack => "track_lost",
                DutyTankModule.Engine => "engine_stalled",
                DutyTankModule.TurretDrive => "stabilizer_damaged",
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
    }

    private void OnCrewMobStateChanged(Entity<VehicleInteriorOccupantComponent> ent, ref MobStateChangedEvent ev)
    {
        if (TerminatingOrDeleted(ent.Owner) || !_crew.TryGetCrewTank(ent.Owner, out var tank) || TerminatingOrDeleted(tank))
            return;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        if (voice.LastCrewMobState.TryGetValue(ent.Owner, out var prevState) && prevState == ev.NewMobState)
            return;

        voice.LastCrewMobState[ent.Owner] = ev.NewMobState;

        switch (ev.NewMobState)
        {
            case MobState.Dead:
                _combatState.RecordCrewCasualty(tank, fatalOrCritical: true);
                SayAutoKey(tank, "crew_killed", DutyTankVoicePriority.Emergency);
                break;

            case MobState.Critical:
                _combatState.RecordCrewCasualty(tank, fatalOrCritical: true);
                SayAutoKey(tank, "crew_casualty_crit", DutyTankVoicePriority.Emergency);
                break;

            case MobState.Alive:
                voice.LastCrewMobState.Remove(ent.Owner);
                break;
        }
    }

#pragma warning disable CS0618
    private void OnCrewDamageChanged(Entity<VehicleInteriorOccupantComponent> ent, ref DamageChangedEvent ev)
#pragma warning restore CS0618
    {
        if (!ev.DamageIncreased || ev.DamageDelta == null)
            return;

        if (ev.DamageDelta.GetTotal().Float() < CrewWoundedDamageThreshold)
            return;

        var victim = ent.Owner;
        if (TerminatingOrDeleted(victim) || !_mobState.IsAlive(victim))
            return;

        if (!_crew.TryGetCrewTank(victim, out var tank) || TerminatingOrDeleted(tank))
            return;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var now = _timing.CurTime;
        if (voice.LastCrewWoundedReport.TryGetValue(victim, out var last) && now - last < WoundedReportCooldown)
            return;

        voice.LastCrewWoundedReport[victim] = now;
        _combatState.RecordCrewCasualty(tank, fatalOrCritical: false, now);
        SayAutoKey(tank, "crew_wounded", DutyTankVoicePriority.Emergency);
    }

    private bool SayAutoKey(EntityUid tank, string key, DutyTankVoicePriority priority)
    {
        if (!AutoTonePools.TryGetValue(key, out var pool) || !pool.HasAny)
            return false;

        var tone = _combatState.EvaluateState(tank);
        var variants = pool.TryGetVariants(tone, out var resolvedTone);
        if (variants == null || variants.Count == 0)
            return false;

        var voice = EnsureComp<DutyTankCrewVoiceComponent>(tank);
        var variant = PickVariantNoRepeat(voice, $"auto:{key}:{resolvedTone}", variants);
        var paths = NormalizeClipPaths(variant.Clips);
        if (paths.Count == 0)
            return false;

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
        {
            StopActiveUtterance(uid, voice, updateDuckingFlag: true);
            voice.LastVariantByPool.Clear();
            voice.LastCrewMobState.Clear();
            voice.LastCrewWoundedReport.Clear();
            voice.ActiveLoadCycleId = 0;
            voice.ActiveLoadCannon = null;
            voice.ActiveLoadIsTypeChange = false;
            voice.ActiveLoadAmmoKey = null;
            voice.LastReadyCycleId = 0;
        }
    }

    #endregion
}
