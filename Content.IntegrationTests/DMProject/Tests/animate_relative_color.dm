/datum/unit_test/animate_relative_color/RunTest()
	// A color is multiplied with the one it had, and so is what a color matrix adds
	var/obj/thing = new
	thing.color = list(-1,0,0,0, 0,-1,0,0, 0,0,-1,0, 0,0,0,1, 1,1,1,0)
	animate(thing, color = "#ff8000", time = 1, flags = ANIMATION_RELATIVE)

	var/list/expected = list(-255,0,0,0, 0,-128,0,0, 0,0,0,0, 0,0,0,255, 255,128,0,0)
	for (var/i in 1 to 20)
		if (round(thing.color[i] * 255, 1) != expected[i])
			CRASH("Entry [i] is [thing.color[i]] and not [expected[i] / 255]")
