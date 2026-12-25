// opendream_lumcount() is how bright the lights made with opendream_light() make a turf, as clients draw them. Not in BYOND.
/obj/opendream_lumcount_test
/obj/opendream_lumcount_test/opaque
	opacity = 1
/obj/opendream_lumcount_test/opaque/invisible
	invisibility = 30

/turf/opendream_lumcount_wall
	opacity = 1

/area/opendream_lumcount_dark
	luminosity = 0

/mob/opendream_lumcount_mob
	see_in_dark = 0

/datum/unit_test/opendream_lumcount/proc/T(x, y)
	return locate(x, y, 3)

/datum/unit_test/opendream_lumcount/RunTest()
	// Other tests can leave the world smaller
	var/old_maxx = world.maxx
	var/old_maxy = world.maxy
	world.maxx = max(world.maxx, 5)
	world.maxy = max(world.maxy, 5)

	ASSERT(opendream_lumcount(T(3, 3)) == 0)

	var/obj/lamp = new /obj/opendream_lumcount_test(T(1, 3))
	var/light = opendream_light(null, lamp, 5)
	var/at_lamp = opendream_lumcount(T(1, 3))
	var/near = opendream_lumcount(T(3, 3))
	var/far = opendream_lumcount(T(5, 3))
	ASSERT(at_lamp < 1)
	ASSERT(at_lamp > near)
	ASSERT(near > far)
	ASSERT(far > 0)

	// A movable is as lit as the turf it's on. Anything else isn't lit at all.
	ASSERT(opendream_lumcount(lamp) == at_lamp)
	var/obj/inside = new /obj/opendream_lumcount_test(lamp)
	ASSERT(isnull(opendream_lumcount(inside)))
	var/turf/middle = T(3, 3)
	ASSERT(isnull(opendream_lumcount(middle.loc)))
	ASSERT(isnull(opendream_lumcount(null)))
	del(inside)

	// Something opaque in the way casts a shadow, until it's moved or can be seen through
	var/obj/blocker = new /obj/opendream_lumcount_test/opaque(T(2, 3))
	ASSERT(opendream_lumcount(T(3, 3)) < near)
	blocker.loc = null
	ASSERT(opendream_lumcount(T(3, 3)) == near)
	blocker.loc = T(2, 3)
	ASSERT(opendream_lumcount(T(3, 3)) < near)
	blocker.opacity = 0
	ASSERT(opendream_lumcount(T(3, 3)) == near)

	// Unless players couldn't see it anyway
	var/obj/unseen = new /obj/opendream_lumcount_test/opaque/invisible(T(2, 3))
	ASSERT(opendream_lumcount(T(3, 3)) == near)

	// An opaque turf casts a shadow too. It has the light on its corners, as in vgstation13's lighting in BYOND: here that's on
	// the lamp's side.
	var/turf/spot = T(2, 3)
	var/old_type = spot.type
	new /turf/opendream_lumcount_wall(spot)
	ASSERT(opendream_lumcount(T(3, 3)) < near)
	ASSERT(opendream_lumcount(T(2, 3)) > 0)
	ASSERT(opendream_lumcount(T(2, 3)) < opendream_lumcount(T(1, 3)))
	new old_type(spot)
	ASSERT(opendream_lumcount(T(3, 3)) == near)

	// The light moves with what it's on
	lamp.loc = T(5, 3)
	ASSERT(opendream_lumcount(T(5, 3)) > opendream_lumcount(T(3, 3)))
	ASSERT(abs(opendream_lumcount(T(5, 3)) - at_lamp) < 0.001)
	ASSERT(abs(opendream_lumcount(T(1, 3)) - far) < 0.001)

	// Brighter, then colored
	opendream_light(light, lamp, 5, 2)
	ASSERT(opendream_lumcount(T(5, 3)) > at_lamp)
	opendream_light(light, lamp, 5, 1, "#ff0000")
	ASSERT(opendream_lumcount(T(5, 3)) < at_lamp)

	// Removing the light takes it away, as does deleting what it's on
	opendream_light(light)
	ASSERT(opendream_lumcount(T(5, 3)) == 0)
	light = opendream_light(null, lamp, 5)
	ASSERT(opendream_lumcount(T(5, 3)) > 0)
	del(lamp)
	ASSERT(opendream_lumcount(T(5, 3)) == 0)
	opendream_light(light)

	del(blocker)
	del(unseen)

	// A turf is seen by the light on it, which doesn't get around corners: the lamp and the mob have a wall between them that's
	// open at the top. vgstation13's lighting in BYOND leaves the mob's side dark too.
	var/area/old_area = middle.loc
	var/area/opendream_lumcount_dark/dark = new
	for(var/turf/X in block(T(1, 1), T(5, 5)))
		dark.contents += X
	for(var/y in 1 to 4)
		new /turf/opendream_lumcount_wall(T(3, y))
	lamp = new /obj/opendream_lumcount_test(T(1, 1))
	var/mob/opendream_lumcount_mob/M = new(T(5, 1))
	ASSERT(!(T(5, 2) in view(5, M)))
	ASSERT(!(M in viewers(5, T(5, 2))))

	light = opendream_light(null, lamp, 5)
	ASSERT(opendream_lumcount(T(1, 2)) > 0.01)
	ASSERT(!(T(1, 2) in view(5, M))) // Lit, but behind the wall
	ASSERT(opendream_lumcount(T(5, 2)) < 0.01)
	ASSERT(!(T(5, 2) in view(5, M)))
	ASSERT(!(M in viewers(5, T(5, 2))))

	lamp.loc = T(5, 4) // On the mob's side
	ASSERT(opendream_lumcount(T(5, 2)) > 0.01)
	ASSERT(T(5, 2) in view(5, M))
	ASSERT(M in viewers(5, T(5, 2)))

	// A dark turf isn't, not even on the way to a lit one. That's as in BYOND.
	lamp.loc = T(5, 5)
	opendream_light(light, lamp, 2)
	ASSERT(T(5, 5) in view(5, M))
	ASSERT(opendream_lumcount(T(5, 2)) == 0)
	ASSERT(!(T(5, 2) in view(5, M)))
	ASSERT(!(M in viewers(5, T(5, 2))))

	opendream_light(light)
	ASSERT(!(T(5, 2) in view(5, M)))
	ASSERT(!(M in viewers(5, T(5, 2))))

	del(M)
	del(lamp)
	for(var/y in 1 to 4)
		new old_type(T(3, y))
	for(var/turf/X in block(T(1, 1), T(5, 5)))
		old_area.contents += X
	world.maxx = old_maxx
	world.maxy = old_maxy
