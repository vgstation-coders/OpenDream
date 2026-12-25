// BYOND only compiles bloom:threshold if something has such a var
/datum/has_threshold/var/threshold

// What a filter has if it isn't given
/proc/RunTest()
	var/dm_filter/F = filter(type="displace")
	ASSERT(F.size == 0)

	F = filter(type="drop_shadow")
	ASSERT(F:x == 1 && F:y == -1 && F.size == 0 && F:offset == 0)
	ASSERT(F.color == "#00000080" && F:alpha == 128)

	F = filter(type="bloom")
	ASSERT(F.size == 0 && F:offset == 0 && F:alpha == 0)

	F = filter(type="rays")
	ASSERT(F:density == 20)
	ASSERT(filter(type="angular_blur"):size == 0.01)
	ASSERT(filter(type="radial_blur"):size == 1)

	// Their alpha is that of the color, whichever was given last
	F = filter(type="drop_shadow", color="#ff000040")
	ASSERT(F:alpha == 64)
	F:alpha = 255
	ASSERT(F.color == "#ff0000")
	F = filter(type="drop_shadow", color="#ff0000", alpha=64)
	ASSERT(F.color == "#ff000040")
	F = filter(type="outline", color="#ff0000")
	F:alpha = 128
	ASSERT(F.color == "#ff000080")
	F.color = "#00ff00"
	ASSERT(F:alpha == 255)
	var/bloom = filter(type="bloom", threshold="#dddddd") // Or that of its threshold
	ASSERT(bloom:alpha == 255)
	bloom:alpha = 64
	ASSERT(bloom:threshold == "#dddddd40")

	ASSERT(WAVE_SIDEWAYS == 1 && WAVE_BOUNDED == 2)
	ASSERT(FILTER_OVERLAY == 1 && FILTER_UNDERLAY == 2)
