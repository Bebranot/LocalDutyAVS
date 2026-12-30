// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

[CVarDefs]
public sealed class DutyCCVars
{
    /// <summary>
    /// Включена ли динамическая фоновая музыка.
    /// </summary>
    public static readonly CVarDef<bool> DynamicAmbientMusicEnabled =
        CVarDef.Create("duty.ambient_music_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>
    /// Устаревший общий множитель; если &gt; 0, умножается на громкость каждого уровня.
    /// </summary>
    public static readonly CVarDef<float> DynamicAmbientMusicVolume =
        CVarDef.Create("duty.ambient_music_volume", 1f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<bool> DynamicAmbientMusicPeacefulDisabled =
        CVarDef.Create("duty.ambient_music_disable_peaceful", false, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<bool> DynamicAmbientMusicCombatDisabled =
        CVarDef.Create("duty.ambient_music_disable_combat", false, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeVeryGood =
        CVarDef.Create("duty.ambient_music_volume_very_good", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeGood =
        CVarDef.Create("duty.ambient_music_volume_good", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeMedium =
        CVarDef.Create("duty.ambient_music_volume_medium", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeBelowMedium =
        CVarDef.Create("duty.ambient_music_volume_below_medium", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeAwful =
        CVarDef.Create("duty.ambient_music_volume_awful", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeHpCritical =
        CVarDef.Create("duty.ambient_music_volume_hp_critical", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeMobCritical =
        CVarDef.Create("duty.ambient_music_volume_mob_critical", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeCombat =
        CVarDef.Create("duty.ambient_music_volume_combat", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeCombatLow =
        CVarDef.Create("duty.ambient_music_volume_combat_low", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> DynamicAmbientMusicVolumeDeath =
        CVarDef.Create("duty.ambient_music_volume_death", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>
    /// Громкость звука входа в крит (CritEnterSound). Как и остальные уровни — 0..1, чтобы
    /// процентный ползунок в настройках не срезал значение; «громче остальных» задаётся
    /// через <c>critEnterVolumeBoost</c> в прототипе.
    /// </summary>
    public static readonly CVarDef<float> DynamicAmbientMusicVolumeCritEnter =
        CVarDef.Create("duty.ambient_music_volume_crit_enter", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>Доп. усиление critmode-музыки (dB), поверх boost из yml.</summary>
    public static readonly CVarDef<float> DynamicAmbientMusicCritExtraBoostDb =
        CVarDef.Create("duty.ambient_music_crit_extra_boost_db", 2.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>Множитель master gain в крит. состоянии (0–1).</summary>
    public static readonly CVarDef<float> CritAudioDuckGain =
        CVarDef.Create("duty.crit_audio_duck_gain", 0.35f, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>Длительность плавного duck / восстановления (сек).</summary>
    public static readonly CVarDef<float> CritAudioDuckFadeSeconds =
        CVarDef.Create("duty.crit_audio_duck_fade_seconds", 1.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    // ── Health Phrases ────────────────────────────────────────────────────────

    /// <summary>
    /// Включена ли система реплик боли.
    /// </summary>
    public static readonly CVarDef<bool> HealthPhrasesEnabled =
        CVarDef.Create("duty.health_phrases_enabled", true, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Минимальный интервал между popup-сообщениями (секунды).
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesPopupMin =
        CVarDef.Create("duty.health_phrases_popup_min", 40f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Максимальный интервал между popup-сообщениями (секунды).
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesPopupMax =
        CVarDef.Create("duty.health_phrases_popup_max", 180f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Минимальный интервал между whisper-сообщениями (секунды).
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesWhisperMin =
        CVarDef.Create("duty.health_phrases_whisper_min", 60f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Максимальный интервал между whisper-сообщениями (секунды).
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesWhisperMax =
        CVarDef.Create("duty.health_phrases_whisper_max", 300f, CVar.ARCHIVE | CVar.REPLICATED);

    // ── Крик боли (публичный DutyHealthScream popup с тряской текста) ──────────

    /// <summary>
    /// Минимальный интервал между криками боли на критичном HP (5-10% и 0-5%), секунды.
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesCritScreamMin =
        CVarDef.Create("duty.health_phrases_crit_scream_min", 45f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Максимальный интервал между криками боли на критичном HP (5-10% и 0-5%), секунды.
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesCritScreamMax =
        CVarDef.Create("duty.health_phrases_crit_scream_max", 120f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Минимальный урон за один раз, чтобы вообще рассматривать крик от боли (порог, как EmoteOnDamage в RMC14).
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesDamageScreamThreshold =
        CVarDef.Create("duty.health_phrases_damage_scream_threshold", 10f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Шанс крика при получении урона выше порога (0-1). 1/3 — по ощущениям в игре самое то.
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesDamageScreamChance =
        CVarDef.Create("duty.health_phrases_damage_scream_chance", 1f / 3f, CVar.ARCHIVE | CVar.REPLICATED);

    /// <summary>
    /// Кулдаун между криками боли от урона на одну сущность, секунды.
    /// </summary>
    public static readonly CVarDef<float> HealthPhrasesDamageScreamCooldown =
        CVarDef.Create("duty.health_phrases_damage_scream_cooldown", 6f, CVar.ARCHIVE | CVar.REPLICATED);

    // ── Контузия (оглушение от выстрелов и взрывов) ───────────────────────────

    /// <summary>
    /// Включена ли система контузии (серверная логика: набор шкалы, импульсы, алерт).
    /// </summary>
    public static readonly CVarDef<bool> ConcussionEnabled =
        CVarDef.Create("duty.concussion_enabled", true, CVar.SERVERONLY);

    /// <summary>
    /// Включены ли визуально-звуковые эффекты контузии (затемнение экрана, звон в ушах).
    /// </summary>
    public static readonly CVarDef<bool> ConcussionEffectsEnabled =
        CVarDef.Create("duty.concussion_effects_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    // ── Сердцебиение (пресентейшн-звук пульса тела) ───────────────────────────

    /// <summary>
    /// Включён ли пассивный звук сердцебиения тела (пульс у владельца).
    /// Сервер решает (выключается сразу у всех, accessibility), но REPLICATED — чтобы
    /// клиент, который и проигрывает звук у владельца, мог его прочитать.
    /// НЕ затрагивает диагностический звук в анализаторе здоровья.
    /// </summary>
    public static readonly CVarDef<bool> HeartbeatEnabled =
        CVarDef.Create("duty.heartbeat_enabled", true, CVar.SERVER | CVar.REPLICATED);

    // ── Реалистичный бег (выносливость + замедление от ХП/брони/оружия) ─────────

    /// <summary>
    /// Включена ли система реалистичного бега: расход выносливости, замедление спринта
    /// от ХП, занятых слотов и оружия в руках. Выключение возвращает ванильный спринт.
    /// </summary>
    public static readonly CVarDef<bool> SprintEnabled =
        CVarDef.Create("duty.sprint_enabled", true, CVar.SERVER | CVar.REPLICATED);

    // ── Меню строительства ────────────────────────────────────────────

    /// <summary>
    /// Показана ли боковая панель избранного в меню строительства.
    /// Панель всё равно не показывается, пока нет ни одного доступного избранного рецепта,
    /// поэтому значение по умолчанию true: панель сама появится при первом добавлении
    /// в избранное. Ручное скрытие ставит false и переживает рестарт.
    /// </summary>
    public static readonly CVarDef<bool> ConstructionFavoritesPanelVisible =
        CVarDef.Create("duty.construction_favorites_panel", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    // ── Эффект Лазаруса ("Last Standing") ─────────────────────────────────────
    // Ручки шанса вынесены сюда, а не на LazarusComponent: компонент вешается кодом и
    // ни в одном YAML-прототипе не встречается, так что DataField'ы на нём никто не
    // переопределял. Через CVar их можно крутить вживую, без пересборки и рестарта.

    /// <summary>
    /// Включён ли эффект Лазаруса. Выключение останавливает сканирование критов —
    /// уже запущенные кинематики доигрываются.
    /// </summary>
    public static readonly CVarDef<bool> LazarusEnabled =
        CVarDef.Create("duty.lazarus_enabled", true, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Доля диапазона "крит → смерть", оставшаяся до гибели, при пересечении которой
    /// крутится бросок. 0.5 = "пройдена половина крита"; для человека (пороги 100/200)
    /// это 150 ед. урона, то есть 50 HP до гибели.
    /// </summary>
    public static readonly CVarDef<float> LazarusNearDeathThreshold =
        CVarDef.Create("duty.lazarus_near_death_threshold", 0.5f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>Нижняя граница шанса срабатывания.</summary>
    public static readonly CVarDef<float> LazarusChanceMin =
        CVarDef.Create("duty.lazarus_chance_min", 0.05f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>Верхняя граница шанса срабатывания.</summary>
    public static readonly CVarDef<float> LazarusChanceMax =
        CVarDef.Create("duty.lazarus_chance_max", 0.12f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>Кулдаун между срабатываниями в рамках одной жизни, минут.</summary>
    public static readonly CVarDef<float> LazarusCooldownMinutes =
        CVarDef.Create("duty.lazarus_cooldown_minutes", 25f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Радиус в клетках, в котором наличие другого живого игрока отменяет бросок.
    /// Лазарус — про безнадёжность: если союзник в паре шагов и может дотащить или
    /// поднять, чуда не происходит. 0 и меньше — проверка выключена.
    /// </summary>
    public static readonly CVarDef<float> LazarusNearbyPlayerRange =
        CVarDef.Create("duty.lazarus_nearby_player_range", 3f, CVar.SERVERONLY | CVar.ARCHIVE);

    // ── Меню выдачи предметов ─────────────────────────────────

    /// <summary>
    /// Максимальная дистанция выдачи в клетках для меню dutySpawnAccess.
    /// Клиент получает это число вместе со списком предметов и рисует по нём радиус.
    /// </summary>
    public static readonly CVarDef<float> SpawnMenuRange =
        CVarDef.Create("duty.spawn_menu_range", 3f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Радиус в клетках, в котором присутствие другого живого игрока запрещает выдачу.
    /// Смысл — не палиться: предмет должен появляться, когда рядом никого нет.
    /// 0 и меньше — проверка выключена.
    /// </summary>
    public static readonly CVarDef<float> SpawnMenuPrivacyRange =
        CVarDef.Create("duty.spawn_menu_privacy_range", 8f, CVar.SERVERONLY | CVar.ARCHIVE);

    // ── Пустой сервер (авто-пауза и рестарт при отсутствии игроков) ────────────

    /// <summary>
    /// Включена ли авто-пауза раунда и принудительный рестарт в лобби, когда на сервере
    /// не остаётся ни одного подключённого игрока.
    /// </summary>
    public static readonly CVarDef<bool> EmptyServerAutoRestartEnabled =
        CVarDef.Create("duty.empty_server_auto_restart_enabled", true, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Сколько секунд сервер должен простоять без единого подключённого игрока, прежде
    /// чем текущий раунд будет принудительно завершён и сервер уйдёт в лобби.
    /// По умолчанию 1500 секунд = 25 минут. Пока идёт отсчёт, карты активного раунда стоят
    /// на паузе и не тикают вхолостую; подключение любого игрока сразу снимает паузу.
    /// </summary>
    public static readonly CVarDef<float> EmptyServerAutoRestartDelaySeconds =
        CVarDef.Create("duty.empty_server_auto_restart_delay_seconds", 1500f, CVar.SERVERONLY | CVar.ARCHIVE);

    // ── Голосование при старте раунда ───────────────────────────────────────

    /// <summary>
    /// Включён ли фреймворк голосований раунд-старта (да/нет с эффектом при победе).
    /// Выключение полностью отключает функционал: голосование при старте раунда не запускается.
    /// </summary>
    public static readonly CVarDef<bool> RoundStartVoteEnabled =
        CVarDef.Create("duty.round_start_vote_enabled", true, CVar.SERVERONLY | CVar.ARCHIVE);

    // ── Окно приветствия/чейнджлога ─────────────────────────────────────────────

    /// <summary>
    /// Включено ли автоматическое окно приветствия/чейнджлога для новых и вернувшихся
    /// после рестарта игроков. Выключение полностью отключает показ (в т.ч. новичкам).
    /// </summary>
    public static readonly CVarDef<bool> WelcomeEnabled =
        CVarDef.Create("duty.welcome_enabled", false, CVar.SERVERONLY | CVar.ARCHIVE);

    // ── Discord ───────────────────────────────────────────────────────────────

    /// <summary>
    /// ID роли, которую пингует вебхук при старте раунда. Пусто — пинга нет.
    /// Аналог апстримного discord.round_end_role, но для начала раунда.
    /// </summary>
    public static readonly CVarDef<string> DiscordRoundStartRole =
        CVarDef.Create("discord.round_start_role", string.Empty, CVar.SERVERONLY);

    // ── Discord: статус сервера (живой эмбед) ──────────────────────────────────

    /// <summary>
    /// Включает автообновляемый эмбед со статусом сервера в Discord (карта, пресет, число игроков
    /// онлайн, лобби/раунд). Раз в <see cref="DiscordStatusUpdateInterval"/> секунд редактирует одно
    /// и то же сообщение, а не спамит новыми. Требует уже настроенного бота (discord.token,
    /// discord.guild_id) и непустого <see cref="DiscordStatusChannelId"/>.
    /// Канал должен существовать, а у бота — быть права Send Messages и Manage Messages в нём
    /// (Manage Messages не обязателен для самого редактирования своих сообщений, но нужен, чтобы
    /// бот мог найти и доредактировать сообщение после рестарта, если ID сообщения был потерян).
    /// </summary>
    public static readonly CVarDef<bool> DiscordStatusEnabled =
        CVarDef.Create("duty.discord_status_enabled", false, CVar.SERVERONLY);

    /// <summary>
    /// ID Discord-канала для статус-эмбеда (число, как оно копируется через "Copy Channel ID"
    /// в Discord с включённым режимом разработчика). Пусто — фича не работает, даже если включена.
    /// </summary>
    public static readonly CVarDef<string> DiscordStatusChannelId =
        CVarDef.Create("duty.discord_status_channel_id", string.Empty, CVar.SERVERONLY);

    /// <summary>
    /// Интервал обновления статус-эмбеда, секунды. Меньше 5 — обрезается до 5, чтобы случайно не
    /// зарейтлимитить бота на канале.
    /// </summary>
    public static readonly CVarDef<float> DiscordStatusUpdateInterval =
        CVarDef.Create("duty.discord_status_update_interval", 60f, CVar.SERVERONLY);

    // ── Звук при входе в игру ────────────────────────────────────────────────

    /// <summary>
    /// Проигрывать ли короткий звук при первом входе игрока в игру за сессию подключения.
    /// </summary>
    public static readonly CVarDef<bool> LoginSoundEnabled =
        CVarDef.Create("duty.login_sound_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    // ── Производительность ───────────────────────────────────────────────────

    /// <summary>
    /// Режим для слабых устройств: разом опускает тяжёлые настройки графики и звука до минимума.
    /// Работает только через существующие CVar-ы движка и контента — лаунчер ставит игрокам
    /// стоковый Robust.Client, так что на свои правки движка тут рассчитывать нельзя.
    /// </summary>
    public static readonly CVarDef<bool> LowEndMode =
        CVarDef.Create("duty.low_end_mode", false, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>
    /// Служебный: значения настроек игрока до включения <see cref="LowEndMode"/>, чтобы выключение
    /// вернуло всё как было. Непустая строка означает «пресет сейчас применён». Должен переживать
    /// рестарт клиента — иначе, выйдя из игры с включённым режимом, игрок потерял бы свои настройки.
    /// </summary>
    public static readonly CVarDef<string> LowEndModeSaved =
        CVarDef.Create("duty.low_end_mode_saved", string.Empty, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>
    /// Уровни логирования по каналам для консоли сервера: <c>канал=Уровень;канал=Уровень</c>.
    /// По умолчанию глушим запросы лаунчера к статусу сервера и раздачу ACZ (<c>statushost</c>) —
    /// они пишут Info на каждое обновление списка серверов и забивают консоль.
    /// См. <c>DutyLogLevels</c>.
    /// </summary>
    public static readonly CVarDef<string> LogLevels =
        CVarDef.Create("duty.log_levels", "statushost=Warning", CVar.ARCHIVE | CVar.SERVERONLY);

    // ── Баллистика (бронепробитие пуль и травмы от калибра) ───────────────────

    /// <summary>
    /// Множитель бронепробития всех пуль (DutyBallisticsComponent.ArmorPenetration). 0 — пробитие
    /// выключено, броня работает как в ванилле. Нужен, чтобы подкрутить баланс на живом сервере
    /// без правки прототипов и рестарта.
    /// </summary>
    public static readonly CVarDef<float> BallisticsPenetrationScale =
        CVarDef.Create("duty.ballistics_penetration_scale", 1f, CVar.SERVERONLY);

    /// <summary>
    /// Множитель баллистических бонусов травм (прибавка к шансу артерии и шанс перелома от пули).
    /// 0 — пули травмируют только по общим формулам TraumaRollSystem.
    /// </summary>
    public static readonly CVarDef<float> BallisticsTraumaScale =
        CVarDef.Create("duty.ballistics_trauma_scale", 1f, CVar.SERVERONLY);

    // ── Отдача и разброс ─────────────────────────────────────────────────────

    /// <summary>
    /// Общий множитель отдачи камеры у стрелка. Серверный и реплицируемый: игрок его не меняет —
    /// отдача одинакова для всех (ползунок тряски из настроек убран намеренно). Подкручивать на живом
    /// сервере, если в игре окажется слабо/сильно.
    /// </summary>
    public static readonly CVarDef<float> RecoilCameraScale =
        CVarDef.Create("duty.recoil_camera_scale", 1f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Общий множитель разброса всего огнестрела (MinAngle/MaxAngle/AngleIncrease после всех
    /// модификаторов). Разброс задан у каждого ствола свой, поэтому крутим его множителем, а не
    /// правкой сотен прототипов. 0.6 оказалось слишком точно («стрельба в точку»), поэтому 1.2.
    /// Реплицируется — клиентский оверлей разброса совпадает с сервером.
    /// </summary>
    public static readonly CVarDef<float> GunSpreadMultiplier =
        CVarDef.Create("duty.gun_spread_multiplier", 1.2f, CVar.SERVER | CVar.REPLICATED);

    // ── Меню станков (автолат, техфабы) ──────────────────────────────────────

    /// <summary>
    /// Размер окна станка, который игрок выставил руками. Запоминается при закрытии окна,
    /// общий для всех станков — у них одно меню. Имена сменены вместе с размером по умолчанию,
    /// чтобы новый размер применился и у тех, кто уже растягивал окно.
    /// </summary>
    public static readonly CVarDef<float> LatheUiWidth =
        CVarDef.Create("duty.lathe_window_width", 1280f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> LatheUiHeight =
        CVarDef.Create("duty.lathe_window_height", 760f, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>
    /// Показывать панель киберсистемы (модули, нейронагрузка) у носителя киберимплантов.
    /// </summary>
    public static readonly CVarDef<bool> CyberHudEnabled =
        CVarDef.Create("duty.cyber_hud_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>
    /// Не класть PDB (отладочные символы) Content.Client/Content.Shared в архив контента, который
    /// игроки качают через ACZ. В Debug-сборке это ~27 МБ несжатых данных, которые меняются на каждой
    /// пересборке и потому перекачиваются при каждом обновлении. Клиенту они нужны только для номеров
    /// строк в стектрейсах его собственного лога. Смена значения применяется после рестарта сервера.
    /// </summary>
    public static readonly CVarDef<bool> AczStripPdb =
        CVarDef.Create("duty.acz_strip_pdb", true, CVar.ARCHIVE | CVar.SERVERONLY);

    // ── Полевая артиллерия / миномёты СВО ─────────────────────────────────────

    /// <summary>
    /// Глобальный переключатель полевой артиллерии/миномётов на картах СВО (SVOPMC / SVOPMCV2).
    /// Реплицируется, чтобы UI расчёта сразу видел текущую фазу ивента.
    /// </summary>
    public static readonly CVarDef<bool> SvopmcArtilleryEnabled =
        CVarDef.Create("duty.svopmc_artillery_enabled", true, CVar.SERVER | CVar.REPLICATED);
}
