// tick_lag is kept as a whole number of ms, rounded down, at least 1 ms. fps reads back rounded half up.
// Values match BYOND 516.1675.
/proc/RunTest()
	var/original_tick_lag = world.tick_lag

	world.tick_lag = 0.33
	ASSERT(abs(world.tick_lag - 0.33) < 0.0001)
	ASSERT(world.fps == 30)

	world.tick_lag = 0.337
	ASSERT(abs(world.tick_lag - 0.33) < 0.0001)

	world.tick_lag = 0.29
	ASSERT(abs(world.tick_lag - 0.29) < 0.0001)
	ASSERT(world.fps == 34)

	world.tick_lag = 0.6
	ASSERT(abs(world.tick_lag - 0.6) < 0.0001)
	ASSERT(world.fps == 17)

	world.tick_lag = 0.001
	ASSERT(abs(world.tick_lag - 0.01) < 0.0001)
	ASSERT(world.fps == 1000)

	world.tick_lag = 0
	ASSERT(world.tick_lag == 1)
	ASSERT(world.fps == 10)

	world.fps = 25
	ASSERT(world.fps == 25)
	ASSERT(abs(world.tick_lag - 0.4) < 0.0001)

	world.fps = 60
	ASSERT(abs(world.tick_lag - 0.16) < 0.0001)
	ASSERT(world.fps == 63)

	world.fps = 13
	ASSERT(abs(world.tick_lag - 0.76) < 0.0001)
	ASSERT(world.fps == 13)

	world.fps = 0
	ASSERT(world.tick_lag == 1)

	world.tick_lag = original_tick_lag
