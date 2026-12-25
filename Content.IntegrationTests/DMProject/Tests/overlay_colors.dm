// Used by GameTests.OverlayColors.cs. Something with a color, and an overlay, underlay, image or vis_contents with its own.

var/list/test_colors = list(
	"inverted" = list(-1,0,0, 0,-1,0, 0,0,-1, 1,1,1),
	"red and green swapped" = list(0,1,0, 1,0,0, 0,0,1),
	"less green, more blue" = list(1,0,0, 0,0.5,0, 0,0,1, 0,0,0.2),
	"doubled" = list(2,0,0, 0,2,0, 0,0,2)
)

/obj/overlay_colors
	var/obj/shown = new
	var/image/attached

/obj/overlay_colors/proc/set_colors(kind, parent_color, middle_color, own_color, reset_color, mob/viewer)
	remove_shown(viewer)
	color = test_colors[parent_color] || parent_color

	var/image/colored = image('screen_flick.dmi', icon_state = "still")
	colored.color = test_colors[own_color] || own_color
	if (reset_color)
		colored.appearance_flags = RESET_COLOR

	if (middle_color)
		var/image/middle = image(null)
		middle.color = test_colors[middle_color] || middle_color
		middle.overlays += colored
		colored = middle

	switch (kind)
		if ("overlay")
			overlays += colored
		if ("underlay")
			underlays += colored
		if ("image")
			attached = colored
			attached.loc = src
			viewer.client.images += attached
		if ("vis_contents")
			shown.appearance = colored.appearance
			vis_contents += shown

/obj/overlay_colors/proc/set_parent_color()
	color = "#ff8080"

/obj/overlay_colors/proc/animate_parent_color()
	animate(src, color = "#ff8080", time = 600)

/obj/overlay_colors/proc/remove_shown(mob/viewer)
	overlays.Cut()
	underlays.Cut()
	vis_contents.Cut()
	viewer.client.images -= attached
