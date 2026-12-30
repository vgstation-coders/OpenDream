// How close walk_to() gets with a Min, and how far walk_away() goes with a Max. Passes in BYOND 516 too.

/datum/unit_test/walk_range/RunTest()
	var/turf/target = locate(1, 1, 1)
	var/list/walkers = list()

	for (var/max in 1 to 3)
		var/mob/walker = new(locate(2, 2, 1))
		walker.density = 0
		walk_away(walker, target, max, 1)
		walkers[walker] = max + 1
	for (var/min in 1 to 3)
		var/mob/walker = new(locate(5, 5, 1))
		walker.density = 0
		walk_to(walker, target, min, 1)
		walkers[walker] = min

	// It walks away from the tile it stands on too, in any direction
	var/turf/center = locate(3, 3, 1)
	var/mob/bouncer = new(center)
	bouncer.density = 0
	walk_away(bouncer, center, 1)

	sleep(6)
	if (get_dist(bouncer, center) != 2)
		CRASH("A mob ended its walk away from its own tile [bouncer.loc == center ? 0 : get_dist(bouncer, center)] tiles away, not 2")
	del(bouncer)
	for (var/mob/walker in walkers)
		var/distance = get_dist(walker, target)
		if (distance != walkers[walker])
			CRASH("A mob ended its walk [distance] tiles away, not [walkers[walker]]")
		del(walker)
