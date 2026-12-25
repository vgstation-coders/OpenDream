// Used by GameTests.AnimateFilters.cs. Slides a filter as the clouds of vgstation13's planets do, but from halfway.

/obj/animated_filter
	icon = 'icons.dmi'
	icon_state = "mob"
	var/obj/animated_filter/part

/proc/slide_filter(atom/A)
	A.filters = list(filter(type="layer", name="slide", x=-1000), filter(type="blur", size=1))
	animate(A.filters[1], x = 1000, time = 6000, loop = -1, delay = -3000)
	animate(x = -1000, time = 0)
	A.filters += filter(type="layer", x=5000)

/obj/animated_filter/proc/show(kind, mob/M)
	switch(kind)
		if("object")
			slide_filter(src)
		if("vis_contents")
			part = new
			vis_contents += part
			slide_filter(part)
		if("screen vis_contents")
			part = new
			slide_filter(part)
			vis_contents += part
			screen_loc = "1,1"
			M.client.screen += src
		if("turf")
			slide_filter(loc)

/obj/animated_filter/proc/end()
	if(part)
		del(part)
	if(loc)
		loc.filters = null
	del(src)
