// opendream_lumcount() is how bright the lights made with opendream_light() make a turf, as clients draw them. Not in BYOND.
/obj/opendream_lumcount_test
/obj/opendream_lumcount_test/opaque
	opacity = 1
/obj/opendream_lumcount_test/opaque/invisible
	invisibility = 30

/turf/opendream_lumcount_wall
	opacity = 1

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

	// An opaque turf casts a shadow too. It shows the light on the brightest floor beside it.
	var/turf/spot = T(2, 3)
	var/old_type = spot.type
	new /turf/opendream_lumcount_wall(spot)
	ASSERT(opendream_lumcount(T(3, 3)) < near)
	ASSERT(opendream_lumcount(T(2, 3)) == opendream_lumcount(T(1, 3)))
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
	world.maxx = old_maxx
	world.maxy = old_maxy
