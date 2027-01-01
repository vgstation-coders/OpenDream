// new /proc/name(Destination) adds the verb and lets go of Destination afterwards

/proc/new_verb_releases_destination()

/datum/unit_test/new_verb_releases_destination/RunTest()
	var/obj/O = new(locate(1, 1, 1))
	var/held = refcount(O)

	new /proc/new_verb_releases_destination(O)
	ASSERT(/proc/new_verb_releases_destination in O.verbs)
	ASSERT(refcount(O) == held)
