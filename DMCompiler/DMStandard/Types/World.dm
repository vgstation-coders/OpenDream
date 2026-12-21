/world
	var/list/contents = null as opendream_readonly
	var/list/vars as opendream_readonly|opendream_nocompiletimeset

	var/log = null as opendream_nocompiletimeset
	var/channel = "default" as opendream_unimplemented
	var/key as opendream_runtimeonly // BYOND's compiler doesn't know the world has one

	var/area = /area as /area|opendream_readonly
	var/turf = /turf as /turf|opendream_readonly
	var/mob = /mob as /mob

	var/name = null // The compiled file's name, unless the game gives one
	var/time as opendream_nocompiletimeset
	var/timezone = 0 as opendream_readonly|opendream_nocompiletimeset
	var/timeofday as opendream_readonly|opendream_nocompiletimeset
	var/realtime as opendream_readonly|opendream_nocompiletimeset
	var/tick_lag = 1
	var/cpu = 0 as opendream_readonly|opendream_nocompiletimeset
	var/fps = 10
	var/tick_usage as opendream_readonly|opendream_nocompiletimeset
	var/loop_checks = 1 as opendream_unimplemented

	var/maxx = null as num|null
	var/maxy = null as num|null
	var/maxz = null as num|null
	var/icon_size = 32 as num|opendream_readonly
	var/view = 5 as text|num|opendream_readonly
	var/movement_mode = LEGACY_MOVEMENT_MODE as opendream_unimplemented|opendream_readonly

	var/byond_version = DM_VERSION as opendream_readonly|opendream_nocompiletimeset
	var/byond_build = DM_BUILD as opendream_readonly|opendream_nocompiletimeset

	var/version = 0 as num|opendream_unsupported //only used to notify users on the hub - unsupported due to no hub

	var/address as opendream_nocompiletimeset
	var/port = 0 as opendream_compiletimereadonly|opendream_readonly|opendream_nocompiletimeset
	var/internet_address = "127.0.0.1" as opendream_unimplemented|opendream_nocompiletimeset
	var/url as opendream_unimplemented|opendream_readonly|opendream_nocompiletimeset
	var/visibility = 0 as num|opendream_unimplemented //used to control server appearing on the hub - this will have to use ServerStatusCode.Offline/Online
	var/status = null as text|null|opendream_unimplemented //used to display a message appearing under the server on the hub - this will have to use the server desc on the hub
	var/process as opendream_readonly|opendream_nocompiletimeset
	var/list/params = null as opendream_nocompiletimeset

	var/sleep_offline = 0

	var/const/system_type as opendream_noconstfold|opendream_readonly

	var/map_cpu = 0 as opendream_unimplemented|opendream_readonly|opendream_nocompiletimeset
	var/hub = null as text|null|opendream_unsupported //used to mark a game as unique on the hub - unsupported due to no hub
	var/hub_password = "" as text|opendream_unsupported //authentication for above - unsupported due to no hub
	var/reachable as opendream_unimplemented|opendream_readonly|opendream_nocompiletimeset
	var/game_state = 0 as num|opendream_unsupported|opendream_nocompiletimeset //used to display server joinability on the hub - does not actually affect joining - unsupported due to no hub
	var/host = "" as text|opendream_unsupported|opendream_readonly|opendream_nocompiletimeset //contains the key of the world's host - unsupported as OD server does not run as a user
	var/map_format = TOPDOWN_MAP as opendream_unimplemented|opendream_readonly
	var/cache_lifespan = 30 as num|opendream_unsupported|opendream_readonly //used to control cache expiry in RSC - unsupported due to no RSC
	var/executor = "" as text|opendream_unsupported // DMCGI nonsense - there will be no ODCGI
	
	// An OpenDream read-only var that tells you what port Topic() is listening on
	// Remove OPENDREAM_TOPIC_PORT_EXISTS if this is ever removed
	var/const/opendream_topic_port as opendream_noconstfold
	
	proc/New()
	proc/Del()

	proc/Profile(command, type, format)
		set opendream_unimplemented = TRUE
	proc/GetConfig(config_set,param)
	proc/SetConfig(config_set,param,value)
	proc/OpenPort(port)
		set opendream_unimplemented = TRUE
	proc/IsSubscribed(player, type)
		set opendream_unsupported = "OpenDream does not have a premium tier"
	proc/IsBanned(key,address,computer_id,type)

	// Not in BYOND: asked when a player connects, before IsBanned(), for the key they play as.
	// user_id is their account's ID, which stays the same when they rename the account, and name is the account's name.
	// A player given no key, as when an override has a runtime error before it returns one, can't join.
	// Remove OPENDREAM_KEY_HOOK_EXISTS if this is ever removed
	proc/opendream_key(user_id, name)
		return name

	proc/Error(exception)

	proc/Reboot()
		set opendream_unimplemented = TRUE

	proc/Repop()
		set opendream_unimplemented = TRUE

	proc/Export(Addr, File, Persist, Clients)
	proc/Import()
		set opendream_unimplemented = TRUE
	proc/Topic(T,Addr,Master,Keys)

	proc/Tick()
		
	proc/SetScores()
		set opendream_unsupported = "OpenDream does not support hub scores"

	proc/GetScores()
		set opendream_unsupported = "OpenDream does not support hub scores"

	proc/GetMedal()
		set opendream_unsupported = "OpenDream does not support hub medals"

	proc/SetMedal()
		set opendream_unsupported = "OpenDream does not support hub medals"

	proc/ClearMedal()
		set opendream_unsupported = "OpenDream does not support hub medals"

	proc/AddCredits(player, credits, note)
		set opendream_unsupported = "OpenDream does not support hub credits"
		return 0

	proc/GetCredits(player)
		set opendream_unsupported = "OpenDream does not support hub credits"
		return null

	proc/PayCredits(player, credits, note)
		set opendream_unsupported = "OpenDream does not support hub credits"
		return 0

	proc/ODHotReloadInterface()

	proc/ODHotReloadResource(var/file_name)
