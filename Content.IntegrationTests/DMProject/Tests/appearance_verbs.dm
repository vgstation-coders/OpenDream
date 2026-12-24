// Setting an appearance leaves the verbs alone, unless it's set to a /mutable_appearance, whose verbs are a normal list

/obj/appearance_verbs/verb/first()
/obj/appearance_verbs/verb/second()
/obj/appearance_verbs_target/verb/own()

/proc/appearance_verbs_extra()

/datum/unit_test/appearance_verbs/proc/check(list/verbs, ...)
	var/list/expected = args.Copy(2)
	ASSERT(verbs.len == expected.len)
	ASSERT(!length(verbs ^ expected))

/datum/unit_test/appearance_verbs/RunTest()
	var/turf/T = locate(1, 1, 1)
	var/own = /obj/appearance_verbs_target/verb/own
	var/first = /obj/appearance_verbs/verb/first
	var/second = /obj/appearance_verbs/verb/second
	var/extra = /proc/appearance_verbs_extra

	var/obj/source = new /obj/appearance_verbs(T)
	var/obj/target = new /obj/appearance_verbs_target(T)
	var/mutable_appearance/MA = new(source)

	// These have no verbs to give
	for(var/value in list(source, source.appearance, source.type, image(source), MA.appearance))
		target.appearance = value
		check(target.verbs, own)

	// A mutable appearance has those of what it was made from or set to, until they're changed
	check(MA.verbs, first, second)
	check(new /mutable_appearance(source.appearance):verbs, first, second)
	check(new /mutable_appearance(source.type):verbs, first, second)
	check(new /mutable_appearance(MA):verbs, first, second)
	check(new /mutable_appearance():verbs)
	target.appearance = MA
	check(target.verbs, first, second)

	MA.verbs -= second
	MA.verbs += extra
	MA.icon_state = "changed"
	MA.overlays += "changed"
	check(MA.verbs, first, extra)
	check(target.verbs, first, second)
	target.appearance = MA
	check(target.verbs, first, extra)
	check(new /mutable_appearance(MA):verbs, first, extra)

	MA.appearance = source
	check(MA.verbs, first, second)

	// A list is copied
	var/list/given = list(extra)
	MA.verbs = given
	given += first
	check(MA.verbs, extra)
	MA.verbs = first
	check(MA.verbs, first)

	// How to give something another appearance and leave it its verbs. vgstation13's pAIs do this.
	target = new /obj/appearance_verbs_target(T)
	MA = new(target)
	MA.verbs = source.verbs
	source.appearance = MA
	check(source.verbs, first, second)

	animate(target, appearance = new /mutable_appearance(source), time = 1)
	check(target.verbs, first, second)

	MA.verbs = null
	target.appearance = MA
	check(target.verbs)

	// Everything else with an appearance does the same
	var/mob/M = new(T)
	var/image/I = image(icon = null)
	MA.verbs = list(extra)
	for(var/atom/A as anything in list(M, T, T.loc, I))
		var/old_appearance = A.appearance
		A.appearance = MA
		check(A.verbs, extra)
		A.appearance = source
		check(A.verbs, extra)
		A.verbs -= extra
		check(A.verbs)
		A.appearance = old_appearance
