# Локаль техники RMC (портированный код Content.*/_Duty/RMCVehicle). Ключи те же, что в RMC-14.

# Ящики с патронами
rmc-bullet-box-amount = It contains {$amount} rounds.
rmc-bullet-box-box-empty = Box has no bullets left to give.
rmc-bullet-box-box-full = Box has no more room for bullets.
rmc-bullet-box-mag-empty = Magazine has no bullets left to give.
rmc-bullet-box-mag-full = Magazine has no more room to take bullets.
rmc-bullet-box-transfer-done = You have transferred {$amount} rounds to {THE($used)}
rmc-bullet-box-transferto = Fill Box
rmc-bullet-box-used-in = Used in: {$vehicle}
rmc-bullet-box-wrong-rounds = Those aren't the same rounds. Better not mix them up.

# Хардпоинты
rmc-hardpoint-ammo-type-examine = Ammo type: {$type}
rmc-hardpoint-armor-modifiers-examine = Damage modifiers: acid {$acid}, slash {$slash}, bullet {$bullet}, explosive {$explosive}, blunt {$blunt}
rmc-hardpoint-disintegrates = {CAPITALIZE(THE($item))} disintegrates into a useless pile of scrap under the damage it suffered.
rmc-hardpoint-intact = Hardpoint is already intact.
rmc-hardpoint-integrity-examine = Integrity: [color={$color}]{$current}/{$max} ({$percent}%)[/color]
rmc-hardpoint-repaired = Hardpoint repaired.
rmc-hardpoint-ui-empty-slot = Empty
rmc-hardpoint-ui-removing = Removing...

# Ремонт и навыки
rmc-repairable-too-damaged = {CAPITALIZE(THE($target))} has sustained too much structural damage to be repaired.

# Ремонт и навыки
rmc-skills-cant-operate = You don't seem to know how to operate {THE($target)}

# Автомат заряжания
rmc-vehicle-ammo-loader-empty = {$box} is empty.
rmc-vehicle-ammo-loader-full = {$target} is already full.
rmc-vehicle-ammo-loader-hold-ammo = You need to hold the ammo box to load it.
rmc-vehicle-ammo-loader-loaded = Loaded {$amount} rounds into {$target}.
rmc-vehicle-ammo-loader-no-hardpoint = No compatible hardpoint is installed.
rmc-vehicle-ammo-loader-no-vehicle = The loader isn't connected to a vehicle.
rmc-vehicle-ammo-loader-ui-no-hardpoints = No compatible hardpoints.
rmc-vehicle-ammo-loader-ui-ready-slot = 1 Gun
rmc-vehicle-ammo-loader-unloaded = Removed {$amount} rounds from {$target}.
rmc-vehicle-ammo-loader-wrong-ammo = That ammo doesn't fit this loader.

# Подрыв остова
rmc-vehicle-demolition-armed = The charge is planted and is counting down!
rmc-vehicle-demolition-busy = Someone is already rigging this wreck.
rmc-vehicle-demolition-frame-intact = The vehicle frame is too intact to rig with charges. Destroy it first.
rmc-vehicle-demolition-no-skill = You do not know how to rig demolition charges.
rmc-vehicle-demolition-start = You start rigging the wreck with explosives...

# Вход и выход
rmc-vehicle-enter-busy = Someone is already entering there.
rmc-vehicle-enter-locked = The vehicle is locked.
rmc-vehicle-enter-passenger-full = There's no room for more passengers inside.
rmc-vehicle-enter-pulled-forbidden = You can't drag {THE($pulled)} inside.
rmc-vehicle-enter-pulled-full = There's no room for who you're dragging inside.
rmc-vehicle-enter-use-doorway = You need to use a doorway to enter.
rmc-vehicle-enter-xeno-full = There's no room for more xenos inside.

# Вход и выход
rmc-vehicle-exit-blocked = The exit is blocked.
rmc-vehicle-exit-busy = Someone is already using this exit.

# Прочее
rmc-vehicle-hull-destroyed = The vehicle's hull is destroyed.
rmc-vehicle-key-bind-success = You imprint the key to the vehicle.
rmc-vehicle-key-copy-invalid = That key cannot be copied.
rmc-vehicle-key-copy-requires-source = You need to copy an existing vehicle key first.
rmc-vehicle-key-copy-success = You copy the vehicle key.
rmc-vehicle-key-invalid = The key does not fit this vehicle.
rmc-vehicle-key-unbound = The key is not bound to any vehicle.
rmc-vehicle-lock-not-driver = You need to be in the driver seat to lock or unlock the vehicle.
rmc-vehicle-look-inside = Look inside
duty-tank-verb-enter = Climb inside
rmc-vehicle-turret-no-base = No compatible turret is installed.
rmc-vehicle-weapons-ui-auto-off = Auto Turret: Off
rmc-vehicle-weapons-ui-auto-on = Auto Turret: On
rmc-vehicle-weapons-ui-cooldown-ready = READY
rmc-vehicle-weapons-ui-cooldown-recharging = Reloading: {$seconds}s
rmc-vehicle-weapons-ui-hardpoint-in-use = {$operator} is already operating that hardpoint.
rmc-vehicle-weapons-ui-stabilization-off = Stabilization: Off
rmc-vehicle-weapons-ui-stabilization-on = Stabilization: On

duty-tank-warp-point = Tank

tiles-duty-tank-interior = tank interior floor

# Снятие хардпоинтов, UI оружия
rmc-vehicle-hardpoint-error-removal-cancelled = Hardpoint removal cancelled.
rmc-vehicle-hardpoint-error-no-access = Unable to access hardpoint slots.
rmc-vehicle-hardpoint-error-empty-slot = No hardpoint is installed in that slot.
rmc-vehicle-hardpoint-error-free-arm = Free your power loader's active arm before removing that hardpoint.
rmc-vehicle-hardpoint-error-remove-failed = Couldn't remove the hardpoint. Free a hand and try again.
rmc-vehicle-hardpoint-error-loader-move-failed = Couldn't move the hardpoint into the power loader. Free the active arm and try again.
rmc-vehicle-hardpoint-error-invalid-slot = Invalid hardpoint slot.
rmc-vehicle-hardpoint-error-no-slot = That hardpoint slot does not exist.
rmc-vehicle-hardpoint-error-remove-attachments-first = Remove the turret attachments before removing the turret.
rmc-vehicle-hardpoint-error-finish-install = Finish installing that hardpoint before removing it.
rmc-vehicle-hardpoint-error-need-power-loader = You need to be operating a power loader to remove this hardpoint.
rmc-vehicle-hardpoint-error-already-removing = That hardpoint is already being removed.
rmc-vehicle-hardpoint-error-need-prying = You need a prying tool to remove this hardpoint.
rmc-vehicle-hardpoint-error-start-failed = Couldn't start hardpoint removal.
rmc-vehicle-hardpoint-frame-finish-tightening = Finish tightening the frame with a wrench.
rmc-vehicle-hardpoint-frame-weld-first = Weld the frame before tightening it.
rmc-hardpoint-ui-open-slot = Open: {$slot}
rmc-vehicle-ammo-loader-ui-slot-tooltip = Rounds: {$current}/{$max}
rmc-vehicle-weapons-ui-ammo-counter = Ammo: {$current}/{$max}
rmc-vehicle-weapons-ui-stored-magazines = Stored: {$current}/{$max}
