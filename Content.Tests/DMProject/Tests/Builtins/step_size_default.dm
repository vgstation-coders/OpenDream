// step_size defaults to world.icon_size (a full tile), like BYOND. SS13 code scales glide_size by step_size / icon_size.
/obj/stepper
	step_size = 8

/proc/RunTest()
	var/obj/O = new
	ASSERT(O.step_size == world.icon_size)
	ASSERT(O.glide_size == 0)

	O.step_size = 4
	ASSERT(O.step_size == 4)

	var/obj/stepper/S = new
	ASSERT(S.step_size == 8)
