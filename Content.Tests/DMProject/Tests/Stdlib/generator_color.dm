/proc/RunTest()
	var/generator/gen = generator("color", "#123456", "#123456")
	for(var/i in 1 to 100)
		ASSERT(gen.Rand() == "#123456")

	gen = generator("color", "#ff000080", "#ff000080")
	ASSERT(gen.Rand() == "#ff000080")

	gen = generator("color", null, null)
	ASSERT(gen.Rand() == "#ffffff")

	gen = generator("color", "red", "blue")
	for(var/i in 1 to 20)
		var/color = gen.Rand()
		ASSERT(length(color) == 7)
		ASSERT(copytext(color, 4, 6) == "00")
		var/red = hex2num_(copytext(color, 2, 4))
		var/blue = hex2num_(copytext(color, 6))
		ASSERT(abs(red + blue - 255) <= 1)

/proc/hex2num_(hex)
	return text2num(hex, 16)
