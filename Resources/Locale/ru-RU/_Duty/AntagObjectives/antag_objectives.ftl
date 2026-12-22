cmd-dutymissiond-desc = Открывает панель заданий антагонистов.
cmd-dutymissiond-help = Использование: dutymissiond [ckey]
cmd-dutymissiond-hint = <ckey игрока>
cmd-dutymissiond-invalid-args = Нужен не больше чем один аргумент — ckey игрока.
cmd-dutymissiond-player-not-found = Игрок «{ $ckey }» не найден.

duty-objective-issuer-admin = Особое поручение
ent-DutyCustomObjective = Особое поручение
    .desc = Задание, выданное администрацией.

duty-objpanel-title = Задания антагонистов
duty-objpanel-players = Игроки
duty-objpanel-search = Поиск по ckey или имени…
duty-objpanel-only-antags = Только антагонисты
duty-objpanel-objectives-count = { $count ->
    [one] { $count } цель
    [few] { $count } цели
   *[other] { $count } целей
}
duty-objpanel-offline = не в сети
duty-objpanel-no-role = без антаг-роли
duty-objpanel-header = { $name } (ckey: { $ckey })
duty-objpanel-alive = жив
duty-objpanel-dead = мёртв
duty-objpanel-refresh = Обновить
duty-objpanel-select-player = Выберите игрока слева.
duty-objpanel-no-mind = У игрока нет разума — выдавать цели некому.
duty-objpanel-no-objectives = Целей нет.
duty-objpanel-target-label = { $name } · { $job }
duty-objpanel-target = Жертва: { $name }
duty-objpanel-target-unknown = не задана
duty-objpanel-change-target = Сменить жертву…
duty-objpanel-progress-broken = прогресс не считается
duty-objpanel-forced-done = ВЫПОЛНЕНО (вручную)
duty-objpanel-forced-failed = ПРОВАЛЕНО (вручную)
duty-objpanel-custom-badge = своё
duty-objpanel-mark-done = Выполнено
duty-objpanel-mark-failed = Провалено
duty-objpanel-mark-auto = Авто
duty-objpanel-mark-auto-tooltip = Снять ручную отметку — прогресс снова считает игра.
duty-objpanel-edit = Изменить
duty-objpanel-remove = Удалить
duty-objpanel-remove-confirm = Точно?
duty-objpanel-add-title = Добавить цель
duty-objpanel-mode-proto = Из списка
duty-objpanel-mode-custom = Своё задание
duty-objpanel-proto-filter = Фильтр по id или названию…
duty-objpanel-custom-title = Название
duty-objpanel-custom-desc = Описание
duty-objpanel-notify = Оповестить игрока
duty-objpanel-add = Добавить
duty-objpanel-save = Сохранить
duty-objpanel-cancel = Отмена
duty-objpanel-editing = Редактирование: { $title }
