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

/obj/particle_holder/proc/set_up(kind, opacity)
	mouse_opacity = opacity
	if(kind == "filter" || kind == "filtered group")
		filters = filter(type="outline", size=1)
	if(kind == "group" || kind == "filtered group")
		appearance_flags |= KEEP_TOGETHER
		overlays += image('icons.dmi', "mob")
	if(kind == "color")
		color = list(0,1,0, 1,0,0, 0,0,1)
