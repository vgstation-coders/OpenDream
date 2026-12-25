// \th after all kinds of values
/datum/named
	var/name = "thing"

/proc/check(value, expected)
	var/ordinal = "- [value]\th -"
	if (ordinal != "- [expected] -")
		CRASH("[json_encode(value)]\th is [ordinal] and not [expected]")

/proc/RunTest()
	var/list/numbers = list(
		"0th" = 0, "1st" = 1, "2nd" = 2, "3rd" = 3, "4th" = 4, "9th" = 9, "10th" = 10,
		"11th" = 11, "12th" = 12, "13th" = 13, "14th" = 14, "20th" = 20, "21st" = 21, "22nd" = 22, "23rd" = 23, "24th" = 24,
		"100th" = 100, "101st" = 101, "102nd" = 102, "111th" = 111, "112th" = 112, "113th" = 113, "121st" = 121,
		"1011th" = 1011, "1021st" = 1021, "12345th" = 12345, "100011th" = 100011, "1000021st" = 1000021,
		"-1th" = -1, "-2th" = -2, "-21th" = -21, // Always th below 0
		"16777216th" = 16777216, "2147483392nd" = 2147483392, "-2147483392th" = -2147483392
	)
	for (var/expected in numbers)
		check(numbers[expected], expected)

	// Rounded toward 0
	check(0.9, "0th")
	check(-0.9, "0th")
	check(20.99, "20th")
	check(21.7, "21st")
	check(-1.9, "-1th")

	// More than fits in an integer
	check(2147483648, "-2147483648th")
	check(-2147483648, "-2147483648th")
	check(4294967296, "umpteenth")
	check(-4294967296, "-2147483647th")
	check(1.#INF, "umpteenth")
	check(-1.#INF, "-2147483647th")
	check(1.#IND, "-2147483648th")

	// Anything else counts as 0
	check(null, "0th")
	check("", "0th")
	check("21", "0th")
	check("abc", "0th")
	check(list(21), "0th")
	check(/datum/named, "0th")
	check(new /datum/named, "0th")
	check(new /obj, "0th")
	check(world, "0th")

	// It only replaces the value right in front of it
	var/text = "2"
	ASSERT("[text][21]\th [text][text]\th [21]\th 21[2]\th" == "221st 20th 21st 212nd")
