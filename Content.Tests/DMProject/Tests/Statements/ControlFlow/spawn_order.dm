// spawn() copies the proc's arguments and locals, and spawned blocks run in the order they were made

/var/list/spawn_order_events = list()

/datum/spawn_order_item
	var/id

/proc/spawns_in_loop(prefix)
	for (var/i in 1 to 3)
		var/datum/spawn_order_item/item = new
		item.id = i * 10
		spawn(0)
			spawn_order_events += "[prefix][i]:[item.id]"
			spawn(0) // A spawn from a spawned block
				spawn_order_events += "[prefix][i]+"
	spawn_order_events += "[prefix] done"

/proc/RunTest()
	spawns_in_loop("a")
	spawns_in_loop("b")
	ASSERT(jointext(spawn_order_events, ",") == "a done,b done")

	spawn(-1) // Runs right away
		spawn_order_events += "now"
	ASSERT(jointext(spawn_order_events, ",") == "a done,b done,now")

	var/waited = 0
	while (spawn_order_events.len < 15 && waited < 100)
		sleep(-1)
		waited++

	ASSERT(jointext(spawn_order_events, ",") == "a done,b done,now,a1:10,a2:20,a3:30,b1:10,b2:20,b3:30,a1+,a2+,a3+,b1+,b2+,b3+")
