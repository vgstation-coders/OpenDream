// Used by GameTests.PlaneMasters.cs. A mob on a plane that its viewer can hide, as vgstation13 does with ghosts.

/obj/test_plane_master
	appearance_flags = PLANE_MASTER
	screen_loc = "CENTER,CENTER"

/obj/test_plane_master/ghosts
	plane = 13

/obj/test_plane_master/lighting
	plane = 15
	blend_mode = BLEND_MULTIPLY

/obj/test_plane_master/other_map // As a camera console in vgstation13 has, in its own window
	plane = 14
	blend_mode = BLEND_MULTIPLY
	screen_loc = "other:CENTER,CENTER"

/mob/on_hidden_plane
	icon = 'screen_flick.dmi'
	icon_state = "still"
	plane = 13
	var/list/plane_masters

/mob/on_hidden_plane/proc/add_plane_masters(mob/viewer)
	plane_masters = list(new /obj/test_plane_master/ghosts, new /obj/test_plane_master/lighting, new /obj/test_plane_master/other_map)
	viewer.client.screen += plane_masters

/mob/on_hidden_plane/proc/set_plane(alpha, mouse_opacity)
	var/obj/plane_master = plane_masters[1]
	plane_master.alpha = alpha
	plane_master.mouse_opacity = mouse_opacity

/mob/on_hidden_plane/proc/set_client_color(mob/viewer, kind)
	switch(kind)
		if("none")
			viewer.client.color = "#ffffffff"
		if("plain")
			viewer.client.color = "#33ff33"
		if("alpha to color") // As vgstation13 has for giant spiders
			viewer.client.color = list(1,0,0,0, 0,0.2,0,0, 0,0.2,0.2,0, 0,0,-0.1,1, 0,0,0,0)

/mob/on_hidden_plane/proc/set_blend_modes(ghosts, lighting)
	var/obj/ghost_master = plane_masters[1]
	var/obj/lighting_master = plane_masters[2]
	ghost_master.blend_mode = ghosts
	lighting_master.blend_mode = lighting

/mob/on_hidden_plane/proc/remove_plane_masters(mob/viewer)
	viewer.client.screen -= plane_masters
	for(var/obj/plane_master in plane_masters)
		del(plane_master)
