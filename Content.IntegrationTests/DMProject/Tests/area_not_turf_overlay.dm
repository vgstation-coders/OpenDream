// An area is drawn over its turfs, but isn't one of their overlays, and isn't copied along with their appearance
/area/area_not_turf_overlay
	color = "#ff0000"
/area/area_not_turf_overlay/other
	color = "#00ff00"
/obj/area_not_turf_overlay_mark

/datum/unit_test/area_not_turf_overlay/RunTest()
	// A z-level of our own, so the turfs we move into our areas don't change other tests' map
	world.maxz = world.maxz + 1 // Not world.maxz++, which crashes BYOND 516
	var/z = world.maxz
	var/area/area_not_turf_overlay/A = areas_by_type[/area/area_not_turf_overlay]
	var/area/area_not_turf_overlay/other/B = areas_by_type[/area/area_not_turf_overlay/other]
	var/turf/T = locate(1, 1, z)
	var/turf/T2 = locate(2, 1, z)
	var/area/home = T.loc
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

	home.contents += T
	home.contents += T2
	world.maxz = world.maxz - 1
