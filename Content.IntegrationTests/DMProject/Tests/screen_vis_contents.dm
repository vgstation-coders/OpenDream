// Used by GameTests.ScreenVisContents.cs. Each part's name is its layer.

/obj/screen_vis_contents
	icon = 'screen_flick.dmi'
	icon_state = "still"
	name = "layer 9 of the map"
	layer = 9
	var/list/shown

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
	holder.vis_contents = list(part(6), part(2))

	for(var/obj/O in list(part(5), holder, part(3)))
		O.screen_loc = "1,1"
		C.screen += O

/obj/screen_vis_contents/proc/end()
	for(var/obj/O in shown)
		del(O)
