// for-in loops over a copy of the list, so changing the list inside the loop doesn't change what the loop visits

/datum/for_in_modified

/proc/RunTest()
	var/list/L = list(1, 2, 3, 4)
	var/list/seen = list()
	for (var/x in L)
		seen += x
		L -= 3
		L += 5
	ASSERT(jointext(seen, ",") == "1,2,3,4")
	ASSERT(jointext(L, ",") == "1,2,4,5,5,5,5")

	// With a type filter
	var/list/datums = list(new /datum/for_in_modified, 7, new /datum/for_in_modified, new /datum/for_in_modified)
	var/count = 0
	for (var/datum/for_in_modified/D in datums)
		count++
		datums.Cut()
	ASSERT(count == 3)
	ASSERT(datums.len == 0)

	// Breaking out early, then looping again
	L = list("a", "b", "c")
	for (var/x in L)
		if (x == "b")
			break
	seen = list()
	for (var/x in L)
		seen += x
	ASSERT(jointext(seen, ",") == "a,b,c")

	// Keys added during a key-value loop aren't visited
	var/list/A = list("a" = 1, "b" = 2, "c" = 3)
	var/list/pairs = list()
	for (var/k, v in A)
		pairs += "[k]=[v]"
		A["d[k]"] = 4
	ASSERT(jointext(pairs, ",") == "a=1,b=2,c=3")
	ASSERT(A.len == 6)

	// Associated values of a plain for-in over an associative list
	seen = list()
	for (var/k in A)
		seen += A[k]
	ASSERT(jointext(seen, ",") == "1,2,3,4,4,4")

	// Nested loops over the same list
	L = list(1, 2, 3)
	count = 0
	for (var/x in L)
		for (var/y in L)
			count += x * y
			L += 0
	ASSERT(count == 36)

	// Looping over an empty list, and over things that aren't lists
	for (var/x in list())
		CRASH("looped over an empty list")
	var/not_a_list = 5
	for (var/x in not_a_list)
		CRASH("looped over a number")
	var/datum/nothing = null
	for (var/x in nothing)
		CRASH("looped over null")
