// Verbs that players hold down, as with +REP macros. See GameTests.RepeatingVerbs.cs.

/mob/repeats
	var/runs = 0
	var/slept_at
	var/waiting = FALSE
	var/started_at
	var/order
	var/wait
	var/deferred

/mob/repeats/verb/hold_mob()
	runs++

/obj/repeats
	var/runs = 0
	var/leaves = FALSE

/obj/repeats/verb/hold_thing()
	set src in usr
	runs++
	if(leaves)
		del(usr.client)

/proc/repeating_verbs_stop(obj/repeats/thing, what)
	switch(what)
		if("lost")
			thing.verbs -= /obj/repeats/verb/hold_thing
		if("deleted")
			del(thing)
		if("leaves")
			thing.leaves = TRUE

/proc/repeating_verbs_sleeper(mob/repeats/M)
	spawn()
		while(M.client)
			M.slept_at = world.time
			sleep(world.tick_lag)

// BYOND 516.1689 also runs it after the sleeper, and again in the tick the spawn() ends in. Its spawn(0) and sleep(0) end
// in the same tick.
/mob/repeats/verb/hold_waiting()
	order = (slept_at == world.time) ? "sleeper, verb" : "verb, sleeper"
	if(waiting)
		return
	if(!isnull(started_at))
		wait = round((world.time - started_at) / world.tick_lag, 1)
	started_at = world.time
	waiting = TRUE
	hold_deferred()
	spawn(3 * world.tick_lag)
		waiting = FALSE

/mob/repeats/proc/hold_deferred()
	set waitfor = FALSE
	var/started = world.time
	deferred = ""
	spawn(0)
		if(world.time == started)
			deferred += "spawn 0"
	sleep(0)
	if(world.time == started)
		deferred += ", sleep 0"
