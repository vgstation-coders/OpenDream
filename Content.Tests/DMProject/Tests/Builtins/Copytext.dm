
/proc/RunTest()
	var/test_string = "wubba lubba dub dub}"
	var/arbitrary_start = 4
	var/lena = length(test_string[arbitrary_start])
	var/lenb = -length(copytext_char(test_string, -1))
	test_string = copytext(test_string, arbitrary_start + lena, -1)
	ASSERT(test_string == "a lubba dub dub")
	ASSERT(lena == 1)
	ASSERT(lenb == -1)

	// Ranges, checked against BYOND 516.1675
	ASSERT(copytext("abc", 1, 0) == "abc")
	ASSERT(copytext("abc", 3, 2) == "")
	ASSERT(copytext("abc", 2, 2) == "")
	ASSERT(copytext("abc", 4, 0) == "")
	ASSERT(copytext("abc", 5, 7) == "")
	ASSERT(copytext("abc", 2, 10) == "bc")
	ASSERT(copytext("abc", -1, 0) == "c")
	ASSERT(copytext("abc", -5, 0) == "abc")
	ASSERT(copytext("abc", 0, 0) == "")
	ASSERT(copytext("abc", 2, -1) == "b")
	ASSERT(copytext("abc", 3, -2) == "")
	ASSERT(copytext("abc", -2, -1) == "b")
	ASSERT(copytext("", 2, 0) == "")
	ASSERT(copytext("abc", 1, -5) == "")
	ASSERT(copytext("abc", 4, 2) == "")
