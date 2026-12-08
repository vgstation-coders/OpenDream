// Tests darkness in view(), oview(), viewers() and hearers(): luminosity, lit areas, see_in_dark and sight.
// The expected results are what BYOND 516 returns for the same setups.

/area/lum_test_dark
	luminosity = 0
/area/lum_test_lit
	luminosity = 1

/turf/lum_test_wall
	opacity = 1

/obj/lum_test_thing
/mob/lum_test_mob

/datum/unit_test/view_luminosity
	var/test_z = 2
	var/list/made = list()

/datum/unit_test/view_luminosity/proc/T(dx, dy)
	return locate(3 + dx, 3 + dy, test_z)

/datum/unit_test/view_luminosity/proc/make_thing(dx, dy, lum = 0)
	var/obj/lum_test_thing/O = new(T(dx, dy))
	O.luminosity = lum
	made += O
	return O

/datum/unit_test/view_luminosity/proc/make_mob(dx, dy, sid, sight_flags = 0)
	var/mob/lum_test_mob/M = new(T(dx, dy))
	M.see_in_dark = sid
	M.sight = sight_flags
	made += M
	return M

/datum/unit_test/view_luminosity/proc/reset(area/turf_area)
	for(var/atom/movable/A in made)
		del(A)
	made.Cut()
	var/area/dark = areas_by_type[/area/lum_test_dark]
	dark.luminosity = 0
	for(var/turf/X in block(locate(1, 1, test_z), locate(5, 5, test_z)))
		if(X.type != /turf)
			new /turf(X)
		if(X.loc != turf_area)
			turf_area.contents += X

/datum/unit_test/view_luminosity/proc/check(name, list/L, list/expected_turfs, list/expected_others)
	var/list/got_turfs = list()
	for(var/turf/X in L)
		got_turfs += X
	var/list/got_others = L - got_turfs
	if(length(got_turfs ^ expected_turfs) || length(got_others ^ expected_others))
		CRASH("[name]: expected [expected_turfs.len] turfs and [jointext(expected_others, ",")], got [got_turfs.len] turfs and [jointext(got_others, ",")]")

/datum/unit_test/view_luminosity/RunTest()
	// Borrow a z-level and put it back afterwards
	var/list/old_types = list()
	var/list/old_areas = list()
	for(var/turf/X in block(locate(1, 1, test_z), locate(5, 5, test_z)))
		old_types[X] = X.type
		old_areas[X] = X.loc

	var/area/dark = areas_by_type[/area/lum_test_dark]
	var/area/lit = areas_by_type[/area/lum_test_lit]
	reset(dark)

	// Nothing is lit and the mob can't see in the dark: it doesn't even see itself
	var/mob/M = make_mob(0, 0, 0)
	check("sid 0", view(2, M), list(), list())

	// see_in_dark 2 lights the mob's tile and those next to it
	reset(dark)
	M = make_mob(0, 0, 2)
	check("sid 2", view(2, M), block(T(-1, -1), T(1, 1)), list(dark, M))

	// A light of luminosity 2 lights its tile and the ones next to it
	reset(dark)
	M = make_mob(0, 0, 0)
	var/obj/lamp = make_thing(2, 0, 2)
	check("lamp", view(2, M), block(T(1, -1), T(2, 1)), list(dark, lamp))

	// A wall next to a light of 2 the mob can see is lit, but the light doesn't pass it
	reset(dark)
	new /turf/lum_test_wall(T(1, 0))
	M = make_mob(0, 0, 0)
	lamp = make_thing(0, 0, 2)
	check("lit wall", view(2, M), block(T(-1, -1), T(1, 1)), list(dark, M, lamp))

	// Turfs in a lit area are seen in the dark
	reset(dark)
	for(var/dy in -2 to 2)
		lit.contents += T(2, dy)
	M = make_mob(0, 0, 0)
	check("lit area", view(2, M), block(T(2, -2), T(2, 2)), list(lit))

	// ...and so is everything when the area is made lit
	reset(dark)
	M = make_mob(0, 0, 0)
	dark.luminosity = 1
	check("area made lit", view(2, M), block(T(-2, -2), T(2, 2)), list(dark, M))

	// Seeing turfs, objs and mobs shows everything in range; being blind shows nothing at all
	reset(dark)
	M = make_mob(0, 0, 0, SEE_TURFS|SEE_OBJS|SEE_MOBS)
	var/obj/far = make_thing(-2, 2)
	check("observer sight", view(2, M), block(T(-2, -2), T(2, 2)), list(dark, M, far))
	M.sight = BLIND
	M.see_in_dark = 8
	check("blind", view(2, M), list(), list())

	// oview() from a mob leaves out only the mob
	reset(dark)
	M = make_mob(0, 0, 2)
	var/obj/under = make_thing(0, 0)
	check("oview", oview(2, M), block(T(-1, -1), T(1, 1)), list(dark, under))

	// viewers() needs the target lit, or a sight flag for its type; hearers() only a line of sight
	reset(dark)
	var/obj/target = make_thing(0, 0)
	var/mob/plain = make_mob(-2, 0, 0)
	var/mob/objseer = make_mob(2, 0, 0, SEE_OBJS)
	var/mob/darkseer = make_mob(0, 2, 3)
	check("viewers", viewers(2, target), list(), list(objseer, darkseer))
	check("hearers", hearers(2, target), list(), list(plain, objseer, darkseer))

	reset(dark)
	for(var/turf/X in old_types)
		var/turf_type = old_types[X]
		if(X.type != turf_type)
			new turf_type(X)
		var/area/turf_area = old_areas[X]
		if(X.loc != turf_area)
			turf_area.contents += X
