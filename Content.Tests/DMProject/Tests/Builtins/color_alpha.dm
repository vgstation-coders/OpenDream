// RETURN TRUE

// Results match BYOND 516: only a color with an alpha component changes alpha.
// (A mutable_appearance is used because movables have no appearance in the test environment;
// animate() sets color through the same code path.)
/proc/RunTest()
	var/mutable_appearance/MA = new
	MA.alpha = 10
	MA.color = null
	ASSERT(MA.alpha == 10)
	MA.color = "#ff0000"
	ASSERT(MA.alpha == 10)
	MA.color = ""
	ASSERT(MA.alpha == 10)
	ASSERT(isnull(MA.color))

	MA.color = "#ff000080"
	ASSERT(MA.alpha == 128)
	ASSERT(MA.color == "#ff0000")
	MA.color = null
	ASSERT(MA.alpha == 128)

	MA.alpha = 10
	MA.color = rgb(0, 0, 255, 51)
	ASSERT(MA.alpha == 51)
	MA.color = "#00f"
	ASSERT(MA.alpha == 51)
	MA.color = "#00f8"
	ASSERT(MA.alpha == 136)
	return TRUE
