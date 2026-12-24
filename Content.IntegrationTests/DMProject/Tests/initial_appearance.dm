// The initial appearance is the one the type has, whatever happened to the instance
/obj/initial_appearance
	name = "initial"
	desc = "as defined"
	icon = 'icons.dmi'
	icon_state = "mob"
	color = "#ff0000"
	dir = EAST
	pixel_x = 7

/obj/initial_appearance/New()
	..()
	name = "changed"
	icon_state = "changed"
	color = null

/obj/initial_appearance/verb/own_verb()

/obj/initial_appearance_target/verb/target_verb()

/turf/initial_appearance
	name = "a turf"

/area/initial_appearance
	name = "an area"

/image/initial_appearance
	name = "an image"

/datum/initial_appearance
	var/appearance = "its own var"

var/global/initial_appearance_global = /obj/initial_appearance::appearance

/datum/unit_test/initial_appearance/proc/check(obj/A)
	ASSERT(!isnull(A))
	ASSERT(A.name == "initial")
	ASSERT(A.desc == "as defined")
	ASSERT(A.icon == 'icons.dmi')
	ASSERT(A.icon_state == "mob")
	ASSERT(A.color == "#ff0000")
	ASSERT(A.pixel_x == 7)

/datum/unit_test/initial_appearance/RunTest()
	var/obj/path = /obj/initial_appearance
	var/obj/instance = new path(locate(1, 1, 1))
	ASSERT(instance.name == "changed")

	check(initial(path.appearance))
	check(initial(instance.appearance))
	check(initial(instance.vars["appearance"]))
	check(path.appearance)
	check(path::appearance)
	check(/obj/initial_appearance::appearance)
	check(initial_appearance_global)

	// Each is a copy, so changing what uses it doesn't change the type's
	var/obj/target = new /obj/initial_appearance_target(locate(1, 1, 1))
	target.dir = WEST
	target.appearance = initial(path.appearance)
	check(target)
	ASSERT(target.dir == WEST)
	target.icon_state = "changed"
	target.name = "changed"
	check(initial(path.appearance))

	// The verbs aren't part of it
	ASSERT(target.verbs.len == 1)
	ASSERT(target.verbs[1] == /obj/initial_appearance_target/verb/target_verb)

	var/image/I = image(icon = null)
	I.appearance = initial(path.appearance)
	check(I)

	instance.appearance = initial(instance.appearance)
	check(instance)

	// Every type that has an appearance
	var/list/names = list(
		/turf/initial_appearance = "a turf",
		/area/initial_appearance = "an area",
		/image/initial_appearance = "an image")
	for(var/atom/type_path as anything in names)
		var/atom/initial_appearance = initial(type_path.appearance)
		ASSERT(initial_appearance.name == names[type_path])

	// A datum's var of that name is a normal one
	var/datum/initial_appearance/D = new
	D.appearance = "changed"
	ASSERT(initial(D.appearance) == "its own var")
