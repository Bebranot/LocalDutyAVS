# Grey crew-only tank hints in chat

duty-tank-notice-wrap = [color=#9a9a9a][italic]Tank: { $message }[/italic][/color]

duty-tank-notice-role-driver = You are the driver. Start the engine first: "Start / Stop Engine" on the hotbar or by hand on the panel. W throttle, S brake and reverse, A/D steering levers, Shift half throttle. Release the parking brake.
duty-tank-notice-role-gunner = You are the gunner. The turret follows the cursor, the autoloader feeds the gun: same shell 6.5 s, another type 10 s. "Smoke Screen" fires grenades ahead of the turret.
duty-tank-notice-role-commander = You are the commander: machine gun and a wide view. "Smoke Screen" is shared with the gunner.

duty-tank-notice-autostart = Auto start: batteries, fuel, oil, then the starter. About 10 seconds.
duty-tank-notice-cranking = The starter is cranking the engine…
duty-tank-notice-started = Engine running.
duty-tank-notice-started-cold = Engine running but cold: reduced power. Let it warm up to 50 °C.
duty-tank-notice-warm = Engine warmed up, full power.
duty-tank-notice-stopped = Engine stopped.
duty-tank-notice-overheat = Overheating! Ease off and let it idle.
duty-tank-notice-cooled = Engine temperature is back to normal.
duty-tank-notice-fuel-low = Fuel low: { $percent }%. Refuel outside with a hose from a tank or a canister.
duty-tank-notice-battery-low = Batteries are running low. Run the engine or the APU, or the starter won't turn.
duty-tank-notice-tda-cold = TDA is on but the engine is below 70 °C: no smoke. Only a hot engine under throttle smokes.

duty-tank-notice-fault-no-power = No power: switch the batteries on.
duty-tank-notice-fault-battery-low = Batteries are flat: use the air starter or charge them outside with a power cell.
duty-tank-notice-fault-air-low = Not enough air in the bottles: use the electric starter.
duty-tank-notice-fault-fuel-valve = The fuel valve is closed: open it on the panel.
duty-tank-notice-fault-fuel-pump = No fuel feed: turn on the fuel pump and wait for pressure.
duty-tank-notice-fault-no-fuel = The tanks are empty: refuel outside.
duty-tank-notice-fault-oil = A dry start damaged the engine. Run the oil pump first next time.
duty-tank-notice-fault-cold = The engine is too cold: turn on the heater or use the combined starter.
duty-tank-notice-fault-engine-dead = The engine is wrecked: repair it outside with a wrench.
duty-tank-notice-fault-stalled = The engine stalled: wrong gear for the speed. Start it again.
duty-tank-notice-fault-fire = The engine won't start while the engine bay is burning: put the fire out first.
duty-tank-notice-fault-crash = The impact stalled the engine. Start it again.

duty-tank-notice-need-start = The engine isn't running, the tank won't move.
duty-tank-notice-parking-brake = The parking brake is on: release it.
duty-tank-notice-neutral = Manual gearbox in neutral: shift into gear ("Shift Up").

duty-tank-notice-module-damaged = { CAPITALIZE($module) } is damaged and works worse.
duty-tank-notice-module-restored = { CAPITALIZE($module) } works again.
duty-tank-notice-broken-engine = Engine knocked out! Repair outside with a wrench.
duty-tank-notice-broken-transmission = Transmission wrecked: no drive. Repair outside with a wrench.
duty-tank-notice-broken-fuel = Fuel tank holed: leaking, may catch fire. Repair with a wrench.
duty-tank-notice-broken-battery = Batteries wrecked: without the engine or APU running the turret and autoloader have no power. Repair with a multitool.
duty-tank-notice-broken-turretdrive = Turret drive wrecked: hand cranks only, no stabilisation. Repair with a multitool.
duty-tank-notice-broken-autoloader = Autoloader wrecked: manual loading, 25 s. Repair with a multitool.
duty-tank-notice-broken-optics = Sights wrecked. Repair with a wrench.
duty-tank-notice-broken-track = { CAPITALIZE($module) } thrown: the tank pulls to one side. Tension it outside with a crowbar.

duty-tank-notice-fire = FIRE in the engine bay! Driver: "Fire Extinguisher". Outside: use an extinguisher.
duty-tank-notice-fire-out = Fire is out.
duty-tank-notice-shells-out = Out of "{ $type }" shells: restock at the ammo loader.
duty-tank-notice-smoke-fired = Smoke screen laid. Grenades left: { $left }.
duty-tank-notice-smoke-empty = Out of smoke grenades: click the tank with a smoke grenade from outside.
