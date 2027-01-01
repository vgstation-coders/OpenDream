// Used by GameTests.ImageOverride.cs. What's drawn is told apart by its icon_state.

/proc/image_override_part(name)
	return image('screen_flick.dmi', icon_state = name)

/obj/image_override
	icon = 'screen_flick.dmi'
	icon_state = "atom"
	pixel_x = 8
	color = "#8080ff"
	alpha = 128
	maptext = "text"
	var/obj/shown = new
	var/list/image/images = list()

/obj/image_override/New()
	..()
	overlays += image_override_part("overlay")
	underlays += image_override_part("underlay")
	shown.icon = icon
	shown.icon_state = "vis_contents"
	vis_contents += shown

/obj/image_override/proc/add_image(mob/viewer, name, override)
	var/image/I = image_override_part(name)
	I.overlays += image_override_part("[name]'s overlay")
	I.underlays += image_override_part("[name]'s underlay")
	I.pixel_x = 3
	I.color = "#ff80ff"
	I.override = override
	I.loc = src
	images += I
	viewer.client.images += I

/obj/image_override/proc/set_up(mob/viewer, kind)
	if (kind == "group")
		appearance_flags |= KEEP_TOGETHER
		blend_mode = BLEND_ADD
	if (kind == "render_target")
		render_target = "image_override"
	if (kind != "no override")
		add_image(viewer, "first", 1)
	add_image(viewer, "plain", 0)
	if (kind == "plane")
		plane = FLOAT_PLANE + 8
		for (var/image/I in images)
			I.plane = FLOAT_PLANE + 8
	if (kind == "two")
		add_image(viewer, "last", 1)
	if (kind == "nothing to draw")
		mouse_opacity = 2
		for (var/image/I in images)
			I.icon = null
			I.overlays = null
			I.underlays = null

/obj/image_override/proc/remove_images(mob/viewer)
	viewer.client.images -= images
