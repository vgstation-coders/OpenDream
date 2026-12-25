// What each escape in a text becomes
/obj/escapes
	name = "\<name\>"
	var/list/things = list("k\ ey\&" = "v\<")

/proc/id(x)
	return x

/proc/check(got, expected)
	if(got != expected)
		CRASH("Got \"[got]\", not \"[expected]\"")

/proc/RunTest()
	var/const/constant = "\<const\>"
	var/box = "box"

	// These are written for HTML
	check("a\<b\>c", "a&lt;b&gt;c")
	check("a \& b", "a &amp; b")
	check("\<b>[box]\</b>", "&lt;b>box&lt;/b>")
	check("\&lt;", "&amp;lt;")
	check(length("\<"), 4)
	check(constant, "&lt;const&gt;")
	check("x[id("\<[box]\>")]", "x&lt;box&gt;")
	check({"\<
[box]\&"}, "&lt;\nbox&amp;")
	check(text("\<[]\>", box), "&lt;box&gt;")
	check(html_decode("\<b\> \&"), "<b> &")

	// And these are not, when they're written like this
	check(length("<>&"), 3)
	check("\x3c\x3e\x26", "<>&")
	check("\u003c\u003e\u0026", "<>&")
	check(@"\<\>\&\ ", "\\" + "<" + "\\" + ">" + "\\" + "&" + "\\" + " ")

	// An escaped space is nothing
	check("a\ b", "ab")
	check("a \ [box]", "a box")
	check("a\  b", "a b")
	check("[box]\ ", "box")
	check(length("\ "), 0)

	// In the vars of an object
	var/obj/escapes/O = new
	check(O.name, "&lt;name&gt;")
	check(O.things[1], "key&amp;")
	check(O.things["key&amp;"], "v&lt;")

	// The others stand for themselves
	check("a\"\'\[\]\\b", "a" + ascii2text(34) + ascii2text(39) + ascii2text(91) + ascii2text(93) + ascii2text(92) + "b")
	check("a\n\tb", "a" + ascii2text(10) + ascii2text(9) + "b")
	check("a \
		b", "a b")

	// The space after a formatting macro belongs to it
	check(findtext("\red x", " "), 0)
	check(findtext("\white x", " "), 0)
	check(findtext("a\i x", " "), 0)
