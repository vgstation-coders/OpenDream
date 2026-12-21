// IGNORE: DM tests have no players, so DMTests.OpenDreamKey.cs logs some in to this world
// What each return value of /world/opendream_key() does to the player who is joining

var/global/list/opendream_key_calls = list()
var/global/list/opendream_key_isbanned_keys = list()

/world/opendream_key(user_id, name)
	opendream_key_calls += "[user_id]|[name]"

	switch(name)
		if("Linked") return "Linked Key"
		if("Banned") return "Banned Key"
		if("Null") return null
		if("EmptyText") return ""
		if("NoCkey") return "!!!"
		if("Number") return 42
		if("Sleeps")
			sleep(1)
			return "Slept Key"
		if("Crashes") CRASH("before . is set")
		if("CrashesKeyed")
			. = "Crashed Key"
			CRASH("after . is set")
		if("Recurses") return opendream_key_recurse()

	return ..()

/world/IsBanned(key, address, computer_id, type)
	opendream_key_isbanned_keys += key
	if(key == "Banned Key")
		return list("message" = "banned as Banned Key")

/proc/opendream_key_recurse()
	return opendream_key_recurse() + 1

/proc/OpenDreamKeyLastCall()
	return opendream_key_calls.len ? opendream_key_calls[opendream_key_calls.len] : null

/proc/OpenDreamKeyLastBanCheck()
	return opendream_key_isbanned_keys.len ? opendream_key_isbanned_keys[opendream_key_isbanned_keys.len] : null

/proc/OpenDreamKeyClientVars(client/C)
	return "[C.key]|[C.ckey]|[C.opendream_user_id]|[isnull(C.opendream_account_created) ? "null" : C.opendream_account_created]"
