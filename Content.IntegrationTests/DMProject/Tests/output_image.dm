// Used by GameTests.OutputImage.cs. Sending someone an image adds it to their client.images.

/obj/output_image/proc/make(name, turf/T)
	var/image/I = image('screen_flick.dmi', T, "still")
	I.name = name
	return I

/obj/output_image/proc/names(client/C)
	. = list()
	for(var/image/I in C.images)
		. += I.name
	return jointext(., ",")

// What's in client.images after each step. BYOND 516.1689 gives the same.
/obj/output_image/proc/do_steps(client/C, turf/T)
	var/image/a = make("a", T)
	var/image/b = make("b", T)
	var/list/steps = list()

	C.images.Cut()
	C.images += make("first", T)
	C << a
	C.mob << b
	steps += "client, mob: [names(C)]"
	C << a
	steps += "twice: [names(C)]"
	C.images -= a
	steps += "remove: [names(C)]"
	del(b)
	steps += "delete: [names(C)]"
	list(C, null, C.mob) << make("c", T)
	world << make("d", T)
	C.mob.loc << make("e", T)
	C.mob.loc.loc << make("f", T)
	steps += "list, world, turf, area: [names(C)]"
	C << output(make("g", T), null)
	C << output(make("h", T), "nothing.here")
	steps += "output(): [names(C)]"
	src << make("i", T)
	null << make("j", T)
	C << list(make("k", T))
	steps += "nobody, list of images: [names(C)]"
	C.images = list(make("l", T))
	steps += "assign: [names(C)]"
	C << make("m", T) // Nothing but client.images has these two now
	return jointext(steps, "\n")
