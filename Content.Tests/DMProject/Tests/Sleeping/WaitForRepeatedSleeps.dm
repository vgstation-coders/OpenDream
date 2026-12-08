// A waitfor = FALSE proc returns to its caller at its first sleep, then keeps running through later sleeps

/var/list/repeated_sleep_events = list()
/var/background_iterations = 0

/proc/sleeps_three_times(tag)
	set waitfor = FALSE
	. = 1
	repeated_sleep_events += "[tag]1"
	sleep(-1)
	. = 2
	repeated_sleep_events += "[tag]2"
	sleep(0)
	. = 3
	repeated_sleep_events += "[tag]3"
	sleep(-1)
	repeated_sleep_events += "[tag]4"
	return 4

/proc/calls_sleeper()
	set waitfor = FALSE
	. = sleeps_three_times("b")
	repeated_sleep_events += "c[.]"
	sleep(-1)
	repeated_sleep_events += "c2"

/proc/background_loop()
	set waitfor = FALSE
	set background = TRUE
	for (var/i in 1 to 200)
		background_iterations++

/proc/events_tagged(tag)
	. = list()
	for (var/event in repeated_sleep_events)
		if (copytext(event, 1, 2) == tag)
			. += event
	return jointext(., ",")

/proc/RunTest()
	ASSERT(sleeps_three_times("a") == 1)
	ASSERT(jointext(repeated_sleep_events, ",") == "a1")

	calls_sleeper()
	ASSERT(events_tagged("b") == "b1")
	ASSERT(events_tagged("c") == "c1")

	background_loop()
	ASSERT(background_iterations >= 1)

	var/waited = 0
	while ((background_iterations < 200 || !("a4" in repeated_sleep_events) || !("b4" in repeated_sleep_events) || !("c2" in repeated_sleep_events)) && waited < 1000)
		sleep(-1)
		waited++

	// Each of the sleepers kept going in order
	ASSERT(background_iterations == 200)
	ASSERT(events_tagged("a") == "a1,a2,a3,a4")
	ASSERT(events_tagged("b") == "b1,b2,b3,b4")
	ASSERT(events_tagged("c") == "c1,c2")
