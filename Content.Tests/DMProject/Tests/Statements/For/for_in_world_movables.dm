// Mobs are movables, so a loop over /atom/movable in the world finds them too

/mob/looked_for
/obj/looked_for

/proc/RunTest()
	var/mob/looked_for/M = new
	var/obj/looked_for/O = new

	var/mobs = 0
	var/objs = 0
	for(var/atom/movable/A in world)
		if(A == M)
			mobs++
		else if(A == O)
			objs++
	ASSERT(mobs == 1)
	ASSERT(objs == 1)

	// locate() finds no mobs that way, even though M would be the first of that loop
	ASSERT(isobj(locate(/atom/movable) in world))
