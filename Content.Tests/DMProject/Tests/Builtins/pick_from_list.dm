// pick() from a list returns one of its elements and leaves the list alone

/obj/pick_thing

/proc/RunTest()
	var/list/L = list("a", "b", "c")
	var/list/picked = list()
	for (var/i in 1 to 100)
		var/value = pick(L)
		ASSERT(value in L)
		picked |= value
	ASSERT(picked.len > 1)
	ASSERT(L.len == 3)

	ASSERT(pick(list(5)) == 5)

	var/list/assoc = list("x" = 1)
	ASSERT(pick(assoc) == "x")

	var/obj/container = new
	var/obj/pick_thing/thing = new(container)
	ASSERT(pick(container.contents) == thing)
