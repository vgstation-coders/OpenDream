// Used by GameTests.MaptextClicks.cs

/obj/maptext_clicks
	icon = 'icons.dmi'
	icon_state = "mob"

// Text above it, in a 32x32 box
/obj/maptext_clicks/proc/set_up(kind, opacity, mob/viewer)
	mouse_opacity = opacity
	if (kind == "atom")
		maptext = "text"
		maptext_y = 32
		return

	var/image/text = image(null)
	text.maptext = "text"
	text.maptext_y = 32
	if (kind == "image")
		text.loc = src
		viewer.client.images += text
		return

	if (kind == "vis_contents with its ID")
		var/obj/child = new
		child.vis_flags = VIS_INHERIT_ID
		child.maptext = "text"
		child.maptext_y = 32
		vis_contents += child
		return

	if (kind == "overlay in a group" || kind == "overlay in a group with a filter")
		appearance_flags |= KEEP_TOGETHER
	if (kind == "overlay in a group with a filter")
		filters += filter(type = "outline", size = 1)
	overlays += text
