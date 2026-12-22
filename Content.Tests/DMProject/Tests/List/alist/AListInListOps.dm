// An alist used where a normal list goes: its keys count as the items, and its values come along as associations.
// A number can't have an associated value in a normal list, so a numeric key arrives without one.

/proc/list_text(list/L)
	. = ""
	for(var/key, value in L)
		. += "[isnull(value) ? "[key]" : "[key]=[value]"];"

/proc/RunTest()
	var/alist/A = alist("a" = 1, "b" = 2)
	var/alist/N = alist(5 = "five", "c" = 3)
	var/list/L

	ASSERT(list_text(list("x") + A) == "x;a=1;b=2;")
	ASSERT(list_text(list("x", "a", "b" = 7) - A) == "x;")
	ASSERT(list_text(list("x", "a" = 9) | A) == "x;a=9;b=2;")
	ASSERT(list_text(list("x", "a", "b" = 7) & A) == "a;b=7;")
	ASSERT(list_text(list("x", "a", "b" = 7) ^ A) == "x;")

	L = list("x", "a")
	L += A
	ASSERT(list_text(L) == "x;a=1;a=1;b=2;")

	L = list("x", "a", "b" = 7)
	L -= A
	ASSERT(list_text(L) == "x;")

	L = list("x", "a")
	L |= A
	ASSERT(list_text(L) == "x;a;b=2;")

	L = list("x", "a", "b" = 7)
	L &= A
	ASSERT(list_text(L) == "a;b=7;")

	L = list("x", "a", "b" = 7)
	L ^= A
	ASSERT(list_text(L) == "x;")

	L = list("x")
	L.Add(A)
	ASSERT(list_text(L) == "x;a=1;b=2;")

	L = list("x", "a")
	L.Remove(A)
	ASSERT(list_text(L) == "x;")

	L = list("x", "y")
	L.Insert(2, A)
	ASSERT(list_text(L) == "x;a;b;y;")

	L = list("x", "y")
	L.Splice(1, 2, A)
	ASSERT(list_text(L) == "a;b;y;")

	// Numeric keys
	L = list("x") + N
	ASSERT(L.len == 3)
	ASSERT(L.Find(5))
	ASSERT(L["c"] == 3)

	L = list("x") | N
	ASSERT(L.len == 3)
	ASSERT(L.Find(5))
	ASSERT(L["c"] == 3)

	L = list("x")
	L += N
	ASSERT(L.len == 3)
	ASSERT(L.Find(5))
	ASSERT(L["c"] == 3)

	L = list("x")
	L |= N
	ASSERT(L.len == 3)
	ASSERT(L.Find(5))
	ASSERT(L["c"] == 3)

	// A normal list joined with an associative one keeps the values too
	ASSERT(list_text(list("x", "a" = 9) | list("a" = 5, "q" = 6)) == "x;a=9;q=6;")

	ASSERT(list("a" = 1, "b" = 2) ~= A)
	ASSERT(A ~= list("a" = 1, "b" = 2))
	ASSERT(!(list("a" = 1) ~= A))

	ASSERT(pick(alist("only" = 3)) == "only")
	ASSERT(max(alist("p" = 3, "q" = 9)) == "q")
	ASSERT(min(alist("p" = 3, "q" = 9)) == "p")
	ASSERT(list2params(A) == "a=1&b=2")
	ASSERT(islist(A))
