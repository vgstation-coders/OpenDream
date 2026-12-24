// Setting an appearance leaves vis_contents alone. GameTests.VisContents.cs checks that clients draw what's on the list.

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

/datum/unit_test/appearance_vis_contents/RunTest()
	var/obj/appearance_vis_contents/source = new
	for(var/kind in list("atom", "appearance", "mutable_appearance", "image", "type", "initial", "animate"))
		var/obj/appearance_vis_contents/target = new(locate(1, 1, 1))
		target.set_appearance(kind, source)
		ASSERT(target.vis_contents.len == 1)
		ASSERT(target.vis_contents[1] == target.shown)
		del(target)
	del(source)
