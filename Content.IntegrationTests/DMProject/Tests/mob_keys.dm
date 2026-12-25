// Which mob a player gets when their key goes to another one, while they're here or away.
// See GameTests.MobKeys.cs. The expected results are what BYOND 516.1689 gives. The mobs log to del_player_steps.

/mob/del_player/typed_key
	key = "Key_Mover"

/mob/del_player/tied
	var/datum/mob_tie/tie

// Its mob has the only reference to it, so it goes with the mob's vars. In BYOND the mob is null by then.
/datum/mob_tie
	var/mob/owner
	var/client/player
	var/key

/datum/mob_tie/Del()
	if(owner)
		if(player)
			owner.client = player
			player.mob = owner
		owner.key = key
	..()

/proc/start_mob_keys(client/player)
	player.mob = new /mob/del_player(locate(1, 1, 1), "old")
	global.del_player_steps = list()

/proc/give_mob_key(client/player, key, what)
	var/turf/T = locate(1, 1, 1)
	var/mob/del_player/old
	for(var/mob/del_player/M in T)
		old = M
	var/mob/del_player/new_mob = new(T, "new")
	global.del_player_steps = list()

	switch(what)
		if("another key")
			new_mob.key = key
		if("another ckey")
			new_mob.ckey = ckey(key)
		if("another in capitals")
			new_mob.key = uppertext(key)
		if("another ckey, old one deleted")
			del(old)
			new_mob.ckey = ckey(key)
		if("another key, then back")
			new_mob.key = key
			old.key = key
		if("own ckey")
			old.ckey = ckey(key)
		if("own key with an @")
			old.key = "@[key]"
		if("null")
			old.key = null
		if("key of its type")
			var/mob/typed = new /mob/del_player/typed_key(T, "typed")
			new_mob.name = typed.key ? "typed key" : "typed null"
		if("mob that's being deleted")
			var/mob/del_player/tied/tied = new(T, "tied")
			tied.tie = new
			tied.tie.owner = tied
			tied.tie.player = player
			tied.tie.key = key
			del(tied)

	. = list(jointext(global.del_player_steps, ", ") || "nothing")
	for(var/mob/M in list(old, new_mob))
		. += "[M.name] [M.key || "null"]"
	. = jointext(., "; ")
	global.del_player_steps = list()

/proc/end_mob_keys()
	. = jointext(global.del_player_steps, ", ")
	for(var/mob/del_player/M in locate(1, 1, 1))
		del(M)
	global.del_player_steps = list()
