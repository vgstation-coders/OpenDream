// \roman and \Roman with all kinds of values
/datum/named
	var/name = "thing"

/proc/check(value, expected)
	var/lower = "- \roman[value] -"
	var/upper = "- \Roman[value] -"
	if (lower != "- [expected] -")
		CRASH("\\roman of [json_encode(value)] is [lower] and not [expected]")
	if (upper != "- [isnum(value) && abs(value) < 10000 ? uppertext(expected) : expected] -")
		CRASH("\\Roman of [json_encode(value)] is [upper] and not [expected]")

/proc/RunTest()
	var/list/numbers = list(
		"i" = 1, "ii" = 2, "iii" = 3, "iv" = 4, "v" = 5, "vi" = 6, "viii" = 8, "ix" = 9, "x" = 10, "xiv" = 14, "xix" = 19,
		"xl" = 40, "xliv" = 44, "xlix" = 49, "l" = 50, "xc" = 90, "xcix" = 99, "cd" = 400, "cdxliv" = 444, "d" = 500,
		"cm" = 900, "cmxcix" = 999, "mcmxcix" = 1999, "mmmcmxcix" = 3999, "mmmm" = 4000, "mmmmmmmmmcmxcix" = 9999,
		"-i" = -1, "-iv" = -4, "-mmmmmmmmmcmxcix" = -9999
	)
	for (var/expected in numbers)
		check(numbers[expected], expected)

	// Rounded toward 0, which has no numeral
	check(0, "")
	check(0.9, "")
	check(-0.9, "")
	check(4.99, "iv")
	check(-4.99, "-iv")
	check(9999.9, "mmmmmmmmmcmxcix")

	// These stay numbers
	check(10000, "10000")
	check(10000.5, "10000.5")
	check(-10000, "-10000")
	check(123456, "123456")
	check(2147483647, "2.14748e+09")
	check(1.#INF, "inf")
	check(-1.#INF, "-inf")
	check(1.#IND, "-")

	// Nothing for what isn't a number
	check(null, "")
	check("", "")
	check("4", "")
	check("abc", "")
	check(list(4), "")
	check(/datum/named, "")
	check(new /datum/named, "")
	check(new /obj, "")

	// Only the next value
	ASSERT("\roman[4][4] \Roman [9] \roman x[7]" == "iv4  IX  xvii")
