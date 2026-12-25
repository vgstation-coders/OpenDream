// "[box]" is "The box" at the start of a sentence, and "the box" elsewhere. What's a start is worked out from the text around it when compiling.
/obj/sentence_box
	name = "box"

/obj/sentence_proper
	name = "\proper bob"

/datum/sentence_datum
	var/name = "datum"

/proc/id(x)
	return x

/proc/check(got, expected)
	if(got != expected)
		CRASH("Got \"[got]\", not \"[expected]\"")

/proc/RunTest()
	var/obj/sentence_box/O = new

	// The start of a text, also after spaces, quotes and tags
	check("[O]", "The box")
	check("[O] buzzes.", "The box buzzes.")
	check(" \t\n[O]", " \t\nThe box")
	check("\"[O]\"", "\"The box\"")
	check("'[O]'", "'The box'")
	check("<span class='notice'>[O] buzzes.</span>", "<span class='notice'>The box buzzes.</span>")
	check("<b><i>[O]", "<b><i>The box")
	check("<a href='?src=[1];a=b'>[O]", "<a href='?src=1;a=b'>The box")
	check({"
<br>
[O]"}, "\n<br>\nThe box")

	// After a sentence
	check("Hi. [O]", "Hi. The box")
	check("Hi![O]", "Hi!The box")
	check("Hi?</b><br>[O]", "Hi?</b><br>The box")
	check("[O]. [O]! [O]", "The box. The box! The box")
	check("[1].<b>[O]", "1.<b>The box")

	// Anywhere else
	check("a [O]", "a the box")
	check("a: [O]", "a: the box")
	check("a\n[O]", "a\nthe box")
	check("a<br>[O]", "a<br>the box")
	check("- [O]", "- the box")
	check("([O])", "(the box)")
	check("1.5 [O]", "1.5 the box")
	check("&nbsp;[O]", "&nbsp;the box")
	check("[O] [O]", "The box the box")
	check("[""][O]", "the box")
	check("\ref[O] [O]", "\ref[O] the box")

	// What's in a tag doesn't count after it, but does inside
	check("a <b title='Hi.'>[O]", "a <b title='Hi.'>the box")
	check("Hi. <b title='a'>[O]", "Hi. <b title='a'>The box")
	check("<b title='[O]'>[O]", "<b title='the box'>The box")
	check("<b title='Hi. [O]'>", "<b title='Hi. The box'>")
	check("a > [O]", "a > The box") // Every ">" ends a tag

	// An escaped bracket is no tag. BYOND writes it as "&lt;" or "&gt;", so only the end is compared.
	check(copytext("\<[O]", -7), "the box")
	check(copytext("a.\>[O]", -7), "the box")
	check(copytext("a.\<b\>[O]", -7), "the box")
	check(copytext("a.\> Hi. [O]", -7), "The box")
	check(copytext("<b \<>[O]", -7), "The box")
	check(copytext("a.<b \>>[O]", -7), "The box")

	// Every text is on its own
	check("a " + "[O]", "a The box")
	check("a [id("[O]")]", "a The box")
	check("a [TRUE ? "[O]" : O]", "a The box")
	check("a [TRUE ? O : "[O]"]", "a the box")
	check(text("[] and []", O, O), "The box and the box")

	// With an article of its own it's always that one
	check("\the [O]", "the box")
	check("\a [O]", "a box")
	check("a \The [O]", "a The box")

	// Only for what gets an article
	check("[new /obj/sentence_proper]", "bob")
	check("[new /datum/sentence_datum]", "datum")
	check("[O.name]", "box")
	check("[/obj/sentence_box]", "/obj/sentence_box")
	check("[null]", "")
