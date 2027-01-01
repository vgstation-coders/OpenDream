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

	if (kind == "overlay in a group")
		appearance_flags |= KEEP_TOGETHER
	overlays += text
