// Used by GameTests.Particles.cs

/particles/test
	width = 120
	height = 120
	count = 50
	spawning = 50
	position = generator("box", list(-60, -60), list(60, 60))

/obj/particle_holder
	icon = 'icons.dmi'
	icon_state = "mob"
	particles = new /particles/test
	var/obj/plane_master

/obj/particle_holder/Del()
	if(plane_master)
		del(plane_master)
	..()

/obj/particle_holder/proc/set_up(kind, opacity, mob/viewer)
	mouse_opacity = opacity
	if(kind == "filter" || kind == "filtered group" || kind == "filter on a plane with a color matrix")
		filters = filter(type="outline", size=1)
	if(kind == "group" || kind == "filtered group")
		appearance_flags |= KEEP_TOGETHER
		overlays += image('icons.dmi', "mob")
	if(kind == "color")
		color = list(0,1,0, 1,0,0, 0,0,1)
	if(kind == "filter on a plane with a color matrix")
		plane = 14
		plane_master = new
		plane_master.appearance_flags = PLANE_MASTER
		plane_master.screen_loc = "CENTER,CENTER"
		plane_master.plane = 14
		plane_master.color = list(0,1,0, 1,0,0, 0,0,1)
		viewer.client.screen += plane_master

/obj/particle_holder/proc/set_color(kind)
	var/list/matrix = list(0,1,0,0, 0.5,0,0,0, 0,0,1,0, 0,0,0,0.5, 0.2,-0.4,-1,0)
	particles.color = kind == "matrix" ? matrix : generator("color", matrix, matrix)
