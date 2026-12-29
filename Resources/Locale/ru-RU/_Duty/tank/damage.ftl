duty-tank-damage-module-engine = двигатель
duty-tank-damage-module-transmission = трансмиссия
duty-tank-damage-module-fuel = топливная система
duty-tank-damage-module-battery = аккумуляторы
duty-tank-damage-module-turretdrive = привод башни
duty-tank-damage-module-autoloader = автомат заряжания
duty-tank-damage-module-optics = прицельные приборы
duty-tank-damage-module-lefttrack = левая гусеница
duty-tank-damage-module-righttrack = правая гусеница
duty-tank-damage-module-gunbreech = казённик
duty-tank-damage-module-ammorack = боеукладка

duty-tank-damage-sector-front = лоб
duty-tank-damage-sector-left = левый борт
duty-tank-damage-sector-right = правый борт
duty-tank-damage-sector-rear = корма
duty-tank-damage-sector-unknown = корпус

duty-tank-damage-module-failed = { CAPITALIZE($module) } выведен из строя!
duty-tank-damage-track-dropped-left = Сброшена левая гусеница!
duty-tank-damage-track-dropped-right = Сброшена правая гусеница!
duty-tank-damage-fire-started = Пожар в МТО!
duty-tank-damage-fire-out = Пожар потушен.
duty-tank-damage-shrapnel = Осколки брони впились в вас!
duty-tank-damage-relikt-depleted = ДЗ «Реликт» сорвана ({ $sector })!
duty-tank-damage-breech-jammed = Казённик заклинен: выстрел невозможен, нужен ремонт снаружи гаечным ключом!
duty-tank-damage-cookoff-started = ВОЗГОРАНИЕ БОЕУКЛАДКИ! Детонация через { $seconds } с — тушите ППО или покиньте машину!
duty-tank-damage-cookoff-tick = УГРОЗА ДЕТОНАЦИИ БК: { $seconds } с!
duty-tank-damage-cookoff-stopped = Угроза детонации снята, но боеукладка повреждена.
duty-tank-damage-ammo-detonation = ДЕТОНАЦИЯ БОЕКОМПЛЕКТА! ВСЕМ ПОКИНУТЬ МАШИНУ!
duty-tank-damage-emp = Электромагнитный импульс! Аккумуляторы, привод башни и автомат заряжания отключены на { $seconds } с.

duty-tank-damage-ppo-no-fire = Пожара нет.
duty-tank-damage-ppo-empty = Баллоны ППО пусты!
duty-tank-damage-ppo-fired = Сработала ППО, огонь погашен. Баллонов осталось: { $left }.

duty-tank-damage-verb-repair-category = Ремонт
duty-tank-damage-verb-repair = { CAPITALIZE($module) } ({ $percent }%)
duty-tank-damage-repair-burning = Танк горит, ремонт невозможен.
duty-tank-damage-repaired = { CAPITALIZE($module) }: отремонтировано.
duty-tank-damage-verb-restore-relikt = Восстановить блоки ДЗ «Реликт»
duty-tank-damage-relikt-restored = Сектора ДЗ «Реликт» частично восстановлены.
duty-tank-damage-track-restored = Гусеница натянута обратно.
duty-tank-damage-verb-extinguish = Потушить МТО
duty-tank-damage-verb-insert-cylinder = Вставить баллон
duty-tank-damage-cylinder-inserted = Баллон ППО установлен ({ $count }/{ $max }).
duty-tank-damage-verb-charge = Зарядить АКБ
duty-tank-damage-cell-empty = Ячейка пуста.
duty-tank-damage-charged = Аккумуляторы заряжены до { $percent }%.

duty-tank-damage-examine-cookoff = [color=red]Боеукладка дымит — угроза детонации через { $seconds } с![/color]
duty-tank-damage-examine-fire = [color=red]Из моторного отделения идёт огонь и дым![/color]
duty-tank-damage-examine-relikt = [color=yellow]ДЗ «Реликт»: лоб { $front }%, левый борт { $left }%, правый борт { $right }%.[/color]
duty-tank-damage-examine-track-left = [color=orange]Левая гусеница сброшена.[/color]
duty-tank-damage-examine-track-right = [color=orange]Правая гусеница сброшена.[/color]
duty-tank-damage-examine-broken = [color=orange]Выведено из строя: { $module }.[/color]

ent-DutyTankFireEffect = огонь
    .desc = Пламя над моторным отделением.
duty-tank-damage-extinguisher-empty = Огнетушитель пуст.
duty-tank-damage-cylinder-not-full = Огнетушитель заполнен не полностью: баллон из него не собрать.

## Полевой ремкомплект
ent-DutyTankRepairKit = полевой ремкомплект танкиста
    .desc = Тяжёлый ящик с пальцами траков, прокладками и запчастями. Ложись у борта и чини.
ent-DutyTankRepairKitEmpty = { ent-DutyTankRepairKit }
    .desc = { ent-DutyTankRepairKit.desc }
duty-tank-repair-kit-need-prone = Чтобы чинить танк, лягте у борта.
duty-tank-repair-kit-moving = Танк едет: так вас просто переедут.
duty-tank-repair-kit-inspect = Осмотр: выведено узлов — { $broken }, повреждено — { $damaged }, корпус { $hull }%.
duty-tank-repair-kit-hull-wrecked = Корпус разбит: без сварки его не поднять.
duty-tank-repair-kit-start-track = Натягиваете гусеницу ({ $module })...
duty-tank-repair-kit-start-replace = Меняете сгоревшие детали: { $module }...
duty-tank-repair-kit-start-repair = Чините: { $module }...
duty-tank-repair-kit-start-hull = Латаете пробоины в корпусе...
duty-tank-repair-kit-track-done = Гусеница натянута: { $module }, { $percent }%.
duty-tank-repair-kit-module-done = { CAPITALIZE($module) }: { $percent }%.
duty-tank-repair-kit-hull-done = Корпус залатан до { $percent }%.
duty-tank-repair-kit-done = Полевой ремонт закончен. Остальное — ключами, сваркой и в мастерской.
duty-tank-repair-kit-no-supplies = В ремкомплекте кончились материалы. Пополните его листами стали.
duty-tank-repair-kit-full = Ремкомплект и так полон.
duty-tank-repair-kit-refilled = Уложено листов: { $sheets }. Запас — { $percent }%.
duty-tank-repair-kit-examine = Запас материалов: [color=yellow]{ $percent }%[/color]. Пополняется листами стали и броне-стали.
