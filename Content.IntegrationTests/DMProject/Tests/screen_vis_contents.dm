// Used by GameTests.ScreenVisContents.cs. Each part's name is its layer.

/obj/screen_vis_contents
	icon = 'screen_flick.dmi'
	icon_state = "still"
	name = "layer 9"
	layer = 9
	var/list/shown
	var/turf/shown_turf

/obj/screen_vis_contents/proc/part(layer)
	var/obj/O = new
	O.icon = icon
	O.icon_state = icon_state
	O.name = "layer [layer]"
	O.layer = layer
	shown += O
	return O

/obj/screen_vis_contents/proc/show(client/C)
	shown = list()
	var/obj/holder = part(4)
	var/image/overlay = image(icon, icon_state)
	overlay.name = "layer 4 overlay"
	holder.overlays += overlay

	// With this object on it
	shown_turf = loc
	shown_turf.icon = icon
	shown_turf.icon_state = icon_state
	shown_turf.name = "layer 2.5"
	shown_turf.layer = 2.5
	holder.vis_contents = list(part(6), part(2), shown_turf)

	// Behind the map, with what takes its layer
	var/obj/background = part(BACKGROUND_LAYER + 1)
	var/obj/inheriting = part(7)
	inheriting.name = "layer inherited"
	inheriting.vis_flags = VIS_INHERIT_LAYER
	background.vis_contents = list(inheriting)

	for(var/obj/O in list(part(5), holder, part(3), background))
		O.screen_loc = "1,1"
		C.screen += O

/obj/screen_vis_contents/proc/end()
	for(var/obj/O in shown)
		del(O)
	shown_turf.icon = initial(shown_turf.icon)
	shown_turf.icon_state = initial(shown_turf.icon_state)
	shown_turf.name = initial(shown_turf.name)
	shown_turf.layer = initial(shown_turf.layer)
