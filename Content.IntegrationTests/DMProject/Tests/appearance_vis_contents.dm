// Setting an appearance leaves vis_contents alone, and overlays don't get any from what they're made from.
// GameTests.VisContents.cs checks that clients draw what's on the list, and nothing else.

/obj/appearance_vis_contents
	icon = 'screen_flick.dmi'
	icon_state = "still"
	var/obj/shown

/obj/appearance_vis_contents/New()
	..()
	shown = new
	shown.icon = icon
	shown.icon_state = icon_state
	vis_contents += shown

/obj/appearance_vis_contents/Del()
	del(shown)
	..()

/obj/appearance_vis_contents/proc/set_appearance(kind, atom/source)
	switch(kind)
		if("atom")
			appearance = source
		if("appearance")
			appearance = source.appearance
		if("mutable_appearance")
			appearance = new /mutable_appearance(source)
		if("image")
			appearance = image(source)
		if("type")
			appearance = source.type
		if("initial")
			appearance = initial(source.appearance)
		if("animate")
			animate(src, appearance = source, time = 1)
		if("animate to appearance")
			animate(src, appearance = source.appearance, time = 1)
		if("overlay")
			overlays += source
		if("underlay")
			underlays += source
		if("overlays")
			overlays = list(source)
		if("appearance overlay")
			overlays += source.appearance
		if("mutable_appearance overlay")
			overlays += new /mutable_appearance(source)
		if("image overlay")
			overlays += image(source)
		if("overlay of what shows it")
			source:vis_contents += src
			overlays += source
		if("client image")
			for(var/client/C)
				C.images += image(source, src)

/datum/unit_test/appearance_vis_contents/RunTest()
	var/obj/appearance_vis_contents/source = new
	for(var/kind in list("atom", "appearance", "mutable_appearance", "image", "type", "initial", "animate"))
		var/obj/appearance_vis_contents/target = new(locate(1, 1, 1))
		target.set_appearance(kind, source)
		ASSERT(target.vis_contents.len == 1)
		ASSERT(target.vis_contents[1] == target.shown)
		del(target)

	// An overlay is still the same one after the vis_contents of what it was made from change
	var/obj/target = new(locate(1, 1, 1))
	target.overlays += source
	ASSERT(target.overlays[1] == source.appearance)
	source.vis_contents.Cut()
	ASSERT(target.overlays.Find(source.appearance) == 1)
	target.overlays -= source
	ASSERT(target.overlays.len == 0)
	del(target)
	del(source)
