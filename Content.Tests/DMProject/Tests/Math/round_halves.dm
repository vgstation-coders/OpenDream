// round(A, B) goes to the nearest multiple of B, and halves go up, also with a negative A
/proc/RunTest()
	check(0.5, 1, 1)
	check(1.5, 1, 2)
	check(2.5, 1, 3)
	check(-0.5, 1, 0)
	check(-1.5, 1, -1)
	check(-2.5, 1, -2)
	check(7.5, 5, 10)
	check(12.5, 5, 15)
	check(-12.5, 5, -10)
	check(50, 100, 100)
	check(0.125, 0.25, 0.25)
	check(0.3, 5, 0)
	check(null, 5, 0)

	// With a negative step they go down
	check(2.5, -1, 2)
	check(-2.5, -1, -3)

	// 0.1 isn't exact, so most of its halves aren't really halves. BYOND sees that on Linux, but not on Windows,
	// where the last two are 0.3 and 293.2
	check(0.15, 0.1, 0.2)
	check(0.25, 0.1, 0.2)
	check(293.15, 0.1, 293.1)
	check(0.26, 0.1, 0.3)
	check(-0.26, 0.1, -0.3)

	// No minus sign for a zero
	var/x = -0.3
	ASSERT(num2text(round(x, 1)) == "0")

	// One argument always goes down
	check_one(2.5, 2)
	check_one(-2.5, -3)
	check_one(0.99, 0)

	for(var/step in list(0, null, "1"))
		var/failed = FALSE
		try
			x = round(5, step)
		catch
			failed = TRUE
		ASSERT(failed)

/proc/check(a, b, expected)
	var/got = round(a, b)
	if(abs(got - expected) > 0.000001)
		CRASH("round([a], [b]) is [got], not [expected]")

/proc/check_one(a, expected)
	if(round(a) != expected)
		CRASH("round([a]) is [round(a)], not [expected]")
