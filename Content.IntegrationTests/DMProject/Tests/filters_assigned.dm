// Filters taken from a filters list, that list or another atom's, and those that share a name
/datum/unit_test/filters_assigned/proc/check(A, B)
	A:filters = list(filter(type="blur", size=2), filter(type="outline", size=1))

	var/dm_filter/F = A:filters[1]
	A:filters = A:filters
	ASSERT(A:filters:len == 2)
	F.size = 3
	ASSERT(A:filters[1]:size == 3)

	B:filters = A:filters
	ASSERT(B:filters:len == 2)
	ASSERT(B:filters[1]:size == 3)
	B:filters += A:filters
	ASSERT(B:filters:len == 4)
	B:filters += B:filters
	ASSERT(B:filters:len == 8)
	ASSERT(A:filters:len == 2)

	// A name is only used once: the new filter comes last, and the old one goes
	B:filters = list(filter(type="blur", size=1, name="a"), filter(type="blur", size=2, name="A"), filter(type="outline", size=3, name="a"))
	ASSERT(B:filters:len == 2)
	ASSERT(B:filters[1]:size == 2)
	B:filters += filter(type="blur", size=4, name="A")
	ASSERT(B:filters:len == 2)
	ASSERT(B:filters[1]:size == 3)
	ASSERT(B:filters["A"]:size == 4)

/datum/unit_test/filters_assigned/RunTest()
	check(new /obj(locate(2,2,1)), new /obj(locate(2,2,1)))
	check(new /image, new /image)
