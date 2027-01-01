//Setup code - put whatever you need for testing here.
/turf
/turf/border
/mob/test

var/global/list/areas_by_type = list()
/area/New()
	areas_by_type[type] = src
	

//The actual tests
//NOTE: Tests placed in the IntegrationTests suite
// should actually require a normal server in order to work.
// Tests that only check generic DM behaviour that is not icon nor map-facing
// should be done within Content.Tests.
// ALSO NOTE: If you're getting strange results, try rebuilding to make sure this DM file is copied correctly.

//Basic sanity check that the map actually loads correctly.
/proc/test_world_init()
	var/a = 0
	var/b = 0
	for(var/turf/t in world)
		if(istype(t,/turf/border))
			b += 1
		else
			a += 1
	if(a + b != 75)
		CRASH("Map probably failed to load; expected 75 tiles in the map, instead found [a + b].")

//Called by GameTests.Input.cs
/proc/ask_without_as(client/C, default_value)
	return input(C, "Message", "Title", default_value)

/proc/ask_as_text(client/C, default_value)
	return input(C, "Message", "Title", default_value) as text

//Called by GameTests.Sounds.cs
/proc/play_sound(client/C, file, channel, volume, repeat)
	C << sound(file, repeat = repeat, wait = 0, channel = channel, volume = volume)

/proc/stop_sound(client/C, channel)
	C << sound(null, repeat = 0, wait = 0, channel = channel, volume = 0)

//Used by GameTests.Verbs.cs. Each marks what it ran on.
/mob/with_verb/verb/own_verb()
	src.name = "used"

/mob/with_verb/verb/say_verb(message as text)
	set name = "Say"
	usr.desc = message

/obj/carried/verb/carried_verb()
	set src in usr
	src.name = "used"

/obj/holder/verb/holder_verb()
	set src = usr.loc
	src.name = "used"

//Those that start with "menu" are in the right click menu
/obj/in_menu/verb/menu_default()
/obj/in_menu/verb/menu_in_usr()
	set src in usr
	src.name = "used"
/obj/in_menu/verb/menu_text(T as text)
	set src in usr
	src.desc = T
/obj/in_menu/verb/menu_no_category()
	set src in usr
	set category = null
/obj/in_menu/verb/menu_in_view()
	set src in view(1)
/obj/in_menu/verb/menu_in_world()
	set src in world
/obj/in_menu/verb/not_in_popup()
	set src in usr
	set popup_menu = 0
/obj/in_menu/verb/not_hidden()
	set src in usr
	set hidden = 1
/obj/in_menu/verb/not_invisible()
	set src in usr
	set invisibility = 100
/obj/in_menu/verb/not_implicit()
	set src = view(1)
/obj/in_menu/verb/not_usr_loc()
	set src = usr.loc
/mob/in_menu/verb/not_usr()
/mob/in_menu/verb/menu_obj(obj/O as obj in view())

/datum/unit_test/proc/RunTest()
	throw EXCEPTION("You must override RunTest()")

// CI runs these tests in both movement modes: Move() and Enter() share the work differently in this one
#ifdef TILE_MOVEMENT
/world
	movement_mode = TILE_MOVEMENT_MODE
#endif

/world/New()
	// prepare areas
	for(var/area_subtype in typesof(/area) - /area)
		new area_subtype()
	for(var/subtype in typesof(/datum/unit_test))
		if(subtype == /datum/unit_test) //skip the base class
			continue
		var/datum/unit_test/TEST = new subtype()
		TEST.RunTest()
		del(TEST) //and clean up
	world.log << "IntegrationTests successful, /world/New() exiting..."

//Used by GameTests.VerbArguments.cs. Each verb writes what it got to its mob's desc.
var/global/list/args_mobs = list()
var/global/args_evaluated = ""

/proc/args_set_mobs(...)
	args_mobs = args.Copy()

/proc/args_describe(value)
	if(isnull(value)) return "null"
	if(isnum(value)) return "num [value]"
	if(istext(value)) return "text [value]"
	if(ispath(value)) return "path [value]"
	if(isfile(value)) return "file [value]"
	var/atom/A = value
	return "[A.type] [A.name]"

/proc/args_list_after(first)
	args_evaluated += "([args_describe(first)])"
	return list(first, "other")

/client/AllowUpload(filename, filelength)
	return filename != "refused.ogg"

/mob/args
	name = "Tester"
	var/list/held = list("card one", "card two")

/mob/args/human
	name = "Human"

/obj/args_thing

/mob/args/proc/held_cards()
	return held

/mob/args/verb/mob_in_global(mob/M in args_mobs)
	desc = args_describe(M)
/mob/args/verb/human_in_global(mob/args/human/M as mob in args_mobs)
	desc = args_describe(M)
/mob/args/verb/atom_in_world(atom/A in world)
	desc = args_describe(A)
/mob/args/verb/turf_in_world(turf/T in world)
	desc = args_describe(T)
/mob/args/verb/movable_in_world(atom/movable/A in world)
	desc = args_describe(A)
/mob/args/verb/mob_or_obj(atom/A as mob|obj in args_mobs)
	desc = args_describe(A)
/mob/args/verb/untyped_in(A in args_mobs)
	desc = args_describe(A)
/mob/args/verb/in_constants(task in list("write", "show it", "delete"))
	desc = args_describe(task)
/mob/args/verb/in_one(task in list("only"))
	desc = args_describe(task)
/mob/args/verb/in_none(task in list())
	desc = args_describe(task)
/mob/args/verb/in_src_proc(card in held_cards())
	desc = args_describe(card)
/mob/args/verb/in_src_contents(obj/O in src)
	desc = args_describe(O)
/mob/args/verb/nullable(task as null|anything in list("a", "b"))
	desc = args_describe(task)
/mob/args/verb/with_default(task = "b" in list("a", "b"))
	desc = args_describe(task)
/mob/args/verb/with_null(task as anything in list("explosion", null))
	desc = args_describe(task)
/mob/args/verb/in_view(obj/args_thing/O in oview(1))
	desc = args_describe(O)
/mob/args/verb/without_list(obj/O as obj)
	desc = args_describe(O)
/mob/args/verb/anything_without_list(datum/D as anything)
	desc = args_describe(D)
/mob/args/verb/text_in(task as text in list("a", "b"))
	desc = args_describe(task)
/mob/args/verb/several(first in list("1", "2"), second in args_list_after(first), third as num)
	desc = "[args_describe(first)], [args_describe(second)], [args_describe(third)]"
/mob/args/verb/a_sound(S as sound)
	desc = args_describe(S)
/mob/args/verb/optional_sound(sound/S as null|sound)
	desc = args_describe(S)
/mob/args/verb/a_file(F as file, after in list("1", "2"))
	desc = "[args_describe(F)] [length(F)] [file2text(F)], [args_describe(after)]"
/mob/args/verb/an_icon(I as icon)
	desc = args_describe(I)
/mob/args/verb/same_name(F as file)
	text2file("the server's", "[F]")
	var/deleted = fdel(F)
	text2file("more", F)
	desc = "[deleted] [fexists(F)] [fcopy_rsc(F) == F] [F == file("[F]")] [file2text("[F]")]"
	fdel("[F]")
/mob/args/verb/ask_for_icon()
	desc = args_describe(input("Pick an icon") as null|icon)
/mob/args/verb/just_text(message as text)
	desc = args_describe(message)

//Used by GameTests.Drag.cs. A box that shows what's in it, and lets it be rearranged as vgstation13's storage items do.
/obj/drag_background
	screen_loc = "4,2 to 10,2"
	var/obj/drag_box/master

/obj/drag_box
	var/mob/seen_by
	var/obj/drag_background/background

/obj/drag_box/New()
	..()
	background = new
	background.master = src
	for(var/item_name in list("a", "b", "c", "d"))
		var/obj/drag_item/I = new(src)
		I.name = item_name

/obj/drag_box/proc/show_to(mob/M)
	seen_by = M
	M.client.screen += background
	M.client.screen += contents
	var/x = 4
	for(var/obj/O in contents)
		O.screen_loc = "[x++],2"

/obj/drag_item/MouseDrop(atom/over_object)
	var/obj/drag_box/box = loc
	if(usr != box.seen_by)
		return
	if(over_object.loc == box)
		var/index = box.contents.Find(over_object)
		var/list/new_contents = box.contents.Copy()
		new_contents -= src
		new_contents.Insert(index, src)
		box.contents = new_contents
	else if(istype(over_object, /obj/drag_background))
		var/obj/drag_background/background = over_object
		background.master.contents -= src
		background.master.contents += src
	box.show_to(usr)

//Used by GameTests.Keys.cs: the keys some players play as, by their account's name
var/global/list/test_keys = list()
var/global/list/test_key_user_ids = list()

/world/opendream_key(user_id, name)
	test_key_user_ids[name] = user_id
	if(name in test_keys)
		return test_keys[name]
	return ..()

/proc/set_test_key(name, key)
	test_keys[name] = key

/proc/get_test_key_user_id(name)
	return test_key_user_ids[name]

// Puts null or an empty text between two lines of an output control. Without a control, null is an empty line too.
/client/proc/output_nothing()
	for (var/control in list("cleared", "empty", null))
		src << output("old", control)
	src << output(null, "cleared")
	src << output("", "empty")
	src << output(null)
	for (var/control in list("cleared", "empty", null))
		src << output("new", control)

// Shows a mob in that color as the mouse cursor, or the normal one if it's null
/client/proc/set_cursor(color)
	var/icon/cursor
	if (color)
		cursor = icon('Tests/icons.dmi', "mob")
		cursor.Blend(color, ICON_ADD)
	mouse_pointer_icon = cursor
