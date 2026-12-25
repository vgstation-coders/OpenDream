// What a list means as the color of an atom or image, and what the var then gives back

/datum/unit_test/color_lists/RunTest()
	// 3 to 5 numbers are the red, green, blue and alpha of a plain color, 0 to 255
	check(list(0, 0, 0, 0), "#000000")
	check(list(255, 0, 0), "#ff0000")
	check(list(255, 51, 102, 204), "#ff3366")
	check(list(255, 51, 102, 204, 255), "#ff3366")
	check(list(10, 20, 30), "#0a141e")
	check(list(127.5, 127.4, 127.6), "#807f80")
	check(list(510, 255, 255), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	check(list(255, 255, 255, 51), null)

	// They're rounded before it matters whether they're too low or too high
	check(list(255.49, -0.4, -1.49), "#ff0000")
	check(list(255.49, 254.5, 255), null)
	check(list(255.5, 255, 255), list(255.5/255,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	check(list(255, 255, -1.5), list(1,0,0,0, 0,1,0,0, 0,0,-1.5/255,0, 0,0,0,1, 0,0,0,0))
	check(list(1.001,0,0, 0,-0.001,0, 0,0,1), "#ff00ff")
	check(list(0.5,0,0, 0,0.5,0, 0,0,0.5, 0.0001,0,0), list(0.5,0,0,0, 0,0.5,0,0, 0,0,0.5,0, 0,0,0,1, 0.0001,0,0,0))

	// They can be mixed with rgb() texts and nulls, which are whole rows
	check(list(null, 0, null), "#ff00ff")
	check(list(0, 0, 0, "#ffffff"), list(0,0,0,0, 0,0,0,0, 0,0,0,0, 1,1,1,1, 0,0,0,0))
	check(list(51, 51, 51, 51, "#ff0000ff"), list(0.2,0,0,0, 0,0.2,0,0, 0,0,0.2,0, 0,0,0,0.2, 1,0,0,1))
	check(list("not a color", null, /obj), null)

	// One text is the same as that color without a list
	check(list("#ff0000"), "#ff0000")
	check(list("#ff000033"), "#ff0000")
	check(list("not a color"), null)
	check(list(null), null)
	check(list(), null)

	// The long ones may miss some of the last row or have too much, and what isn't a number is 0
	check(list(2,0,0, 0,1,0, 0,0,1, 0.5), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5,0,0,0))
	check(list(2,0,0, 0,1,0, 0,0,1, 0.5,0.25), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5,0.25,0,0))
	check(list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5,0,0,0))
	check(list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0.5, 3), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0.5))
	check(list(2,"#ffffff",null, 0,1,0, 0,0,1), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	check(list(0.5,0,0, 0,0.5,0, 0,0,0.5), "#808080")

	// The rest does nothing, and isn't an error
	for(var/list/bad in list(list(0), list(0, 0), list("#ff0000", "#ff0000"), new /list(6), new /list(8), new /list(13), new /list(15)))
		check(bad, "#112233")

/datum/unit_test/color_lists/proc/check(list/given, expected)
	var/obj/O = new
	O.color = "#112233"
	O.color = given
	check_same(given, O.color, expected)

	var/image/I = new
	I.color = "#112233"
	I.color = given
	O.overlays += I
	check_same(given, O.overlays[1]:color, expected)

	O.color = "#112233"
	animate(O, color = given, time = 1)
	check_same(given, O.color, expected)
	del(O)

/datum/unit_test/color_lists/proc/check_same(list/given, got, expected)
	if(islist(got) && islist(expected))
		for(var/i in 1 to 20)
			if(abs(got[i] - expected[i]) > 0.0001)
				CRASH("[json_encode(given)] gave [json_encode(got)], not [json_encode(expected)]")
	else if(got != expected)
		CRASH("[json_encode(given)] gave [json_encode(got)], not [json_encode(expected)]")
