// A for-in loop's copy of the list keeps its elements alive, even once the loop body removes them from the list

/datum/for_in_item
	var/id
	var/list/deleted

/datum/for_in_item/New(id, list/deleted)
	src.id = id
	src.deleted = deleted

/datum/for_in_item/Del()
	deleted += id
	..()

/proc/RunTest()
	var/list/deleted = list()
	var/list/seen = list()

	// With a type filter
	var/list/L = list(new /datum/for_in_item(1, deleted), "x", new /datum/for_in_item(2, deleted), new /datum/for_in_item(3, deleted))
	for (var/datum/for_in_item/I in L)
		L.Cut() // The list held the only other reference to each item
		ASSERT(!(I.id in deleted))
		seen += I.id
	ASSERT(jointext(seen, ",") == "1,2,3")
	ASSERT(deleted.len == 3) // Nothing holds them once the loop is done

	// Without one
	deleted.Cut()
	seen.Cut()
	L = list(new /datum/for_in_item(1, deleted), new /datum/for_in_item(2, deleted))
	for (var/datum/for_in_item/I as anything in L)
		L.Cut()
		ASSERT(!(I.id in deleted))
		seen += I.id
	ASSERT(jointext(seen, ",") == "1,2")
	ASSERT(deleted.len == 2)

	// Associated values are kept alive too
	deleted.Cut()
	seen.Cut()
	L = list("a" = new /datum/for_in_item(1, deleted), "b" = new /datum/for_in_item(2, deleted))
	for (var/k, v in L)
		L.Cut()
		ASSERT(!(v:id in deleted))
		seen += "[k][v:id]"
	ASSERT(jointext(seen, ",") == "a1,b2")
	ASSERT(deleted.len == 2)

	// Leaving the loop early releases the rest of the copy (the loop var still holds the first item)
	deleted.Cut()
	L = list(new /datum/for_in_item(1, deleted), new /datum/for_in_item(2, deleted), new /datum/for_in_item(3, deleted))
	for (var/datum/for_in_item/I in L)
		L.Cut()
		break
	ASSERT((2 in deleted) && (3 in deleted))

	// Leaving the proc from inside the loop releases it too
	deleted.Cut()
	return_from_loop(list(new /datum/for_in_item(1, deleted), new /datum/for_in_item(2, deleted)))
	ASSERT(deleted.len == 2)

/proc/return_from_loop(list/L)
	for (var/datum/for_in_item/I in L)
		L.Cut()
		return
