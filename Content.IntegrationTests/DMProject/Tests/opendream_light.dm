// opendream_light() makes the lights that clients draw themselves. Not in BYOND.
/obj/opendream_light_test

/datum/unit_test/opendream_light/RunTest()
	var/turf/T = locate(1, 1, 1)
	var/obj/O = new /obj/opendream_light_test(T)

	// Every light has its own number, also when they shine from the same thing
	var/first = opendream_light(null, O, 5)
	var/second = opendream_light(null, O, 3, 2, "#ff0000", 13, -13)
	ASSERT(isnum(first))
	ASSERT(isnum(second))
	ASSERT(first != second)

	// A light keeps it when it's changed, or moved to something else
	ASSERT(opendream_light(first, O, 4, 1, "#00ff00") == first)
	ASSERT(opendream_light(first, T, 4, 1, "#00ff00") == first)
	ASSERT(opendream_light(first, O, 4, 1, "#00ff00") == first)

	// Without a holder, a range or any power, it's removed
	ASSERT(isnull(opendream_light(first)))
	ASSERT(isnull(opendream_light(second, O, 0)))
	ASSERT(isnull(opendream_light(null, O, 5, 0)))

	// Removing it again does nothing
	ASSERT(isnull(opendream_light(first)))

	// Areas have no place to shine from
	ASSERT(isnull(opendream_light(null, T.loc, 5)))

	// Its holder can be deleted first. The light can still be put on something else.
	var/third = opendream_light(null, O, 5)
	ASSERT(isnum(third))
	del(O)
	ASSERT(opendream_light(third, T, 5) == third)
	ASSERT(isnull(opendream_light(third)))

	var/failed = FALSE
	try
		opendream_light(null, T, 5, 1, "not a color")
	catch
		failed = TRUE
	ASSERT(failed)
