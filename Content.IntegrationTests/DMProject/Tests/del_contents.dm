// Deleting an object or a mob deletes what's in it, as BYOND does. The container's Del() runs first and still sees its
// contents. Theirs run after it, in order, each with a null loc and with its own contents still in it. The ones after it are
// still in the container then.

var/global/list/del_contents_steps

/proc/del_contents_step(atom/movable/thing)
	global.del_contents_steps += "[thing.name] [isnull(thing.loc) ? "nowhere" : "somewhere"] [thing.contents.len]"

/proc/del_contents_check(expected)
	var/steps = jointext(global.del_contents_steps, ", ")
	global.del_contents_steps = list()
	if(steps != expected)
		CRASH("Expected \"[expected]\", got \"[steps]\"")

/obj/del_contents/New(loc, new_name)
	name = new_name

/obj/del_contents/Del()
	del_contents_step(src)
	..()

/obj/del_contents/spills/Del()
	for(var/atom/movable/thing in src)
		thing.loc = loc
	..()

/obj/del_contents/saves/Del()
	var/atom/movable/saved = locate("saved by del_contents")
	ASSERT(istype(saved.loc, /obj/del_contents))
	saved.loc = locate(1, 1, 1)
	..()

/mob/del_contents/New(loc, new_name)
	name = new_name

/mob/del_contents/Del()
	del_contents_step(src)
	..()

/datum/unit_test/test_del_contents/RunTest()
	var/turf/T = locate(1, 1, 1)
	global.del_contents_steps = list()

	var/obj/del_contents/box = new(T, "box")
	var/obj/del_contents/first = new(box, "first")
	var/obj/del_contents/bag = new(box, "bag")
	new /obj/del_contents(bag, "in bag")
	new /obj/del_contents(box, "last")
	var/mob/del_contents/person = new(box, "person")
	new /obj/del_contents(person, "held")
	del(box)
	del_contents_check("box somewhere 4, first nowhere 0, bag nowhere 1, in bag nowhere 0, last nowhere 0, person nowhere 1, held nowhere 0")
	ASSERT(isnull(first))
	ASSERT(isnull(bag))
	ASSERT(isnull(person))

	// The same for a mob's contents
	person = new(T, "person")
	first = new(person, "first")
	del(person)
	del_contents_check("person somewhere 1, first nowhere 0")
	ASSERT(isnull(first))

	// What the container's Del() moves out stays
	box = new /obj/del_contents/spills(T, "spills")
	first = new(box, "first")
	del(box)
	del_contents_check("spills somewhere 0")
	ASSERT(first.loc == T)

	// So does what the Del() of something else in it moves out
	box = new(T, "box")
	new /obj/del_contents/saves(box, "saves")
	first.loc = box
	first.tag = "saved by del_contents"
	new /obj/del_contents(box, "last")
	del(box)
	del_contents_check("box somewhere 3, saves nowhere 0, last nowhere 0")
	ASSERT(first.loc == T)

	// And what's on a turf that's deleted
	del(T)
	del_contents_check("")
	T = locate(1, 1, 1)
	ASSERT(first.loc == T)

	// Something that's nowhere stays as long as there's something in it
	box = new(null, "box")
	first.loc = box
	box = null
	del_contents_check("")
	ASSERT(first.loc.name == "box")
	first.loc = null
	del_contents_check("box nowhere 0")

	del(first)
	del_contents_check("first nowhere 0")
	global.del_contents_steps = null
