// NaN != NaN in BYOND
#define isnan(x) ( (x) != (x) )

/proc/RunTest()
	ASSERT(text2num(null) == null)
	ASSERT(text2num("") == null)
	ASSERT(text2num(".") == null)
	ASSERT(text2num("-") == null)
	ASSERT(text2num("+") == null)

	ASSERT(text2num("12") == 12)
	ASSERT(text2num("+12") == 12)
	ASSERT(text2num("-12") == -12)
	ASSERT(text2num("0") == 0)
	ASSERT(text2num("1.0") == 1)
	ASSERT(text2num("1.2344") == 1.2344)
	ASSERT(text2num("0.0") == 0)
	ASSERT(text2num(".4") == 0.4)

	ASSERT(text2num("Z", 36) == 35)
	ASSERT(text2num("A", 16) == 10)
	ASSERT(text2num("z", 36) == 35)
	ASSERT(text2num("a", 16) == 10)

	ASSERT(text2num("F.A", 16) == 15.625)
	ASSERT(text2num("f.a", 16) == 15.625)
	ASSERT(text2num("F.A", 15) == null)
	ASSERT(text2num("Z.0", 36) == 35)

	ASSERT(text2num("F..A", 16) == 15)
	ASSERT(text2num("4 2") == 4)

	ASSERT(text2num("0xA") == 10)
	ASSERT(text2num("0xA", 16) == 10)
	ASSERT(text2num("0xA", 15) == 0)
	ASSERT(text2num("0xA", 36) == 1198)

	ASSERT(text2num("nan") == null)
	ASSERT(text2num(" -nansomething") == null)

	ASSERT(text2num("a") == null)
	ASSERT(text2num("A") == null)
	ASSERT(text2num("a", 11) == 10)
	ASSERT(text2num("A", 11) == 10)

	// Only a number right after it makes the E an exponent
	ASSERT(text2num("5e+006") == 5000000)
	ASSERT(text2num("1e+007") == 10000000)
	ASSERT(text2num("1e7") == 10000000)
	ASSERT(text2num("-2.5E3") == -2500)
	ASSERT(text2num("25e-2") == 0.25)
	ASSERT(text2num(".5e1") == 5)
	ASSERT(text2num("5.e1") == 50)
	ASSERT(text2num("5e") == 5)
	ASSERT(text2num("5e+") == 5)
	ASSERT(text2num("5e 3") == 5)
	ASSERT(text2num("5ex") == 5)
	ASSERT(text2num("5e2.5") == 500)
	ASSERT(text2num("5e2e3") == 500)
	ASSERT(text2num("e5") == null)
	ASSERT(text2num("007") == 7)
	ASSERT(text2num("\t\n 7 \n") == 7)
	ASSERT(text2num("- 7") == null)
	ASSERT(text2num("#ff") == null)

	// Too large for a number, or too small for one
	ASSERT(text2num("3.4e38") == 3.4e38)
	ASSERT(text2num("3.5e38") == null)
	ASSERT(text2num("1e999999999") == null)
	ASSERT(text2num("1e-999999999") == 0)
	ASSERT(text2num("0e999999999") == 0)

	// All of the digits count
	ASSERT(text2num("1234567.0000000000000000000000001") == 1234567)
	ASSERT(text2num("100000000000000000000") == 1e20)
	ASSERT(text2num("0.00000000000000000001") == 1e-20)

	// Hexadecimal is read like C does
	ASSERT(text2num("-0x1F") == -31)
	ASSERT(text2num("0X1f") == 31)
	ASSERT(text2num("0x1.8") == 1.5)
	ASSERT(text2num("0x1e3") == 483)
	ASSERT(text2num("0x1p4") == 16)
	ASSERT(text2num("0x1p999999999") == null)

	// With another radix, E is a digit or multiplies by a power of that radix
	ASSERT(text2num("1e3", 16) == 483)
	ASSERT(text2num("1e3", 2) == 8)
	ASSERT(text2num("1e3", 8) == 512)
	ASSERT(text2num("7e-1", 8) == 0.875)
	ASSERT(text2num("1e3", 10) == 1000)
	ASSERT(text2num("102", 2) == 2)
	ASSERT(text2num("2", 2) == null)

	// Only text and numbers have one
	ASSERT(text2num(12.5) == 12.5)
	ASSERT(text2num(/datum) == null)
	ASSERT(text2num(list(1)) == null)

	// What num2text() writes is read back the same
	for (var/number in list(5000000, 1.5e10, -1.5e-10, 1234567, 0.1, 16777216, 3.4e38, 1.2e-38))
		ASSERT(text2num(num2text(number, 9)) == number)
		ASSERT(text2num(num2text(number)) == text2num("[text2num(num2text(number))]"))
