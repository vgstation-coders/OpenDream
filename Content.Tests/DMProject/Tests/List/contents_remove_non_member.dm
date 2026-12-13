// Removing something that isn't in an atom's contents, such as null, does nothing
/obj/contents_remove_probe

/proc/RunTest()
	var/obj/contents_remove_probe/box = new
	var/obj/contents_remove_probe/inside = new(box)
	var/obj/contents_remove_probe/elsewhere_box = new
	var/obj/contents_remove_probe/elsewhere = new(elsewhere_box)

	box.contents -= null
	box.contents -= "not an atom"
	box.contents -= 5
	box.contents -= elsewhere
	ASSERT(inside.loc == box)
	ASSERT(elsewhere.loc == elsewhere_box)
	ASSERT(length(box.contents) == 1)

	box.contents -= inside
	ASSERT(isnull(inside.loc))

	var/area/A = locate(/area)
	if(A)
		A.contents -= null
		A.contents -= "not an atom"
