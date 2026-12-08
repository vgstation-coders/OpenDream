/obj/verb_holder/verb/test_verb()
	set name = "Test Verb"

/proc/RunTest()
	// new on a verb returns the verb, so it can be used as a value
	// (with an atom as Destination it is also added to its verbs, which this test environment can't show)
	var/v = new /obj/verb_holder/verb/test_verb(null, "Loose")
	ASSERT(!isnull(v))
	var/list/L = list()
	L += new /obj/verb_holder/verb/test_verb(null, "Loose")
	ASSERT(L.len == 1)
