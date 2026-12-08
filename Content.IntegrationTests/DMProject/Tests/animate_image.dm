// animate() sets an image's vars to their end values right away, while clients are sent the transition
/datum/unit_test/animate_image/RunTest()
	var/image/I = image('icons.dmi', "mob")
	I.alpha = 0
	I.pixel_y = 4

	animate(I, alpha = 255, pixel_y = 15, time = 2)
	ASSERT(I.alpha == 255)
	ASSERT(I.pixel_y == 15)

	animate(I, alpha = 0, time = 7, flags = ANIMATION_PARALLEL)
	ASSERT(I.alpha == 0)
	ASSERT(I.pixel_y == 15)

	animate(I, pixel_y = 26, time = 2)
	ASSERT(I.alpha == 0)
	ASSERT(I.pixel_y == 26)
