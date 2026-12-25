// The initial transform is the one the type has, whatever happened to the instance, and is never null
/obj/initial_transform
	transform = matrix(2, 0.5, 3, 0, 4, 5)
	color = list(1,0,0, 0,1,0, 0,0,1, 0.5,0,0)

/obj/initial_transform/New()
	..()
	transform = matrix(9, 0, 0, 0, 9, 0)
	color = "#ff0000"

/obj/initial_transform/child

/obj/initial_transform/child/reset
	transform = null
	color = null

/obj/initial_transform_default

/obj/initial_transform_expression
	transform = matrix(1 + 1, 0, -(3), 0, 64 / 32, 0)

/obj/initial_transform_reference
	transform = /obj/initial_transform::transform
	color = /obj/initial_transform::color

/obj/initial_transform_null_rows
	color = list(null, null, null, null, "#ff0000")

// Not every color that BYOND takes can be read. One that can't be mustn't stop the server from starting (it's on map.dmm too).
/obj/initial_transform_odd_color
	color = list(1,0,0, 0,1,0, 0,0,1, 0)
	var/on_map = FALSE

/turf/initial_transform
	transform = matrix(2, 0.5, 3, 0, 4, 5)

/area/initial_transform
	transform = matrix(2, 0.5, 3, 0, 4, 5)

/mob/initial_transform
	transform = matrix(2, 0.5, 3, 0, 4, 5)

/image/initial_transform
	transform = matrix(2, 0.5, 3, 0, 4, 5)

/mutable_appearance/initial_transform
	transform = matrix(2, 0.5, 3, 0, 4, 5)

/datum/initial_transform
	var/transform = "its own var"

var/global/matrix/initial_transform_global = /obj/initial_transform::transform

/datum/unit_test/initial_transform/proc/check(matrix/M, a = 2, b = 0.5, c = 3, d = 0, e = 4, f = 5)
	ASSERT(istype(M))
	ASSERT(M.a == a && M.b == b && M.c == c && M.d == d && M.e == e && M.f == f)

/datum/unit_test/initial_transform/proc/check_identity(matrix/M)
	check(M, 1, 0, 0, 0, 1, 0)

/datum/unit_test/initial_transform/proc/check_color(list/color)
	ASSERT(istype(color))
	ASSERT(color.len == 20)
	ASSERT(color[1] == 1 && color[2] == 0 && color[16] == 1 && color[17] == 0.5)

/datum/unit_test/initial_transform/RunTest()
	// Those of the types themselves can't be found, and so not changed
	for (var/matrix/M)
		ASSERT(M == initial_transform_global || M.a != 2 || M.b != 0.5)

	var/obj/path = /obj/initial_transform
	var/obj/instance = new path(locate(1, 1, 1))
	ASSERT(instance.transform.a == 9)
	ASSERT(instance.color == "#ff0000")

	check(initial(path.transform))
	check(initial(instance.transform))
	check(initial(instance.vars["transform"]))
	check(path.transform)
	check(path::transform)
	check(/obj/initial_transform::transform)
	check(initial_transform_global)
	check_color(initial(path.color))
	check_color(initial(instance.color))

	// Each is a copy, so changing one doesn't change the type's
	var/matrix/copy = initial(path.transform)
	copy.Scale(5)
	copy.a = 77
	check(initial(path.transform))
	var/list/color_copy = initial(path.color)
	color_copy[17] = 77
	color_copy.len = 3
	check_color(initial(path.color))

	// It's part of the type's appearance
	var/image/I = image(path)
	check(I.transform)
	check_color(I.color)
	instance.appearance = path
	check(instance.transform)
	check_color(instance.color)

	// Types that take it from their parent, or don't set one
	path = /obj/initial_transform/child
	check(initial(path.transform))
	check_color(initial(path.color))
	path = /obj/initial_transform/child/reset
	check_identity(initial(path.transform))
	ASSERT(isnull(initial(path.color)))
	path = /obj/initial_transform_reference
	check(initial(path.transform))
	check_color(initial(path.color))
	path = /obj/initial_transform_null_rows
	var/list/null_rows = initial(path.color)
	ASSERT(null_rows.len == 20 && null_rows[1] == 1 && null_rows[16] == 1 && null_rows[17] == 1)
	path = /obj/initial_transform_odd_color
	var/list/odd_color = initial(path.color)
	ASSERT(isnull(odd_color) || odd_color.len == 20)
	var/obj/initial_transform_odd_color/odd = new path(locate(1, 1, 1))
	ASSERT(!odd.on_map)
	odd = locate(path) in locate(5, 5, 3)
	ASSERT(odd.on_map)
	path = /obj/initial_transform_expression
	check(initial(path.transform), 2, 0, -3, 0, 2, 0)
	for (var/obj/type_path as anything in list(/obj/initial_transform_default, /obj, /mob, /turf, /area, /image, /mutable_appearance))
		check_identity(initial(type_path.transform))

	// This gives what the type sets
	var/list/color = /obj/initial_transform::color
	ASSERT(color.len == 12 && color[10] == 0.5)
	ASSERT(isnull(/obj/initial_transform_default::transform))
	ASSERT(isnull(/obj/initial_transform/child/reset::transform))

	// Every type that has one
	for (var/obj/type_path as anything in list(/turf/initial_transform, /area/initial_transform, /mob/initial_transform, /image/initial_transform, /mutable_appearance/initial_transform))
		check(initial(type_path.transform))
	var/mob/M = new /mob/initial_transform(locate(1, 1, 1))
	check(M.transform)

	// A datum's var of that name is a normal one
	var/datum/initial_transform/D = new
	D.transform = "changed"
	ASSERT(initial(D.transform) == "its own var")
