// Used by GameTests.ClientLists.cs. client.screen and client.images hold everything once, whatever is done to them.

/obj/client_lists
	icon = 'screen_flick.dmi'
	icon_state = "still"
	screen_loc = "1,1"

/obj/client_lists/proc/make(name, images, turf/T)
	if(images)
		var/image/I = image('screen_flick.dmi', T, "still")
		I.name = name
		return I

	var/obj/client_lists/O = new
	O.name = name
	return O

/obj/client_lists/proc/names(list/L)
	. = list()
	for(var/i in 1 to L.len)
		var/datum/thing = L[i]
		. += isnull(thing) ? "null" : thing:name
	return jointext(., ",")

// What's in the list after each step. BYOND 516.1689 gives the same.
/obj/client_lists/proc/do_steps(client/C, images, turf/T)
	var/list/L = images ? C.images : C.screen
	var/a = make("a", images, T)
	var/b = make("b", images, T)
	var/c = make("c", images, T)
	var/d = make("d", images, T)
	var/list/steps = list()

	L.Cut()
	L += a
	L += a
	steps += "add twice: [names(L)]"
	L += list(b, c, a, b)
	steps += "add a list: [names(L)]"
	L |= list(c, a, d)
	steps += "combine: [names(L)]"
	L -= a
	steps += "remove: [names(L)]"
	L.Add(a, b)
	steps += "add again: [names(L)]"
	L.Insert(1, c)
	L.Cut(1, 2)
	L.Insert(1, b)
	steps += "insert: [names(L)]"
	L.Cut(0)
	steps += "cut: [names(L)]"

	if(images)
		C.images = list(a, b, a, c)
		C.images = C.images
	else
		C.screen = list(a, b, a, c)
		C.screen = C.screen
	steps += "assign: [names(L)]"

	L += b
	del(b)
	steps += "delete: [names(L)]"
	return jointext(steps, "\n")

// Something that was deleted can't be listed. BYOND gives a runtime error for each of these, and lists only a.
/obj/client_lists/proc/add_deleted(client/C, images, turf/T)
	var/list/L = images ? C.images : C.screen
	var/a = make("a", images, T)
	var/b = make("b", images, T)
	var/deleted = b
	del(b)

	if(images)
		C.images = list(a, deleted)
	else
		C.screen = list(a, deleted)
	L += deleted
	L |= list(deleted)
	return names(L)

/obj/client_lists/proc/move_images(client/C, turf/T)
	for(var/image/I in C.images)
		I.loc = T

/obj/client_lists/proc/remove(client/C, name)
	for(var/obj/O in C.screen)
		if(O.name == name)
			C.screen -= O
	for(var/image/I in C.images)
		if(I.name == name)
			C.images -= I
