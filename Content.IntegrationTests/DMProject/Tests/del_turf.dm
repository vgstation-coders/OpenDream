// There's always a turf at every place on the map: like BYOND, del() leaves a new world.turf in place of the old one

var/global/list/del_turf_steps

/area/del_turf
/obj/del_turf

/turf/New(loc)
	..()
	if(global.del_turf_steps)
		ASSERT(loc == src)
		global.del_turf_steps += "New [type]"

/turf/del_turf
	density = 1
	var/custom = 1

/turf/del_turf/Del()
	if(global.del_turf_steps)
		global.del_turf_steps += "Del [type] [custom]"
	..()

/turf/del_turf/proc/delete_self()
	del(src)
	CRASH("The proc went on after its src was deleted")

// Used by GameTests.Click.cs
/turf/Click()
	desc = "clicked"

/datum/unit_test/test_del_turf/RunTest()
	var/turf/del_turf/T = locate(2, 2, 1)
	var/area/home = T.loc
	var/area/del_turf/A = areas_by_type[/area/del_turf]
	A.contents += T
	new /turf/del_turf(T)
	T.custom = 2
	T.tag = "del_turf"
	T.color = "#ff0000"

	var/obj/del_turf/O = new(T)
	var/turf/other_ref = T
	var/ref = "\ref[T]"

	global.del_turf_steps = list()
	del(T)
	var/list/steps = global.del_turf_steps
	global.del_turf_steps = null

	ASSERT(steps.len == 2)
	ASSERT(steps[1] == "Del /turf/del_turf 2")
	ASSERT(steps[2] == "New [world.turf]")

	// Other references are now to the new turf
	var/turf/N = locate(2, 2, 1)
	ASSERT(!isnull(N))
	ASSERT(other_ref == N)
	ASSERT("\ref[N]" == ref)
	ASSERT(N.type == world.turf)
	ASSERT(N.density == 0)
	ASSERT(isnull(N.color))

	// It keeps the area, the tag and what was on it
	ASSERT(N.loc == A)
	ASSERT(N in A.contents)
	ASSERT(locate("del_turf") == N)
	ASSERT(O.loc == N)
	ASSERT(O in N.contents)

	// It's a turf like any other, that can be replaced and deleted again
	N.color = "#00ff00"
	ASSERT(N.color == "#00ff00")
	ASSERT(get_step(locate(3, 2, 1), WEST) == N)
	for(var/i in 1 to 2)
		var/turf/del_turf/C = new /turf/del_turf(N)
		ASSERT(C.type == /turf/del_turf)
		C.delete_self()
		ASSERT(N.type == world.turf)

	N.tag = null
	home.contents += N
	del(O)
