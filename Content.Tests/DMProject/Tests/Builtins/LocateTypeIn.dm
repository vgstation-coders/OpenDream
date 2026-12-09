// locate(Type) in a list or an atom finds the first element that is that type or a subtype of it

/datum/locate_base
/datum/locate_base/sub
/datum/locate_other
/obj/locate_obj
/obj/locate_obj/sub

/proc/RunTest()
	var/datum/locate_other/other = new
	var/datum/locate_base/sub/sub1 = new
	var/datum/locate_base/base1 = new
	var/datum/locate_base/sub/sub2 = new
	var/list/L = list("text", 5, null, other, sub1, base1, sub2)

	ASSERT((locate(/datum/locate_base) in L) == sub1)
	ASSERT((locate(/datum/locate_base/sub) in L) == sub1)
	ASSERT((locate(/datum/locate_other) in L) == other)
	ASSERT(isnull(locate(/obj) in L))
	ASSERT(isnull(locate(/datum/locate_base) in list()))
	ASSERT(L.len == 7) // The list is left alone

	// Type paths in the list match too
	var/list/types = list(/datum/locate_other, /datum/locate_base/sub)
	ASSERT((locate(/datum/locate_base) in types) == /datum/locate_base/sub)

	// Associative lists are searched by their keys
	var/list/assoc = list("a" = sub1)
	assoc[other] = 1
	ASSERT((locate(/datum/locate_other) in assoc) == other)
	ASSERT(isnull(locate(/datum/locate_base) in assoc))

	// Deleted objects are skipped
	var/list/with_deleted = list(sub1, base1)
	del(sub1)
	ASSERT((locate(/datum/locate_base) in with_deleted) == base1)

	// An atom's contents
	var/obj/container = new
	ASSERT(isnull(locate(/obj/locate_obj) in container))
	var/obj/locate_obj/first = new(container)
	var/obj/locate_obj/sub/second = new(container)
	ASSERT((locate(/obj/locate_obj) in container) == first)
	ASSERT((locate(/obj/locate_obj/sub) in container) == second)
	ASSERT((locate(/obj/locate_obj) in container.contents) == first)
	ASSERT(isnull(locate(/mob) in container))
	del(first)
	ASSERT((locate(/obj/locate_obj) in container) == second)
