// Objects deleted during a for-in loop are skipped by a loop with a type filter

/obj/for_in_thing
/obj/for_in_thing/other

/proc/RunTest()
	var/obj/container = new
	var/obj/for_in_thing/A = new(container)
	var/obj/for_in_thing/B = new(container)
	var/obj/for_in_thing/C = new(container)
	var/obj/for_in_thing/other/D = new(container)

	var/list/seen = list()
	for (var/obj/for_in_thing/I in container)
		seen += I
		if (I == A)
			del(B)
	ASSERT(seen.len == 3)
	ASSERT(seen[1] == A)
	ASSERT(seen[2] == C)
	ASSERT(seen[3] == D)
	ASSERT(container.contents.len == 3)

	// Same over a list
	var/list/L = list(new /obj/for_in_thing, new /obj/for_in_thing, new /obj/for_in_thing)
	var/obj/for_in_thing/second = L[2]
	var/count = 0
	for (var/obj/for_in_thing/I in L)
		count++
		if (count == 1)
			del(second)
	ASSERT(count == 2)

	// Only subtypes of the filter
	count = 0
	for (var/obj/for_in_thing/other/I in container)
		ASSERT(I == D)
		count++
	ASSERT(count == 1)

	// Deleting the container's contents from inside the loop
	count = 0
	for (var/obj/I in container)
		count++
		for (var/obj/O in container)
			del(O)
	ASSERT(count == 1)
	ASSERT(container.contents.len == 0)
