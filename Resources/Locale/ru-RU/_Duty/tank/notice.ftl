# Серые подсказки экипажу танка в чат

duty-tank-notice-wrap = [color=#9a9a9a][italic]Танк: { $message }[/italic][/color]

## Места экипажа

duty-tank-notice-role-driver = Вы мехвод. Сначала заведите двигатель: «Пуск или остановка двигателя» на хотбаре или вручную со щитка. W — газ, S — тормоз и задний ход, A/D — рычаги, Shift — полгаза. Не забудьте снять стояночный тормоз.
duty-tank-notice-role-gunner = Вы наводчик. Башня поворачивается за курсором, пушку заряжает автомат: тот же снаряд — 6,5 с, другой тип — 10 с. «Дымовая завеса» — залп гранат вперёд башни.
duty-tank-notice-role-commander = Вы командир. На вас пулемёт и широкий обзор. «Дымовая завеса» общая с наводчиком.

## Двигатель

duty-tank-notice-autostart = Автопуск: АКБ, топливо, масло, затем стартёр. Около 10 секунд.
duty-tank-notice-cranking = Стартёр крутит двигатель…
duty-tank-notice-started = Двигатель заведён.
duty-tank-notice-started-cold = Двигатель заведён, но холодный: тяга снижена. Дайте поработать до 50 °C.
duty-tank-notice-warm = Двигатель прогрет, полная мощность.
duty-tank-notice-stopped = Двигатель заглушен.
duty-tank-notice-overheat = Перегрев! Сбросьте газ и дайте поработать на холостых.
duty-tank-notice-cooled = Температура двигателя в норме.
duty-tank-notice-fuel-low = Топливо на исходе: { $percent }%. Заправка снаружи — шлангом от цистерны или канистрой.
duty-tank-notice-battery-low = АКБ садятся. Заведите двигатель или ВСУ, иначе стартёр не провернёт.
duty-tank-notice-tda-cold = ТДА включена, но двигатель холоднее 70 °C — дыма не будет. Дымит только горячий мотор под газом.

## Неисправности при пуске и на ходу

duty-tank-notice-fault-no-power = Нет питания: включите АКБ на щитке.
duty-tank-notice-fault-battery-low = АКБ сели: пускайте воздухом (ТНВД сам подаст топливо) или зарядите ячейкой питания снаружи.
duty-tank-notice-fault-air-low = Мало воздуха в баллонах: пускайте электростартёром.
duty-tank-notice-fault-fuel-valve = Топливный кран закрыт: откройте его на щитке.
duty-tank-notice-fault-fuel-pump = Нет подачи топлива: включите подкачку (БЦН) и подождите давления.
duty-tank-notice-fault-no-fuel = Баки пусты: заправьте танк снаружи.
duty-tank-notice-fault-oil = Пуск без давления масла задрал вкладыши двигателя. В следующий раз сперва МЗН до давления.
duty-tank-notice-fault-cold = Двигатель слишком холодный: включите подогреватель или пускайте комбинированным.
duty-tank-notice-fault-engine-dead = Двигатель разбит: нужен ремонт снаружи гаечным ключом.
duty-tank-notice-fault-stalled = Двигатель заглох: передача не по скорости. Заведите заново.
duty-tank-notice-fault-fire = Пока горит МТО, двигатель не завести: сначала потушите.
duty-tank-notice-fault-crash = Удар на ходу заглушил двигатель. Заведите заново.

## Мехвод жмёт, а танк стоит

duty-tank-notice-need-start = Двигатель не заведён — танк не поедет.
duty-tank-notice-parking-brake = Стоит стояночный тормоз: снимите его.
duty-tank-notice-neutral = Ручная КПП на нейтрали: включите передачу («Передача выше»).

## Узлы

duty-tank-notice-module-damaged = Повреждено: { $module }. Работает хуже.
duty-tank-notice-module-restored = Снова работает: { $module }.
duty-tank-notice-broken-engine = Двигатель выведен из строя! Ремонт снаружи — гаечный ключ.
duty-tank-notice-broken-transmission = Трансмиссия разбита: хода нет. Ремонт снаружи — гаечный ключ.
duty-tank-notice-broken-fuel = Бак пробит: топливо течёт, возможен пожар. Ремонт — гаечный ключ.
duty-tank-notice-broken-battery = АКБ разбиты: без работающего двигателя или ВСУ башня и автомат заряжания обесточены. Ремонт — мультитул.
duty-tank-notice-broken-turretdrive = Привод башни разбит: только маховиками, без стабилизации. Ремонт — мультитул.
duty-tank-notice-broken-autoloader = Автомат заряжания разбит: заряжание вручную, 25 с. Ремонт — мультитул.
duty-tank-notice-broken-optics = Прицельные приборы разбиты. Ремонт — гаечный ключ.
duty-tank-notice-broken-gunbreech = Казённик заклинен: основная пушка не стреляет. Ремонт снаружи — гаечный ключ.
duty-tank-notice-broken-ammorack = Боеукладка пробита! Срочно потушите пожар ППО или покиньте машину; ремонт — гаечный ключ.
duty-tank-notice-broken-track = Слетела { $module }: танк тянет в сторону. Натяните её снаружи ломом.

## Бой

duty-tank-notice-fire = ПОЖАР в МТО! Мехвод — действие «ППО», снаружи — огнетушителем.
duty-tank-notice-fire-out = Пожар потушен.
duty-tank-notice-shells-out = Снаряды «{ $type }» кончились: пополните укладку у ящика заряжания.
duty-tank-notice-smoke-fired = Дымовая завеса поставлена. Гранат осталось: { $left }.
duty-tank-notice-smoke-empty = Дымовые гранаты кончились: снаружи кликните по танку дымовой гранатой.
