duty-tank-damage-module-engine = engine
duty-tank-damage-module-transmission = transmission
duty-tank-damage-module-fuel = fuel system
duty-tank-damage-module-battery = batteries
duty-tank-damage-module-turretdrive = turret drive
duty-tank-damage-module-autoloader = autoloader
duty-tank-damage-module-optics = sights
duty-tank-damage-module-lefttrack = left track
duty-tank-damage-module-righttrack = right track

duty-tank-damage-module-failed = { CAPITALIZE($module) } is out of order!
duty-tank-damage-track-dropped-left = The left track has come off!
duty-tank-damage-track-dropped-right = The right track has come off!
duty-tank-damage-fire-started = Engine compartment fire!
duty-tank-damage-fire-out = The fire is out.
duty-tank-damage-shrapnel = Armor fragments tear into you!
duty-tank-damage-ammo-detonation = AMMUNITION DETONATION! BAIL OUT!
duty-tank-damage-emp = Electromagnetic pulse! Batteries, turret drive and autoloader are down for { $seconds } s.

duty-tank-damage-ppo-no-fire = There is no fire.
duty-tank-damage-ppo-empty = Fire suppression cylinders are empty!
duty-tank-damage-ppo-fired = Fire suppression discharged, the fire is out. Cylinders left: { $left }.

duty-tank-damage-verb-repair-category = Repair
duty-tank-damage-verb-repair = { CAPITALIZE($module) } ({ $percent }%)
duty-tank-damage-repair-burning = The tank is on fire, repairs are impossible.
duty-tank-damage-repaired = { CAPITALIZE($module) }: repaired.
duty-tank-damage-track-restored = The track is back in place.
duty-tank-damage-verb-extinguish = Extinguish engine compartment
duty-tank-damage-verb-insert-cylinder = Insert cylinder
duty-tank-damage-cylinder-inserted = Suppression cylinder installed ({ $count }/{ $max }).
duty-tank-damage-verb-charge = Charge batteries
duty-tank-damage-cell-empty = The cell is empty.
duty-tank-damage-charged = Batteries charged to { $percent }%.

duty-tank-damage-examine-fire = [color=red]Fire and smoke are pouring from the engine compartment![/color]
duty-tank-damage-examine-track-left = [color=orange]The left track has come off.[/color]
duty-tank-damage-examine-track-right = [color=orange]The right track has come off.[/color]
duty-tank-damage-examine-broken = [color=orange]Out of order: { $module }.[/color]
duty-tank-damage-extinguisher-empty = The extinguisher is empty.
duty-tank-damage-cylinder-not-full = The extinguisher is not full enough to make a cylinder.

## Field repair kit
duty-tank-repair-kit-need-prone = Lie down next to the tank to repair it.
duty-tank-repair-kit-moving = The tank is moving. You'd get run over.
duty-tank-repair-kit-inspect = Inspection: { $broken } modules down, { $damaged } damaged, hull at { $hull }%.
duty-tank-repair-kit-hull-wrecked = The hull is wrecked: only welding can fix it.
duty-tank-repair-kit-start-track = Tensioning the track ({ $module })...
duty-tank-repair-kit-start-replace = Replacing burnt parts: { $module }...
duty-tank-repair-kit-start-repair = Repairing: { $module }...
duty-tank-repair-kit-start-hull = Patching hull breaches...
duty-tank-repair-kit-track-done = Track tensioned: { $module }, { $percent }%.
duty-tank-repair-kit-module-done = { CAPITALIZE($module) }: { $percent }%.
duty-tank-repair-kit-hull-done = Hull patched to { $percent }%.
duty-tank-repair-kit-done = Field repair complete. The rest needs tools, welding and a workshop.
duty-tank-repair-kit-no-supplies = The repair kit is out of materials. Refill it with steel sheets.
duty-tank-repair-kit-full = The repair kit is already full.
duty-tank-repair-kit-refilled = Sheets packed: { $sheets }. Supplies at { $percent }%.
duty-tank-repair-kit-examine = Supplies: [color=yellow]{ $percent }%[/color]. Refill with steel or armor-steel sheets.
