// An area is drawn over its turfs, but isn't one of their overlays, and isn't copied along with their appearance
/area/area_not_turf_overlay
	color = "#ff0000"
/area/area_not_turf_overlay/other
	color = "#00ff00"
/obj/area_not_turf_overlay_mark

/proc/RunTest()
	if(world.maxx < 3)
		world.maxx = 3
	if(world.maxy < 3)
		world.maxy = 3
	if(world.maxz < 1)
		world.maxz = 1
	var/area/area_not_turf_overlay/A = new
	var/area/area_not_turf_overlay/other/B = new
	var/turf/T = locate(1, 1, 1)
	var/turf/T2 = locate(2, 1, 1)
	A.contents += T
	B.contents += T2
	ASSERT(T.overlays.len == 0)

	T.overlays += /obj/area_not_turf_overlay_mark
	ASSERT(T.overlays.len == 1)

	// Copying the appearance to a turf in another area copies only the turf's own overlays
	T2.appearance = T.appearance
	ASSERT(T2.overlays.len == 1)

	// Moving between areas, or the area's appearance changing, doesn't change the turf's overlays
	A.contents += T2
	ASSERT(T2.overlays.len == 1)
	A.color = "#0000ff"
	ASSERT(T.overlays.len == 1)
	ASSERT(T2.overlays.len == 1)

	T.overlays.Cut()
	ASSERT(T.overlays.len == 0)
