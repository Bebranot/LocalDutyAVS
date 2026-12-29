# Локаль техники RMC (портированный код Content.*/_Duty/RMCVehicle). Ключи те же, что в RMC-14.

# Ящики с патронами
rmc-bullet-box-amount = В нём {$amount} патронов.
rmc-bullet-box-box-empty = В коробке не осталось патронов.
rmc-bullet-box-box-full = В коробке больше нет места для патронов.
rmc-bullet-box-mag-empty = В магазине не осталось патронов.
rmc-bullet-box-mag-full = В магазине больше нет места для патронов.
rmc-bullet-box-transfer-done = Вы переложили {$amount} патронов в {$used}.
rmc-bullet-box-transferto = Наполнить коробку
rmc-bullet-box-used-in = Применяется в: {$vehicle}
rmc-bullet-box-wrong-rounds = Это другие патроны. Лучше их не мешать.

# Хардпоинты
rmc-hardpoint-ammo-type-examine = Тип боеприпасов: {$type}
rmc-hardpoint-armor-modifiers-examine = Модификаторы урона: кислота {$acid}, рубящий {$slash}, пули {$bullet}, взрыв {$explosive}, тупой {$blunt}
rmc-hardpoint-disintegrates = {CAPITALIZE($item)} рассыпается бесполезной грудой лома от полученных повреждений.
rmc-hardpoint-intact = Хардпоинт и так цел.
rmc-hardpoint-integrity-examine = Целостность: [color={$color}]{$current}/{$max} ({$percent}%)[/color]
rmc-hardpoint-repaired = Хардпоинт починен.
rmc-hardpoint-ui-empty-slot = Пусто
rmc-hardpoint-ui-removing = Снятие...

# Ремонт и навыки
rmc-repairable-too-damaged = {CAPITALIZE($target)} получил слишком тяжёлые повреждения и не подлежит ремонту.

# Ремонт и навыки
rmc-skills-cant-operate = Вы не знаете, как управляться с {$target}.

# Автомат заряжания
rmc-vehicle-ammo-loader-empty = {$box} пуст.
rmc-vehicle-ammo-loader-full = {$target} уже заряжен полностью.
rmc-vehicle-ammo-loader-hold-ammo = Чтобы зарядить, возьмите боеприпасы в руки.
rmc-vehicle-ammo-loader-loaded = В {$target} заряжено патронов: {$amount}.
rmc-vehicle-ammo-loader-no-hardpoint = Подходящего хардпоинта нет.
rmc-vehicle-ammo-loader-no-vehicle = Автомат заряжания не подключён к технике.
rmc-vehicle-ammo-loader-ui-no-hardpoints = Нет подходящих хардпоинтов.
rmc-vehicle-ammo-loader-ui-ready-slot = 1 орудие
rmc-vehicle-ammo-loader-unloaded = Из {$target} извлечено патронов: {$amount}.
rmc-vehicle-ammo-loader-wrong-ammo = Эти боеприпасы не подходят этому автомату.

# Подрыв остова
rmc-vehicle-demolition-armed = Заряд заложен, идёт обратный отсчёт!
rmc-vehicle-demolition-busy = Кто-то уже минирует этот остов.
rmc-vehicle-demolition-frame-intact = Корпус слишком цел для минирования. Сначала разрушьте его.
rmc-vehicle-demolition-no-skill = Вы не умеете закладывать подрывные заряды.
rmc-vehicle-demolition-start = Вы начинаете минировать остов взрывчаткой...

# Вход и выход
rmc-vehicle-enter-busy = Туда уже кто-то залезает.
rmc-vehicle-enter-locked = Машина заперта.
rmc-vehicle-enter-passenger-full = Внутри больше нет места для пассажиров.
rmc-vehicle-enter-pulled-forbidden = Вы не можете затащить {$pulled} внутрь.
rmc-vehicle-enter-pulled-full = Внутри нет места для того, кого вы тащите.
rmc-vehicle-enter-use-doorway = Чтобы войти, нужно воспользоваться люком.
rmc-vehicle-enter-xeno-full = Внутри больше нет места для чужих.

# Вход и выход
rmc-vehicle-exit-blocked = Выход заблокирован.
rmc-vehicle-exit-busy = Этим выходом уже кто-то пользуется.
duty-vehicle-exit-drag-started = Вы начинаете вытаскивать { $target } наружу...
duty-vehicle-exit-drag-cancelled = Не удалось вытащить { $target }: действие прервано.
duty-vehicle-exit-drag-blocked = Не удалось вытащить { $target }: выход заблокирован.
duty-vehicle-exit-drag-unbuckle-failed = Не удалось отстегнуть { $target } от кресла.
duty-vehicle-exit-drag-done = Вы вытащили { $target } наружу.

# Прочее
rmc-vehicle-hull-destroyed = Корпус машины разрушен.
rmc-vehicle-key-bind-success = Вы привязываете ключ к машине.
rmc-vehicle-key-copy-invalid = Этот ключ скопировать нельзя.
rmc-vehicle-key-copy-requires-source = Сначала нужен готовый ключ от машины, с которого делать копию.
rmc-vehicle-key-copy-success = Вы копируете ключ от машины.
rmc-vehicle-key-invalid = Ключ не подходит к этой машине.
rmc-vehicle-key-unbound = Ключ не привязан ни к одной машине.
rmc-vehicle-lock-not-driver = Чтобы запереть или отпереть машину, нужно сидеть на месте водителя.
rmc-vehicle-look-inside = Заглянуть внутрь
duty-tank-verb-enter = Залезть внутрь
rmc-vehicle-turret-no-base = Подходящая башня не установлена.
rmc-vehicle-weapons-ui-auto-off = Автонаведение: выкл.
rmc-vehicle-weapons-ui-auto-on = Автонаведение: вкл.
rmc-vehicle-weapons-ui-cooldown-ready = ГОТОВО
rmc-vehicle-weapons-ui-cooldown-recharging = Перезарядка: {$seconds} с
rmc-vehicle-weapons-ui-hardpoint-in-use = {$operator} уже управляет этим оружием.
rmc-vehicle-weapons-ui-stabilization-off = Стабилизация: выкл.
rmc-vehicle-weapons-ui-stabilization-on = Стабилизация: вкл.

duty-tank-warp-point = Танк

tiles-duty-tank-interior = пол отсека танка

# Снятие хардпоинтов, UI оружия
rmc-vehicle-hardpoint-error-removal-cancelled = Снятие хардпоинта отменено.
rmc-vehicle-hardpoint-error-no-access = Не удаётся получить доступ к слотам хардпоинтов.
rmc-vehicle-hardpoint-error-empty-slot = В этом слоте нет хардпоинта.
rmc-vehicle-hardpoint-error-free-arm = Освободите активную руку погрузчика, прежде чем снимать хардпоинт.
rmc-vehicle-hardpoint-error-remove-failed = Не удалось снять хардпоинт. Освободите руку и попробуйте снова.
rmc-vehicle-hardpoint-error-loader-move-failed = Не удалось переложить хардпоинт в погрузчик. Освободите активную руку и попробуйте снова.
rmc-vehicle-hardpoint-error-invalid-slot = Некорректный слот хардпоинта.
rmc-vehicle-hardpoint-error-no-slot = Такого слота хардпоинта не существует.
rmc-vehicle-hardpoint-error-remove-attachments-first = Сначала снимите навесное оборудование башни, а потом саму башню.
rmc-vehicle-hardpoint-error-finish-install = Сначала закончите установку этого хардпоинта.
rmc-vehicle-hardpoint-error-need-power-loader = Чтобы снять этот хардпоинт, нужно управлять погрузчиком.
rmc-vehicle-hardpoint-error-already-removing = Этот хардпоинт уже снимают.
rmc-vehicle-hardpoint-error-need-prying = Чтобы снять этот хардпоинт, нужен инструмент для поддевания (монтировка).
rmc-vehicle-hardpoint-error-start-failed = Не удалось начать снятие хардпоинта.
rmc-vehicle-hardpoint-frame-finish-tightening = Закончите затяжку рамы гаечным ключом.
rmc-vehicle-hardpoint-frame-weld-first = Сначала заварите раму, затем затягивайте.
rmc-hardpoint-ui-open-slot = Свободно: {$slot}
rmc-vehicle-ammo-loader-ui-slot-tooltip = Патронов: {$current}/{$max}
rmc-vehicle-weapons-ui-ammo-counter = Боезапас: {$current}/{$max}
rmc-vehicle-weapons-ui-stored-magazines = В запасе: {$current}/{$max}
