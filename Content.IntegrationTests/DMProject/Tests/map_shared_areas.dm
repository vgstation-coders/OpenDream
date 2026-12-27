// A map's tiles whose areas have the same type and the same edits share one area, whichever keys the tiles use
// and whatever order the edits are in. The areas are on map.dmm's (5, 1, 3) to (5, 4, 3).
/area/map_shared
	var/list/access

/datum/unit_test/map_shared_areas/RunTest()
	var/turf/first = locate(5, 4, 3)
	var/turf/reordered = locate(5, 3, 3)
	var/turf/other_list = locate(5, 2, 3)
	var/turf/unedited = locate(5, 1, 3)

	var/area/map_shared/A = first.loc
	ASSERT(istype(A))
	ASSERT(A.name == "shared")
	ASSERT(A.access.len == 2 && A.access["edit"] == 2)
	ASSERT(reordered.loc == A)
	ASSERT(A.contents.Find(first) && A.contents.Find(reordered))

	var/area/map_shared/B = other_list.loc
	ASSERT(istype(B))
	ASSERT(B != A)
	ASSERT(B.access["edit"] == 3)

	var/area/map_shared/C = unedited.loc
	ASSERT(istype(C))
	ASSERT(C != A && C != B)
	ASSERT(isnull(C.access))
