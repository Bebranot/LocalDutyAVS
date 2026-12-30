# === Полевой миномёт (UI) ===
duty-svo-mortar-ui-title = Миномётный расчёт — управление наведением
duty-svo-mortar-ui-status-label = Состояние:
duty-svo-mortar-ui-status-ready = Готов к стрельбе
duty-svo-mortar-ui-status-empty = Не заряжен
duty-svo-mortar-ui-status-loading = Идёт заряжание…
duty-svo-mortar-ui-status-firing = Выполняется выстрел…
duty-svo-mortar-ui-status-cooldown = Перезарядка ствола ({ $seconds } с)
duty-svo-mortar-ui-status-aiming = Наведение на цель…
duty-svo-mortar-ui-status-disabled = Артиллерия отключена организатором

duty-svo-mortar-ui-loaded-shell-label = Снаряд в стволе:
duty-svo-mortar-ui-loaded-shell-none = Нет
duty-svo-mortar-ui-target-section = Координаты цели
duty-svo-mortar-ui-target-x = Цель X:
duty-svo-mortar-ui-target-y = Цель Y:
duty-svo-mortar-ui-dial-section = Поправка (прицел)
duty-svo-mortar-ui-dial-x = Поправка X:
duty-svo-mortar-ui-dial-y = Поправка Y:
duty-svo-mortar-ui-offset-readout = Итоговая точка: X { $x }, Y { $y }
duty-svo-mortar-ui-range-readout = Дальность: { $range } м (допуск: { $min }–{ $max } м)
duty-svo-mortar-ui-azimuth-readout = Азимут: { $azimuth }°
duty-svo-mortar-ui-flight-time-readout = Расчётное время полёта: { $seconds } с
duty-svo-mortar-ui-current-pos = Позиция миномёта: X { $x }, Y { $y }

duty-svo-mortar-ui-btn-set-target = Задать цель
duty-svo-mortar-ui-btn-dial = Применить поправку
duty-svo-mortar-ui-btn-fire = Огонь!
duty-svo-mortar-ui-btn-unload = Разрядить
duty-svo-mortar-ui-btn-close = Закрыть

# === Контекстные действия и осмотр ===
duty-svo-mortar-verb-pack-up = Свернуть миномёт
duty-svo-mortar-verb-deploy = Развернуть миномёт
duty-svo-mortar-verb-unload = Разрядить миномёт
duty-svo-mortar-verb-open-ui = Панель наведения

duty-svo-mortar-examine-deployed = Миномёт развёрнут и готов к работе.
duty-svo-mortar-examine-loaded = В стволе заряжен снаряд: { $shell }.
duty-svo-mortar-examine-empty = Ствол пуст.
duty-svo-mortar-examine-target = Текущие координаты цели: X { $x }, Y { $y } (поправка: { $dx }, { $dy }).

# === Уведомления и ошибки ===
duty-svo-mortar-deployed = Вы развернули миномёт.
duty-svo-mortar-packed = Вы свернули миномёт в походное положение.
duty-svo-mortar-deploy-failed-roof = Невозможно развернуть миномёт под крышей или в тесном помещении.
duty-svo-mortar-deploy-failed-blocked = Здесь недостаточно места для развёртывания миномёта.
duty-svo-mortar-deploy-failed-tile = На этой поверхности невозможно закрепить опорную плиту.
duty-svo-mortar-pack-failed-loaded = Сначала разрядите миномёт, прежде чем его сворачивать.
duty-svo-mortar-pack-failed-firing = Нельзя свернуть миномёт во время выстрела.

duty-svo-mortar-loading-start = Вы заряжаете { $shell } в ствол…
duty-svo-mortar-loading-complete = Снаряд { $shell } заряжен.
duty-svo-mortar-unloaded = Вы извлекли { $shell } из ствола.
duty-svo-mortar-already-loaded = В стволе уже есть снаряд.
duty-svo-mortar-shell-incompatible = Этот боеприпас не подходит к данному миномёту.
duty-svo-mortar-empty = В стволе нет снаряда.
duty-svo-mortar-no-target = Сначала задайте координаты цели.
duty-svo-mortar-target-set = Координаты цели обновлены: X { $x }, Y { $y }.
duty-svo-mortar-dial-set = Введена поправка: dX { $dx }, dY { $dy }.
duty-svo-mortar-invalid-coords = Некорректные координаты. Введите целые числа.
duty-svo-mortar-busy = Миномёт сейчас занят.

duty-svo-mortar-fired = Выстрел! Расчётное время подлёта: { $seconds } с.
duty-svo-mortar-shot-cancelled = Полёт снаряда отменён.
duty-svo-mortar-stale-target = Данные цели устарели. Введите координаты заново.
duty-svo-mortar-no-los = Нет прямой видимости для наведения.
duty-svo-mortar-cooldown-active = Ствол ещё не готов к следующему выстрелу ({ $seconds } с).

duty-svo-mortar-out-of-range-min = Цель слишком близко! Минимальная дальность: { $min } м (сейчас: { $range } м).
duty-svo-mortar-out-of-range-max = Цель слишком далеко! Максимальная дальность: { $max } м (сейчас: { $range } м).
duty-svo-mortar-outside-map = Указанные координаты находятся за пределами игровой карты.
duty-svo-mortar-protected-west = Стрельба запрещена: защищённая зона лагеря «Молотоглавы» (запад).
duty-svo-mortar-protected-east = Стрельба запрещена: защищённая зона лагеря «Солнцепёк» (восток).
duty-svo-mortar-protected-zone = Стрельба по защищённой зоне базы запрещена.
duty-svo-mortar-disabled = Артиллерия сейчас отключена организатором события.

# === Дальномер / лазерный целеуказатель ===
duty-svo-rangefinder-ui-title = Дальномер / целеуказатель
duty-svo-rangefinder-ui-coords = Координаты цели: X { $x }, Y { $y }
duty-svo-rangefinder-ui-coords-none = Координаты цели: не замерены
duty-svo-rangefinder-ui-distance = Дистанция: { $distance } м
duty-svo-rangefinder-ui-azimuth = Азимут: { $azimuth }°
duty-svo-rangefinder-ui-relayed-hint = Передайте координаты и поправки миномётному расчёту по рации.
duty-svo-rangefinder-ui-copied-hint = Координаты зафиксированы — можно передать расчёту.
duty-svo-rangefinder-ui-btn-clear = Сбросить замер
duty-svo-rangefinder-ui-btn-close = Закрыть

duty-svo-rangefinder-measured = Замер: X { $x }, Y { $y } | Дистанция { $distance } м | Азимут { $azimuth }°.
duty-svo-rangefinder-copied = Координаты X { $x }, Y { $y } скопированы для передачи расчёту.
duty-svo-rangefinder-cleared = Текущий замер сброшен.
duty-svo-rangefinder-no-los = Нет прямой видимости до цели.
duty-svo-rangefinder-out-of-range = Цель вне дальности действия дальномера (макс. { $max } м).
duty-svo-rangefinder-outside-map = Точка замера находится за пределами игровой карты.
duty-svo-rangefinder-disabled = Целеуказание временно отключено организатором события.

# === Админ-команды (svo_artillery_*) ===
duty-svo-artillery-cmd-status-desc = Показывает текущее состояние полевой артиллерии (вкл/выкл, дальность, снаряды в полёте).
duty-svo-artillery-cmd-status-out = Артиллерия: { $enabled } | Дальность: { $min }–{ $max } м | Снарядов в полёте: { $inFlight }.
duty-svo-artillery-cmd-enable-desc = Включает стрельбу из полевой артиллерии.
duty-svo-artillery-cmd-enable-out = Полевая артиллерия включена.
duty-svo-artillery-cmd-disable-desc = Выключает стрельбу из полевой артиллерии и при необходимости отменяет летящие снаряды.
duty-svo-artillery-cmd-disable-out = Полевая артиллерия отключена. Отменено снарядов в полёте: { $cancelled }.
duty-svo-artillery-cmd-cancel-desc = Отменяет все текущие снаряды в полёте.
duty-svo-artillery-cmd-cancel-out = Отменено снарядов в полёте: { $cancelled }.
duty-svo-artillery-cmd-range-desc = Задаёт минимальную и максимальную дальность стрельбы: svo_artillery_range <min> <max>.
duty-svo-artillery-cmd-range-out = Дальность стрельбы обновлена: { $min }–{ $max } м.
duty-svo-artillery-cmd-range-invalid = Неверные аргументы. Ожидается: svo_artillery_range <min> <max> (0 < min < max).
duty-svo-artillery-cmd-enabled-yes = ВКЛЮЧЕНА
duty-svo-artillery-cmd-enabled-no = ВЫКЛЮЧЕНА

# === Ошибки валидации артиллерии (duty-artillery-err-*) ===
duty-artillery-err-disabled = Артиллерия сейчас отключена организатором события.
duty-artillery-err-invalid-coords = Некорректные координаты цели.
duty-artillery-err-different-map = Цель находится на другой карте.
duty-artillery-err-out-of-bounds = Координаты цели выходят за пределы игровой карты.
duty-artillery-err-too-close = Цель слишком близко к огневой позиции миномёта.
duty-artillery-err-too-far = Цель превышает максимальную дальность стрельбы.
duty-artillery-err-protected-zone = Стрельба запрещена: защищённая зона «{ $zone }».
duty-artillery-err-invalid-tile = Неподходящая поверхность для удара или установки.

# === Миномёт: осмотр, глаголы и уведомления (duty-mortar-*) ===
duty-mortar-examine-kit = Миномёт сложен в походное положение. Разверните его на открытой земле.
duty-mortar-examine-deployed = Развёрнут. Цель: X { $x }, Y { $y } | Дистанция: { $dist } м | Азимут: { $azimuth }°.
duty-mortar-examine-loaded = Заряжен снаряд: { $shell }.
duty-mortar-examine-empty = Ствол пуст.
duty-mortar-examine-laser-active = Режим наведения по ЛЦУ активен.
duty-mortar-examine-laser-linked = Привязан лазерный целеуказатель.

duty-mortar-verb-deploy = Развернуть миномёт
duty-mortar-verb-open-ui = Панель наведения
duty-mortar-verb-fire = Огонь
duty-mortar-verb-unload = Разрядить
duty-mortar-verb-pack = Свернуть миномёт

duty-mortar-deploying = Развёртывание миномёта…
duty-mortar-deployed = Миномёт развёрнут и готов к работе.
duty-mortar-deploy-bad-tile = На этой поверхности невозможно закрепить опорную плиту.
duty-mortar-deploy-rooved = Невозможно развернуть миномёт под крышей.
duty-mortar-deploy-blocked = Недостаточно свободного места для развёртывания миномёта.
duty-mortar-packing = Сворачивание миномёта…
duty-mortar-packed = Миномёт свёрнут в походный комплект.
duty-mortar-pack-loaded = Сначала разрядите миномёт перед сворачиванием.
duty-mortar-loading = Заряжание миномёта…
duty-mortar-loaded = В ствол заряжен снаряд: { $shell }.
duty-mortar-already-loaded = В стволе уже есть снаряд.
duty-mortar-incompatible-shell = Этот боеприпас не подходит к данному миномёту.
duty-mortar-unloading = Разряжание миномёта…
duty-mortar-unloaded = Из ствола извлечён снаряд: { $shell }.
duty-mortar-not-loaded = Ствол пуст.
duty-mortar-not-deployed = Сначала разверните миномёт.
duty-mortar-busy-firing = Миномёт выполняет выстрел.
duty-mortar-too-far-to-operate = Подойдите ближе, чтобы управлять миномётом.
duty-mortar-fire-cooldown = Ствол ещё не готов к следующему выстрелу ({ $seconds } с).
duty-mortar-setting-target = Ввод координат цели…
duty-mortar-target-set = Координаты цели заданы: X { $x }, Y { $y }.
duty-mortar-setting-dial = Ввод поправок прицела…
duty-mortar-dial-set = Поправки прицела установлены: dX { $x }, dY { $y }.
duty-mortar-linking = Привязка лазерного целеуказателя…
duty-mortar-linked = Лазерный целеуказатель привязан к миномёту.
duty-mortar-no-designator = К миномёту не привязан лазерный целеуказатель.
duty-mortar-no-designator-measurement = На привязанном ЛЦУ нет активного замера.
duty-mortar-target-relayed = Цель получена с ЛЦУ: X { $x }, Y { $y }.

# === Дальномер / ЛЦУ (duty-rangefinder-*) ===
duty-rangefinder-mode-rangefinder = Дальномер
duty-rangefinder-mode-designator = ЛЦУ

duty-rangefinder-examine-mode = Режим: { $mode } (дальность до { $range } м).
duty-rangefinder-examine-last = Последний замер: X { $x }, Y { $y } | Дистанция: { $dist } м | Азимут: { $azimuth }°.
duty-rangefinder-examine-linked = Привязан к миномёту.

duty-rangefinder-verb-open-ui = Открыть прибор
duty-rangefinder-verb-mode-designator = Режим ЛЦУ
duty-rangefinder-verb-mode-rangefinder = Режим дальномера
duty-rangefinder-verb-clear = Сбросить замер

duty-rangefinder-measuring = Выполнение замера…
duty-rangefinder-measured = Замер: X { $x }, Y { $y } | Дистанция: { $dist } м | Азимут: { $azimuth }°.
duty-rangefinder-no-los = Нет прямой видимости до цели.
duty-rangefinder-no-measurement = Нет активного замера для передачи.
duty-rangefinder-no-linked-mortar = Прибор не привязан к миномёту.
duty-rangefinder-relayed = Координаты переданы на миномёт.
duty-rangefinder-relay-failed = Не удалось передать координаты на миномёт.
