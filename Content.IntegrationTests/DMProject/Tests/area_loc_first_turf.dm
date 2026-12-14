// A movable whose loc is set to an area is put on the area's first turf (lowest z, then y, then x), which becomes its
// loc. An area with no turfs becomes its loc, off the map.
/area/area_loc_first_turf
/area/area_loc_first_turf/empty
/obj/area_loc_first_turf_probe

/datum/unit_test/area_loc_first_turf/RunTest()
	// A z-level of our own, so the turfs we move into our area don't change other tests' map
	world.maxz = world.maxz + 1 // Not world.maxz++, which crashes BYOND 516
	var/z = world.maxz
	var/area/area_loc_first_turf/A = areas_by_type[/area/area_loc_first_turf]
	var/turf/first = locate(2, 2, z)
	var/area/home = first.loc
	var/list/moved = list(locate(3, 2, z), locate(3, 3, z), first)
	for(var/turf/T in moved)
		A.contents += T

	var/obj/area_loc_first_turf_probe/O = new(A)
	ASSERT(O.loc == first)
	ASSERT(O.x == 2 && O.y == 2 && O.z == z)
	ASSERT(O in first)
	ASSERT(O in A)

	O.loc = null
	O.loc = A
	ASSERT(O.loc == first)

	O.loc = locate(1, 1, z)
	O.Move(A)
	ASSERT(O.loc == first)

	var/area/area_loc_first_turf/empty/E = areas_by_type[/area/area_loc_first_turf/empty]
	O.loc = E
	ASSERT(O.loc == E)
	ASSERT(O.x == 0 && O.y == 0 && O.z == 0)
	ASSERT(!(O in first))

	var/obj/area_loc_first_turf_probe/P = new(E)
	ASSERT(P.loc == E)

	O.loc = A
	ASSERT(O.loc == first)

	del(O)
	del(P)
	for(var/turf/T in moved)
		home.contents += T
	world.maxz = world.maxz - 1
