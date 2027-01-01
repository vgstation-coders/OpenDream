// opendream_sky() makes skies that light the turfs under them whose area has opendream_outdoors set, as clients draw them.
// opendream_lumcount() and view() see that light. Not in BYOND.
/area/opendream_sky_outdoors
	luminosity = 0 // Lit only by the sky
	opendream_outdoors = 1
/area/opendream_sky_indoors
	luminosity = 0

/turf/opendream_sky_wall
	opacity = 1

/mob/opendream_sky_mob

/datum/unit_test/opendream_sky/proc/T(x, y)
	return locate(x, y, 3)

/datum/unit_test/opendream_sky/RunTest()
	// Other tests can leave the world smaller
	var/old_maxx = world.maxx
	var/old_maxy = world.maxy
	world.maxx = max(world.maxx, 5)
	world.maxy = max(world.maxy, 5)

	var/turf/first = T(1, 1)
	var/area/old_area = first.loc
	var/area/inside = areas_by_type[/area/opendream_sky_indoors]
	var/area/outside = areas_by_type[/area/opendream_sky_outdoors]
	ASSERT(!inside.opendream_outdoors)
	ASSERT(outside.opendream_outdoors)

	// Open ground to the west, a building to the east
	for(var/turf/X in block(T(1, 1), T(3, 5)))
		outside.contents += X
	for(var/turf/X in block(T(4, 1), T(5, 5)))
		inside.contents += X
	ASSERT(opendream_lumcount(T(2, 3)) == 0)

	var/sky = opendream_sky(null, T(1, 1), T(5, 5), "#ffffff", 0.5)
	ASSERT(isnum(sky))

	// The ground outside is lit evenly, with the sky's light. The edge of the map is drawn darker, as nothing is past it.
	var/lit = opendream_lumcount(T(2, 3))
	ASSERT(lit == 0.5)
	ASSERT(opendream_lumcount(T(2, 2)) == lit)
	ASSERT(opendream_lumcount(T(2, 4)) == lit)
	var/edge = opendream_lumcount(T(1, 3))
	ASSERT(edge < lit)
	ASSERT(edge > 0)

	// It gets one turf in, as far as vgstation13's outdoor lights do in BYOND
	var/inside_near = opendream_lumcount(T(4, 3))
	ASSERT(inside_near < lit)
	ASSERT(inside_near > 0.01)
	ASSERT(opendream_lumcount(T(5, 3)) == 0)

	// A wall keeps it out
	for(var/y in 1 to 5)
		new /turf/opendream_sky_wall(T(3, y))
	ASSERT(opendream_lumcount(T(4, 3)) == 0)
	for(var/y in 1 to 5)
		new /turf(T(3, y))
	ASSERT(opendream_lumcount(T(4, 3)) == inside_near)

	// A turf leaves the outdoors with its area, as when a shuttle lands on it
	inside.contents += T(2, 3)
	ASSERT(opendream_lumcount(T(2, 3)) < lit)
	outside.contents += T(2, 3)
	ASSERT(opendream_lumcount(T(2, 3)) == lit)

	// The whole area goes indoors and back
	outside.opendream_outdoors = 0
	ASSERT(opendream_lumcount(T(2, 3)) == 0)
	outside.opendream_outdoors = 1
	ASSERT(opendream_lumcount(T(2, 3)) == lit)

	// Another color at once, then a fade that starts from it
	opendream_sky(sky, T(1, 1), T(5, 5), "#ff0000", 0.5)
	var/red = opendream_lumcount(T(2, 3))
	ASSERT(red < lit)
	ASSERT(opendream_sky(sky, T(1, 1), T(5, 5), "#ffffff", 0.5, 600) == sky)
	ASSERT(opendream_lumcount(T(2, 3)) == red)
	opendream_sky(sky, T(1, 1), T(5, 5), "#ffffff", 0.5)
	ASSERT(opendream_lumcount(T(2, 3)) == lit)

	// Its weather is only for show, so DM code finds the same light
	ASSERT(opendream_weather(sky, "rain", 1, 1, 3, 0) == TRUE)
	ASSERT(opendream_lumcount(T(2, 3)) == lit)
	ASSERT(opendream_lightning(sky) == TRUE)
	ASSERT(opendream_lumcount(T(2, 3)) == lit)
	ASSERT(opendream_weather(sky, null) == TRUE)

	// A newer sky over some of it lights that part
	var/bright = opendream_sky(null, T(1, 1), T(1, 5), "#ffffff", 1)
	ASSERT(bright != sky)
	ASSERT(opendream_lumcount(T(1, 3)) > lit)
	ASSERT(isnull(opendream_sky(bright)))
	ASSERT(opendream_lumcount(T(1, 3)) == edge)

	// The turfs outdoors are seen in the dark while the sky has light, and so are those indoors that it gets to
	var/mob/opendream_sky_mob/M = new(T(5, 3))
	M.see_in_dark = 0
	ASSERT(T(1, 1) in view(5, M))
	ASSERT(opendream_lumcount(T(4, 1)) > 0.01)
	ASSERT(T(4, 1) in view(5, M))
	ASSERT(!(T(5, 1) in view(5, M)))
	opendream_sky(sky, T(1, 1), T(5, 5), "#000000")
	ASSERT(!(T(1, 1) in view(5, M)))
	ASSERT(!(T(4, 1) in view(5, M)))
	del(M)

	// Removing it takes its light away
	ASSERT(isnull(opendream_sky(sky)))
	ASSERT(opendream_lumcount(T(2, 3)) == 0)
	ASSERT(opendream_weather(sky, "snow") == FALSE)
	ASSERT(opendream_lightning(sky) == FALSE)

	var/failed = FALSE
	try
		opendream_weather(sky, "frogs")
	catch
		failed = TRUE
	ASSERT(failed)

	failed = FALSE
	try
		opendream_sky(null, T(1, 1), T(2, 2), "not a color")
	catch
		failed = TRUE
	ASSERT(failed)

	failed = FALSE
	try
		opendream_sky(null, T(1, 1), locate(2, 2, 2))
	catch
		failed = TRUE
	ASSERT(failed)

	for(var/turf/X in block(T(1, 1), T(5, 5)))
		old_area.contents += X
	world.maxx = old_maxx
	world.maxy = old_maxy
