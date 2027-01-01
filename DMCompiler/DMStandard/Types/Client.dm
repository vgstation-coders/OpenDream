/client
	var/list/verbs = null as opendream_nocompiletimeset
	var/list/screen = null
	var/list/images = null as opendream_nocompiletimeset
	var/list/vars as opendream_readonly|opendream_nocompiletimeset

	var/atom/statobj as opendream_nocompiletimeset
	var/statpanel as opendream_nocompiletimeset
	var/default_verb_category = "Commands"

	var/tag as opendream_nocompiletimeset
	var/tmp/parent_type as opendream_readonly
	var/CGI as opendream_unimplemented|opendream_nocompiletimeset
	var/command_text as opendream_unimplemented
	var/show_map = 1 as opendream_unimplemented
	var/pixel_step_size = 0 as opendream_unimplemented
	var/const/type = /client

	var/mob/mob // TODO: as /mob|null
	var/atom/eye as opendream_nocompiletimeset
	var/lazy_eye = 0 as opendream_unimplemented
	var/perspective = MOB_PERSPECTIVE
	var/edge_limit = null as opendream_unimplemented
	var/view
	var/pixel_x = 0 as opendream_unimplemented
	var/pixel_y = 0 as opendream_unimplemented
	var/pixel_z = 0 as opendream_unimplemented
	var/pixel_w = 0 as opendream_unimplemented
	var/show_popup_menus = 1
	var/show_verb_panel = 1 as opendream_unimplemented

	var/byond_version = DM_VERSION as opendream_readonly|opendream_nocompiletimeset
	var/byond_build = DM_BUILD as opendream_readonly|opendream_nocompiletimeset

	var/address as opendream_readonly|opendream_nocompiletimeset
	var/inactivity = 0 as opendream_unimplemented|opendream_readonly|opendream_nocompiletimeset
	var/key as text|null
	var/ckey as text|null|opendream_nocompiletimeset
	var/connection as opendream_readonly|opendream_nocompiletimeset
	var/computer_id = 0 as opendream_readonly|opendream_nocompiletimeset
	var/opendream_user_id as opendream_readonly|opendream_nocompiletimeset // Not in BYOND: the ID of the player's account, see /world/proc/opendream_key()
	var/opendream_account_created as opendream_readonly|opendream_nocompiletimeset // Not in BYOND: the day the player's account was made, "YYYY-MM-DD", or null if it isn't known
	var/tick_lag = 0 as opendream_unimplemented
	var/authenticate = TRUE as opendream_unimplemented|opendream_readonly // TODO: auth.mode CVar

	var/timezone as opendream_readonly|opendream_nocompiletimeset

	var/script as opendream_unimplemented
	var/color
	var/control_freak = 0 as num // Only whether the player can use macros of their own, as there's no Options & Messages window or custom skin to turn off
	var/mouse_pointer_icon
	var/preload_rsc = 1 as opendream_unimplemented
	var/fps = 0 as opendream_unimplemented
	var/dir = NORTH as opendream_unimplemented
	var/gender = NEUTER as text|opendream_unsupported|opendream_readonly
	var/glide_size as opendream_unimplemented
	var/virtual_eye as opendream_unimplemented|opendream_nocompiletimeset
	
	var/list/bounds as opendream_readonly
	var/bound_x as opendream_readonly
	var/bound_y as opendream_readonly
	var/bound_width as opendream_readonly
	var/bound_height as opendream_readonly

	proc/New(TopicData)
		// Search every mob for one with our ckey
		// TODO: This /mob|mob thing is kinda silly huh?
		var/our_ckey = ckey
		for (var/mob/M as /mob|mob in world)
			if (M.ckey == our_ckey) // The mob may have been given their key in another spelling
				mob = M
				break

		if (mob == null) // No existing mob, create a default one
			var/mob/initial_mob = new world.mob()
			
			eye = initial_mob
			statobj = initial_mob
			mob = initial_mob
		return mob

	proc/Del()

	proc/Topic(href, list/href_list, datum/hsrc)
		if (hsrc != null)
			hsrc.Topic(href, href_list)

	proc/Stat()
		if (istype(statobj, /atom))
			statobj.Stat()

	proc/Command(command as command_text)
		set opendream_unimplemented = TRUE

	proc/Import(Query)
		set opendream_unimplemented = TRUE
	proc/Export(file)
		set opendream_unimplemented = TRUE
	proc/AllowUpload(filename, filelength)
		return TRUE

	proc/SoundQuery()
	proc/MeasureText(text, style, width=0)

	proc/Move(loc, dir)
		mob.Move(loc, dir)

	verb/North()
		set name = ".north"
		Move(get_step(mob, NORTH), NORTH)

	verb/South()
		set name = ".south"
		Move(get_step(mob, SOUTH), SOUTH)

	verb/East()
		set name = ".east"
		Move(get_step(mob, EAST), EAST)

	verb/West()
		set name = ".west"
		Move(get_step(mob, WEST), WEST)

	verb/Northeast()
		set name = ".northeast"
		Move(get_step(mob, NORTHEAST), NORTHEAST)

	verb/Southeast()
		set name = ".southeast"
		Move(get_step(mob, SOUTHEAST), SOUTHEAST)

	verb/Southwest()
		set name = ".southwest"
		Move(get_step(mob, SOUTHWEST), SOUTHWEST)

	verb/Northwest()
		set name = ".northwest"
		Move(get_step(mob, NORTHWEST), NORTHWEST)

	verb/Center()
		set name = ".center"
		//TODO: walk(usr, 0)

	proc/Click(atom/object, location, control, params)
		object.Click(location, control, params)

	proc/DblClick(atom/object, location, control, params)
		object.DblClick(location,control,params)

	proc/MouseDown(atom/object, location, control, params)
		object.MouseDown(location, control, params)

	proc/MouseDrag(atom/src_object,over_object,src_location,over_location,src_control,over_control,params)
		src_object.MouseDrag(over_object,src_location,over_location,src_control,over_control,params)

	proc/MouseDrop(atom/src_object,over_object,src_location,over_location,src_control,over_control,params)
		src_object.MouseDrop(over_object,src_location,over_location,src_control,over_control,params)

	proc/MouseEntered(atom/object,location,control,params)
		set opendream_unimplemented = TRUE
		object.MouseEntered(location,control,params)

	proc/MouseExited(atom/object,location,control,params)
		set opendream_unimplemented = TRUE
		object.MouseExited(location,control,params)

	proc/MouseMove(atom/object,location,control,params)
		set opendream_unimplemented = TRUE
		object.MouseMove(location,control,params)

	proc/MouseUp(atom/object,location,control,params)
		object?.MouseUp(location,control,params)

	proc/MouseWheel(atom/object,delta_x,delta_y,location,control,params)
		object?.MouseWheel(delta_x,delta_y,location,control,params)

	proc/IsByondMember()
		set opendream_unsupported = "OpenDream has no premium tier."
		return FALSE
	proc/CheckPassport(passport_identifier)
		set opendream_unsupported = "OpenDream does not support subscribing to games"
	proc/SendPage(msg, recipient, options)
		set opendream_unsupported = "OpenDream does not implement a pager"
	proc/GetAPI(Api, Name)
		set opendream_unimplemented = "Steam Achievements API will not be supported"
	proc/SetAPI(Api, Key, Value)
		set opendream_unimplemented = "Steam Achievements API will not be supported"
	proc/RenderIcon(object)
		set opendream_unimplemented = TRUE
		return object