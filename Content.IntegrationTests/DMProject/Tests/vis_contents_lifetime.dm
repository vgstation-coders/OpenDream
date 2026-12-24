// What's in vis_contents is kept alive by it and leaves it when it's deleted, and vis_locs is the other side of it.
// BYOND 516.1689 does the same, though it may delete something a few statements later, when the proc lets go of it.

/obj/vis_contents_lifetime
	var/static/list/deleted = list()

/obj/vis_contents_lifetime/New(loc, new_name)
	..()
	name = new_name

/obj/vis_contents_lifetime/Del()
	deleted += name
	..()

/obj/vis_contents_lifetime/keeps_shown/Del()
	var/obj/vis_contents_lifetime/member = vis_contents[1]
	ASSERT(member.name == "of holder")
	..()

/obj/vis_contents_lifetime/adds_itself
	var/atom/movable/holder

/obj/vis_contents_lifetime/adds_itself/Del()
	holder.vis_contents += src
	..()

/datum/unit_test/vis_contents_lifetime
	var/obj/vis_contents_lifetime/holder
	var/obj/vis_contents_lifetime/other
	var/obj/vis_contents_lifetime/member

/datum/unit_test/vis_contents_lifetime/proc/make(name, loc)
	return new /obj/vis_contents_lifetime(loc, name)

/datum/unit_test/vis_contents_lifetime/proc/names(list/things)
	. = list()
	for(var/atom/thing in things)
		. += thing.name
	return jointext(., ",")

// What was deleted since the last check
/datum/unit_test/vis_contents_lifetime/proc/check_deleted(expected)
	var/was_deleted = jointext(holder.deleted, ",")
	if(was_deleted != expected)
		CRASH("Expected \[[expected]\] to be deleted, but \[[was_deleted]\] were")
	holder.deleted.Cut()

/datum/unit_test/vis_contents_lifetime/proc/check(list/things, expected)
	if(names(things) != expected)
		CRASH("Expected \[[expected]\], got \[[names(things)]\]")

/datum/unit_test/vis_contents_lifetime/RunTest()
	holder = make("holder")
	other = make("other")
	for(var/test in list("removal", "holders", "deletion", "loops", "odd_values", "turfs", "images", "vis_locs"))
		call(src, test)()
		holder.vis_contents = null
		other.vis_contents = null
		member = null
		holder.deleted.Cut()

	del(holder)
	del(other)

/datum/unit_test/vis_contents_lifetime/proc/removal()
	holder.vis_contents += make("a")
	holder.vis_contents += list(make("b"), make("c"), make("d"))
	check_deleted("")
	check(holder.vis_contents, "a,b,c,d")

	holder.vis_contents -= holder.vis_contents[1]
	check_deleted("a")
	holder.vis_contents.Cut(2, 3)
	check_deleted("c")
	holder.vis_contents = list(holder.vis_contents[2], make("e"))
	check_deleted("b")
	check(holder.vis_contents, "d,e")
	holder.vis_contents = holder.vis_contents
	check_deleted("")
	check(holder.vis_contents, "d,e")
	holder.vis_contents -= holder.vis_contents
	check_deleted("d,e")

	holder.vis_contents += make("f")
	holder.vis_contents = make("g") // Anything but a list empties it, even something that can be in it
	check_deleted("f,g")
	ASSERT(holder.vis_contents.len == 0)

/datum/unit_test/vis_contents_lifetime/proc/holders()
	member = make("shared")
	holder.vis_contents += member
	holder.vis_contents += list(member, member)
	other.vis_contents += member
	member = null
	ASSERT(holder.vis_contents.len == 1)
	holder.vis_contents.Cut()
	check_deleted("")
	other.vis_contents.Cut()
	check_deleted("shared")

	var/obj/vis_contents_lifetime/dropped = make("dropped")
	dropped.vis_contents += make("of dropped")
	dropped = null
	check_deleted("dropped,of dropped")

/datum/unit_test/vis_contents_lifetime/proc/deletion()
	member = make("member")
	holder.vis_contents += list(make("first"), member, make("last"))
	other.vis_contents += member
	del(member)
	check_deleted("member")
	check(holder.vis_contents, "first,last")
	ASSERT(holder.vis_contents.len == 2)
	ASSERT(other.vis_contents.len == 0)

	for(var/obj/shown in holder.vis_contents)
		del(shown)
	ASSERT(holder.vis_contents.len == 0)
	holder.deleted.Cut()

	var/obj/vis_contents_lifetime/keeps_shown/deleted_holder = new(null, "deleted holder")
	var/list/shown = deleted_holder.vis_contents
	member = make("member")
	deleted_holder.vis_contents += list(make("of holder"), member)
	check(member.vis_locs, "deleted holder")
	del(deleted_holder)
	check_deleted("deleted holder,of holder")
	ASSERT(isnull(shown))
	ASSERT(member.vis_locs.len == 0)

	var/obj/vis_contents_lifetime/adds_itself/adder = new(null, "adder")
	adder.holder = holder
	del(adder)
	ASSERT(holder.vis_contents.len == 0)

// Something that would show itself isn't added
/datum/unit_test/vis_contents_lifetime/proc/loops()
	member = make("member")
	holder.vis_contents += holder
	holder.vis_contents += other
	other.vis_contents += holder
	other.vis_contents += member
	member.vis_contents += list(holder, other, member, make("shown"))
	other.vis_locs += member
	check(holder.vis_contents, "other")
	check(other.vis_contents, "member")
	check(member.vis_contents, "shown")

	// But turfs and what's on them can show each other
	var/turf/A = locate(1, 1, 1)
	var/turf/B = locate(2, 1, 1)
	A.vis_contents += list(A, B, member)
	B.vis_contents += A
	member.vis_contents += A
	ASSERT(A.vis_contents.len == 2)
	ASSERT(B.vis_contents.len == 1)
	ASSERT(member.vis_contents.len == 2)
	A.vis_contents.Cut()
	B.vis_contents.Cut()

/datum/unit_test/vis_contents_lifetime/proc/odd_values()
	member = make("deleted")
	var/list/kept = list(member)
	del(member)
	var/turf/T = locate(1, 1, 1)
	for(var/value in list(kept[1], null, "text", 5, /obj, T.loc, new /datum))
		holder.vis_contents += value
		holder.vis_contents = list(value)
		ASSERT(holder.vis_contents.len == 0)

	holder.vis_contents = list(make("a"), null, 5, /obj, kept[1], make("b"))
	ASSERT(holder.vis_contents.len == 2)

/datum/unit_test/vis_contents_lifetime/proc/turfs()
	var/turf/T = locate(1, 1, 1)
	T.vis_contents += make("on turf")
	holder.vis_contents += T
	new /turf/border(T)
	del(T)
	T = locate(1, 1, 1)
	check_deleted("")
	check(T.vis_contents, "on turf")
	check(T.vis_locs, "holder")
	T.vis_contents.Cut()
	check_deleted("on turf")

	member = make("many")
	for(T in block(locate(1, 1, 1), locate(5, 5, 1)))
		T.vis_contents += member
	ASSERT(member.vis_locs.len == 25)
	del(member)
	for(T in block(locate(1, 1, 1), locate(5, 5, 1)))
		ASSERT(T.vis_contents.len == 0)

/datum/unit_test/vis_contents_lifetime/proc/images()
	member = make("member")
	var/image/I = image(null)
	I.vis_contents += member
	I.vis_contents += make("of image")
	ASSERT(member.vis_locs[1] == I)
	del(member)
	check(I.vis_contents, "of image")
	holder.deleted.Cut()
	I = null
	check_deleted("of image")

/datum/unit_test/vis_contents_lifetime/proc/vis_locs()
	member = make("member")
	holder.vis_contents += member
	other.vis_contents += member
	ASSERT(member.vis_locs.len == 2)
	ASSERT((holder in member.vis_locs) && (other in member.vis_locs))
	member.vis_locs -= other
	ASSERT(other.vis_contents.len == 0)
	member.vis_locs += list(other, 5, null, member)
	check(other.vis_contents, "member")
	member.vis_locs = list(other)
	ASSERT(holder.vis_contents.len == 0)
	member.vis_locs += holder

	// It doesn't keep what's in it, and emptying it can delete its owner
	other.vis_locs += make("dropped")
	check_deleted("dropped")
	ASSERT(other.vis_locs.len == 0)
	member = null
	var/obj/shown = holder.vis_contents[1]
	var/list/shown_on = shown.vis_locs
	shown = null
	check_deleted("")
	shown_on.Cut()
	check_deleted("member")
	ASSERT(holder.vis_contents.len == 0 && other.vis_contents.len == 0)
