// The lists the engine makes for contents, overlays, vars and so on are lists like any other:
// islist() is true for them, and the usual list procs and operators read them.

/obj/container
	var/custom = 1

/obj/thing

/proc/RunTest()
	var/obj/container/box = new
	var/obj/thing/first = new(box)
	var/obj/thing/second = new(box)

	ASSERT(islist(box.contents))
	ASSERT(islist(world.contents))
	ASSERT(islist(box.vars))
	ASSERT(islist(box.overlays))
	ASSERT(islist(box.underlays))
	ASSERT(islist(box.verbs))
	ASSERT(islist(box.vis_contents))
	ASSERT(islist(box.filters))
	ASSERT(islist(global.vars))

	ASSERT(box.contents.Find(second) == 2)
	ASSERT(box.contents.Find(box) == 0)
	ASSERT(box.vars.Find("custom"))
	ASSERT(world.contents.Find(first))

	ASSERT((locate(/obj/thing) in box.contents) == first)
	ASSERT(first in box.contents)
	ASSERT(pick(box.contents) in list(first, second))

	var/list/copy = box.contents + box
	ASSERT(copy.len == 3 && copy[3] == box)
	copy = box.contents - first
	ASSERT(copy.len == 1 && copy[1] == second)
	copy = box.contents | list(first, box)
	ASSERT(copy.len == 3)
	copy = box.contents & list(second, box)
	ASSERT(copy.len == 1 && copy[1] == second)
	copy = box.contents.Copy()
	ASSERT(copy.len == 2 && copy[1] == first)
	ASSERT(box.contents.len == 2)
