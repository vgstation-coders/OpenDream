// Joining lists with +, | and |= when a value is there more than once.
// + always adds every item. | counts: a value ends up in the result as often as in the list that has it the most.

/datum/key

/datum/counted

/var/counted_deleted = 0

/datum/counted/Del()
	counted_deleted++
	..()

/proc/text_of(value)
	return isnull(value) ? "null" : istype(value, /datum/key) ? "key" : "[value]"

/proc/list_text(list/L)
	. = ""
	for(var/key in L)
		var/value = isnum(key) ? null : L[key]
		. += isnull(value) ? "[text_of(key)];" : "[text_of(key)]=[value];"

// A + B and A += B give the same list, and A + B leaves both alone
/proc/check_add(list/A, list/B, expected)
	var/before = "[list_text(A)] [islist(B) ? list_text(B) : B]"
	var/result = list_text(A + B)
	if(result != expected)
		CRASH("[before]: + gave [result] instead of [expected]")
	if("[list_text(A)] [islist(B) ? list_text(B) : B]" != before)
		CRASH("[before]: + changed one of its lists")

	A = A.Copy()
	A += B
	if(list_text(A) != expected)
		CRASH("[before]: += gave [list_text(A)] instead of [expected]")

// The same for A | B and A |= B, for these lists and for longer ones, which OpenDream compares in another way
/proc/check_or(list/A, list/B, expected)
	compare_or(A, B, expected)
	if(islist(B))
		var/list/filler = list("f1", "f2", "f3", "f4", "f5", "f6", "f7", "f8", "f9", "f10")
		compare_or(filler + A, filler + B, list_text(filler) + expected)

/proc/compare_or(list/A, list/B, expected)
	var/before = "[list_text(A)] [islist(B) ? list_text(B) : B]"
	var/result = list_text(A | B)
	if(result != expected)
		CRASH("[before]: | gave [result] instead of [expected]")
	if("[list_text(A)] [islist(B) ? list_text(B) : B]" != before)
		CRASH("[before]: | changed one of its lists")

	A = A.Copy()
	A |= B
	if(list_text(A) != expected)
		CRASH("[before]: |= gave [list_text(A)] instead of [expected]")

// Joined lists hold on to their items and values, and let go of them when they're gone
/proc/join_counted()
	var/datum/counted/key = new
	var/datum/counted/other = new
	var/list/A = list(key, key)
	var/list/B = list((key) = new /datum/counted, (other) = new /datum/counted, key, key, other)
	var/list/added = A + B
	var/list/joined = A | B
	A |= B
	B = null
	ASSERT(counted_deleted == 0)
	ASSERT(added.len == 7 && istype(added[key], /datum/counted) && istype(added[other], /datum/counted))
	ASSERT(joined.len == 5 && isnull(joined[key]) && istype(joined[other], /datum/counted))
	ASSERT(A ~= joined)

/proc/RunTest()
	join_counted()
	ASSERT(counted_deleted == 4)

	var/datum/key/K = new
	var/datum/key/gone = new
	var/list/L
	var/list/M

	// + adds a key that's there already again, and it takes the new value
	check_add(list("x", "a"), list("a" = 1, "b" = 2), "x;a=1;a=1;b=2;")
	check_add(list("x", "a" = 9), list("a" = 1, "b" = 2), "x;a=1;a=1;b=2;")
	check_add(list("x", "a"), alist("a" = 1, "b" = 2), "x;a=1;a=1;b=2;")
	check_add(list("x"), list("q" = 1, "r", "q"), "x;q=1;r;q=1;")
	check_add(list(), list("q" = 1, "q"), "q=1;q=1;")
	check_add(list("a" = 5), list("a"), "a=5;a=5;")
	check_add(list("a" = 5), list("a" = null), "a;a;")
	check_add(list(K), list((K) = 1), "key=1;key=1;")
	check_add(list(5), alist(5 = "five"), "5;5;")
	check_add(list("a" = 5), "a", "a=5;a=5;")
	check_add(list(null), null, "null;null;")

	// | keeps every item on the left as it is, also a key that has no value
	check_or(list("x", "a"), list("a" = 1, "b" = 2), "x;a;b=2;")
	check_or(list("x", "a" = 9), list("a" = 1, "b" = 2), "x;a=9;b=2;")
	check_or(list("x", "a"), alist("a" = 1, "b" = 2), "x;a;b=2;")
	check_or(list("a" = null), list("a" = 1), "a;")
	check_or(list("x", "x"), list("a" = 1, "b" = 2), "x;x;a=1;b=2;")
	check_or(list("x", "x"), list(), "x;x;")
	check_or(list("x", "x"), list("x"), "x;x;")
	check_or(list(5, 5), alist(5 = "five"), "5;5;")

	// and adds what the right has more of, repeats included
	check_or(list("x"), list("q", "q"), "x;q;q;")
	check_or(list(), list("q", "q"), "q;q;")
	check_or(list("x"), list("q" = 1, "r", "q"), "x;q=1;r;q=1;")
	check_or(list("x"), list("x", "x"), "x;x;")
	check_or(list("x", "x"), list("x", "x", "x"), "x;x;x;")
	check_or(list("a", "b", "a"), list("b", "c", "c", "a", "d"), "a;b;a;c;c;d;")
	check_or(list(1, 1, 2), list(2, 3, 3), "1;1;2;3;3;")
	check_or(list("x", null), list(null, null, null), "x;null;null;null;")
	check_or(list(K), list(K, K), "key;key;")

	// The right's first ones are the ones it adds, without their value if the key is on the left
	check_or(list("x"), list("x", "y", "x"), "x;x;y;")
	check_or(list("x", "y"), list("y", "x", "y", "x"), "x;y;y;x;")
	check_or(list("a"), list("a" = 1, "b", "a", "a"), "a;a;b;a;")
	check_or(list("a" = 5), list("a" = 1, "a"), "a=5;a=5;")

	// A single value is only added if it isn't there yet
	check_or(list("x"), "x", "x;")
	check_or(list("x", "x"), "x", "x;x;")
	check_or(list("x"), "y", "x;y;")
	check_or(list("x" = 1), "x", "x=1;")
	check_or(list("x"), null, "x;null;")
	check_or(list("x", null), null, "x;null;")

	// A list with itself
	L = list("a" = 1, "b", "b")
	check_add(L, L, "a=1;b;b;a=1;b;b;")
	check_or(L, L, "a=1;b;b;")
	L |= L
	ASSERT(list_text(L) == "a=1;b;b;")

	// Long lists follow the same rules
	L = list()
	M = list()
	for(var/i in 1 to 600)
		L += "k[i % 200]"
		M += "k[i % 250]"
	ASSERT(length(L + M) == 1200)
	var/list/joined = L | M
	ASSERT(joined.len == 700)
	ASSERT(joined[600] == "k0" && joined[601] == "k200" && joined[700] == "k249")
	L |= M
	ASSERT(L ~= joined)

	// A deleted object counts as null
	L = list(gone)
	del(gone)
	check_or(L, list(null), "null;")
	check_or(list(null), L, "null;")

	// An alist holds a key once. + gives it a list's value but not another alist's, | never does
	ASSERT(list_text(alist("a" = 1) + list("a" = 2, "b" = 3, "b", "c")) == "a=2;b=3;c;")
	ASSERT(list_text(alist("a" = 1) + list("a")) == "a=1;")
	ASSERT(list_text(alist("a" = 1) + alist("a" = 2, "b" = 3)) == "a=1;b=3;")
	ASSERT(list_text(alist("a" = 1) | list("a" = 2, "b" = 3, "b", "c")) == "a=1;b=3;c;")
	ASSERT(list_text(alist("a" = 1) | alist("a" = 2, "b" = 3)) == "a=1;b=3;")
