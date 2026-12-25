// Deleting a player's mob disconnects them, as BYOND does, unless its Del() gives them another one first.
// See GameTests.DelPlayer.cs. The expected order is what BYOND 516.1689 gives.

var/global/list/del_player_steps

/client/Del()
	global.del_player_steps += "client leaves [mob ? mob.name : "no mob"]"
	..()

/client/New()
	. = ..()
	if(key == "DeletedInNew")
		del(src)

/mob/Login()
	..()
	if(key == "DeletedInLogin")
		del(src)

/mob/del_player
	var/saves_player = FALSE

/mob/del_player/New(loc, new_name)
	name = new_name

/mob/del_player/Login()
	..()
	global.del_player_steps += "[name] in"

/mob/del_player/Logout()
	global.del_player_steps += "[name] out"
	..()

/mob/del_player/Del()
	global.del_player_steps += "[name] deleted with [client ? "a client" : "no client"]"
	if(saves_player)
		client.mob = new /mob/del_player(locate(1, 1, 1), "new")
	..()

/obj/del_player
	var/client/saves

/obj/del_player/Del()
	global.del_player_steps += "[name] deleted"
	if(saves)
		saves.mob = new /mob/del_player(locate(1, 1, 1), "new")
	..()

/proc/del_player(client/player, what)
	var/turf/T = locate(1, 1, 1)
	var/key = player.key
	var/mob/del_player/old = new(T, "old")
	var/obj/del_player/held = new(old)
	held.name = "held"
	player.mob = old
	global.del_player_steps = list()

	switch(what)
		if("mob")
			del(old)
		if("mob in a box")
			var/obj/box = new(T)
			old.loc = box
			del(box)
		if("mob that saves its player")
			old.saves_player = TRUE
			del(old)
		if("mob with a thing that saves its player")
			held.saves = player
			del(old)
		if("client.mob")
			del(player.mob)
		if("client")
			del(player)

	global.del_player_steps += "then [player ? (player.mob ? player.mob.name : "no mob") : "no client"]"

	// A new mob comes too late now. With their key, it's what they come back to.
	if(!player && !old)
		var/mob/del_player/late = new(T, "late")
		try
			player.mob = late
		catch
			global.del_player_steps += "can't set client.mob"
		late.key = key

	return jointext(global.del_player_steps, ", ")

/proc/del_player_new_mob(client/player)
	global.del_player_steps = list()
	player.mob = new /mob/del_player(locate(1, 1, 1), "new")
	return jointext(global.del_player_steps, ", ")

/proc/get_del_player_steps()
	. = jointext(global.del_player_steps, ", ")
	global.del_player_steps = list()
