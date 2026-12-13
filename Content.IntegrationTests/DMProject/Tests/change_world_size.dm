/datum/unit_test/test_change_world_size/RunTest()
	var/oldz = world.maxz
	var/oldx = world.maxx
	var/oldy = world.maxy
	world.maxz = oldz+1
	ASSERT(world.maxz == oldz+1)
	world.maxx = oldx+1
	ASSERT(world.maxx == oldx+1)
	world.maxy = oldy+1
	ASSERT(world.maxy == oldy+1)
	ASSERT(istype(locate(oldx+1, oldy+1, oldz+1), /turf))

	world.maxz = oldz
	world.maxx = oldx
	world.maxy = oldy
	ASSERT(isnull(locate(oldx+1, oldy+1, oldz+1)))


/area/change_world_size
/obj/change_world_size

// Removing a z-level deletes its turfs and everything on them, and takes the turfs out of their area. Adding it back
// gives fresh turfs.
/datum/unit_test/test_remove_z_level/RunTest()
	var/oldz = world.maxz
	var/area/change_world_size/A = areas_by_type[/area/change_world_size]
	for(var/i in 1 to 2)
		world.maxz = oldz + 1
		var/turf/T = locate(1, 1, oldz + 1)
		var/area/home = T.loc
		ASSERT(!istype(home, /area/change_world_size))
		ASSERT(!length(T.contents))
		A.contents += T
		var/obj/change_world_size/O = new(T)
		world.maxz = oldz
		ASSERT(isnull(O))
		ASSERT(!length(A.contents))
