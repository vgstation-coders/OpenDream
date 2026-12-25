// Used by GameTests.ClientColor.cs

/obj/client_color
	icon = 'icons.dmi'
	icon_state = "mob"
	var/list/shown

/obj/client_color/proc/part(name, flags, color, atom/loc)
	var/obj/client_color/O = new(loc)
	O.name = name
	O.appearance_flags = flags
	O.color = color
	var/image/I = image('icons.dmi', "mob")
	I.name = "[name] overlay"
	I.appearance_flags = RESET_COLOR
	O.overlays += I
	return O

/obj/client_color/proc/show(client/C)
	shown = list(
		part("sprite", 0, null, loc),
		part("no client color", NO_CLIENT_COLOR, null, loc),
		part("own color", 0, "#80ff00", loc),
		part("own matrix", 0, list(2,0,0, 0,2,0, 0,0,2), loc),
		part("group", KEEP_TOGETHER, null, loc),
		part("screen", 0, null, null),
		part("plane master", PLANE_MASTER, "#ff8080", null)
	)
	for(var/obj/O in shown)
		if(!O.loc)
			O.screen_loc = "1,1"
			C.screen += O
	var/obj/plane_master = shown[length(shown)]
	plane_master.plane = 5

/obj/client_color/proc/end(client/C)
	animate(C)
	C.color = "#ffffffff" // Its alpha too
	for(var/obj/O in shown)
		C.screen -= O
		del(O)
	del(src)

/obj/client_color/proc/set_color(client/C, kind)
	switch(kind)
		if("none")
			C.color = null
		if("plain")
			C.color = "#33FF33"
		if("matrix")
			C.color = list(0,1,0, 1,0,0, 0,0,1)

/obj/client_color/proc/animate_color(client/C, flags)
	C.color = "#ff0000"
	animate(C, color = "#0000ff", time = 6000, delay = -3000, flags = flags)
	return C.color

// What each is in BYOND
/obj/client_color/proc/read_back(client/C)
	var/list/results = list(json_encode(C.color))
	for(var/color in list("#33FF33", "blue", "#8080ff80", "#ffffff", "zork", 5,
		list(0,1,0, 1,0,0, 0,0,1),
		list(1,0,0,0, 0,0.2,0,0, 0,0,1,0, 0,0,0,1),
		list(1,0,0, 0,1,0, 0,0,1, 0.25,0,0),
		null))
		C.color = color
		results += json_encode(C.color)
	C.color = "#ffffffff"
	results += json_encode(initial(C.color))
	return jointext(results, " ")
