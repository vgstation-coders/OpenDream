// Negative numbers are written like positive ones: whole ones in full up to 2 ** 24, the rest with 6 digits
/proc/RunTest()
	check(-999999, "-999999")
	check(-1000000, "-1000000")
	check(-4326314, "-4326314")
	check(-16777215, "-16777215")
	check(-16777218, "-1.67772e+07")
	check(-99999999, "-1e+08")
	check(-1234567.5, "-1.23457e+06")
	check(-999999.9, "-1e+06")
	check(-0.000001, "-1e-06")
	check(-1.5, "-1.5")

	// Zero has no sign, except in num2text()
	var/negative_zero = 0
	negative_zero *= -1
	check(negative_zero, "0")
	ASSERT(num2text(negative_zero) == "-0")
	ASSERT(num2text(negative_zero, 6) == "-0")
	ASSERT(json_encode(list(negative_zero, "a")) == "\[0,\"a\"]")
	ASSERT(json_encode(matrix(1, negative_zero, 0, 0, 1, 0)) == "\[1,0,0,0,1,0]")

/proc/check(number, text)
	ASSERT("[number]" == text)
	ASSERT("a[number]b" == "a[text]b")
	ASSERT(text("[]", number) == text)
	ASSERT(jointext(list(number, number), ",") == "[text],[text]")
	ASSERT(list2params(list("a" = number)) == "a=[url_encode(text)]")
	ASSERT(json_encode(list("[number]" = 1)) == "{\"[text]\":1}")
