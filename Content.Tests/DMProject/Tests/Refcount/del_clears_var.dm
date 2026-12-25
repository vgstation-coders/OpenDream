// del() sets the var or list entry that it's given to null before the object's Del() runs. The other references to the object
// only go once it's deleted. A proc whose src was deleted by it ends there, with what it had in . so far.

var/global/datum/thing/thing
var/global/datum/holder/holder
var/global/list/things
var/global/seen

/datum/thing/Del()
	seen = "[isnull(global.thing)] [isnull(holder.thing)] [isnull(holder.other)] [isnull(things[1])]"
	..()

/datum/holder
	var/datum/thing/thing
	var/datum/thing/other
	var/static/calls = 0

/datum/holder/proc/itself()
	calls++
	return src

/datum/holder/proc/del_var()
	del(thing)

/proc/set_all()
	var/datum/thing/T = new
	global.thing = T
	holder.thing = T
	holder.other = T
	things = list(T, "after")

/proc/check(expected)
	ASSERT(seen == expected)
	ASSERT(isnull(global.thing))
	ASSERT(isnull(holder.thing))
	ASSERT(isnull(holder.other))
	ASSERT(length(things) == 2 && isnull(things[1]))
	seen = null

/datum/victim/proc/del_src()
	. = "before"
	del(src)
	. = "after"

/datum/victim/proc/del_src_in(datum/killer/killer)
	. = "before"
	killer.kill(src)
	. = "after"

/datum/killer
	var/went_on = FALSE

/datum/killer/proc/kill(datum/victim/victim)
	del(victim)
	went_on = TRUE

/proc/RunTest()
	holder = new

	set_all()
	del(global.thing)
	check("1 0 0 0")

	set_all()
	del(holder.thing)
	check("0 1 0 0")

	set_all()
	holder.del_var()
	check("0 1 0 0")

	set_all()
	del(holder?.other)
	check("0 0 1 0")

	set_all()
	del(things[1])
	check("0 0 0 1")

	set_all()
	del(holder.itself().thing)
	check("0 1 0 0")
	ASSERT(holder.calls > 0)

	set_all()
	var/datum/thing/T = global.thing
	del(T)
	check("0 0 0 0")

	var/datum/holder/nothing
	del(nothing?.thing)
	del(nothing)

	var/datum/victim/victim = new
	ASSERT(victim.del_src() == "before")
	ASSERT(isnull(victim))

	victim = new
	var/datum/killer/killer = new
	ASSERT(victim.del_src_in(killer) == "before")
	ASSERT(killer.went_on)
