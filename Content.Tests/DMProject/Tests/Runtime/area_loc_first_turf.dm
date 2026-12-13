// A movable whose loc is set to an area is put on the area's first turf (lowest z, then y, then x), which becomes its
// loc. An area with no turfs becomes its loc, off the map.
/area/area_loc_first_turf
/area/area_loc_first_turf/empty
/obj/area_loc_first_turf_probe

/proc/RunTest()
	if(world.maxx < 3)
		world.maxx = 3
	if(world.maxy < 3)
		world.maxy = 3
	if(world.maxz < 1)
		world.maxz = 1
	var/area/area_loc_first_turf/A = new
	var/turf/first = locate(2, 2, 1)
	A.contents += locate(3, 2, 1)
	A.contents += locate(3, 3, 1)
	A.contents += first

	var/obj/area_loc_first_turf_probe/O = new(A)
	ASSERT(O.loc == first)
	ASSERT(O.x == 2 && O.y == 2 && O.z == 1)
	ASSERT(O in first)
	ASSERT(O in A)

	O.loc = null
	O.loc = A
	ASSERT(O.loc == first)

	O.loc = locate(1, 1, 1)
	O.Move(A)
	ASSERT(O.loc == first)

	var/area/area_loc_first_turf/empty/E = new
	O.loc = E
	ASSERT(O.loc == E)
	ASSERT(O.x == 0 && O.y == 0 && O.z == 0)
	ASSERT(!(O in first))

	var/obj/area_loc_first_turf_probe/P = new(E)
	ASSERT(P.loc == E)

	O.loc = A
	ASSERT(O.loc == first)
