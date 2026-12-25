// What a list means as the color of a filter

#define IDENTITY list(1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0)

/proc/RunTest()
	// 3 to 5 numbers are the red, green, blue and alpha of a plain color, 0 to 255
	check(list(0, 0, 0, 0), list(0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0))
	check(list(255, 0, 0), list(1,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,1, 0,0,0,0))
	check(list(255, 51, 102, 204), list(1,0,0,0, 0,0.2,0,0, 0,0,0.4,0, 0,0,0,0.8, 0,0,0,0))
	check(list(255, 51, 102, 204, 255), list(1,0,0,0, 0,0.2,0,0, 0,0,0.4,0, 0,0,0,0.8, 0,0,0,0))
	check(list(510, 255, 255), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	check(list(255, 255, 255, 51), list(1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,0.2, 0,0,0,0))

	// They can be mixed with rgb() texts and nulls, which are whole rows
	check(list(null, 0, null), list(1,0,0,0, 0,0,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	check(list(0, 0, 0, "#ffffff"), list(0,0,0,0, 0,0,0,0, 0,0,0,0, 1,1,1,1, 0,0,0,0))
	check(list(51, 51, 51, 51, "#ff0000ff"), list(0.2,0,0,0, 0,0.2,0,0, 0,0,0.2,0, 0,0,0,0.2, 1,0,0,1))
	check(list("not a color", null, /obj), IDENTITY)

	// One text is the same as that color without a list
	check(list("#ff0000"), list(1,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,1, 0,0,0,0))
	check(list("#ff000033"), list(1,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0.2, 0,0,0,0))
	check(list("not a color"), IDENTITY)
	check(list(null), IDENTITY)
	check(list(), IDENTITY)

	// The long ones may miss some of the last row or have too much, and what isn't a number is 0
	check(list(2,0,0, 0,1,0, 0,0,1, 0.5), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5,0,0,0))
	check(list(2,0,0, 0,1,0, 0,0,1, 0.5,0.25), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5,0.25,0,0))
	check(list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0.5,0,0,0))
	check(list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0.5, 3), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0.5))
	check(list(2,"#ffffff",null, 0,1,0, 0,0,1), list(2,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	check(list(0.5,0,0, 0,0.5,0, 0,0,0.5), list(0.5,0,0,0, 0,0.5,0,0, 0,0,0.5,0, 0,0,0,1, 0,0,0,0))

	// The rest leaves the filter without a color, and isn't an error
	for(var/list/bad in list(list(0), list(0, 0), list("#ff0000", "#ff0000"), new /list(6), new /list(8), new /list(13), new /list(15)))
		check(bad, IDENTITY)

/proc/check(list/given, list/expected)
	var/dm_filter/F = filter(type = "color", color = given)
	check_same(given, F.color, expected)
	F = filter(type = "color", color = "#ff0000")
	F.color = given
	check_same(given, F.color, expected)

/proc/check_same(list/given, list/got, list/expected)
	for(var/i in 1 to 20)
		if(abs(got[i] - expected[i]) > 0.0001)
			CRASH("[json_encode(given)] gave [json_encode(got)], not [json_encode(expected)]")
